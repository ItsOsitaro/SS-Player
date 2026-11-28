using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SSPlayer.Services;

/// <summary>
/// Wire payload exchanged between Watch Together peers as newline-delimited JSON.
/// </summary>
public sealed record WatchTogetherMessage(string Action, double Position, string MediaTitle, long SentUnixMs);

/// <summary>
/// Lightweight TCP host/client synchronization service for Watch Together playback control.
/// Supports hosting multiple connected clients and broadcasting PLAY, PAUSE, SEEK, and LOAD events.
/// </summary>
public sealed class WatchTogetherService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private sealed class PeerConnection : IDisposable
    {
        public TcpClient TcpClient { get; }
        public NetworkStream Stream { get; }
        public SemaphoreSlim WriteLock { get; } = new(1, 1);
        public string RemoteLabel { get; }

        private int _disposed;

        public PeerConnection(TcpClient tcpClient, string remoteLabel)
        {
            TcpClient = tcpClient;
            Stream = tcpClient.GetStream();
            RemoteLabel = remoteLabel;
        }

        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            try { Stream.Dispose(); } catch { }
            try { TcpClient.Dispose(); } catch { }
        }
    }

    private readonly object _stateLock = new();
    private readonly List<PeerConnection> _clients = new();

    private TcpListener? _listener;
    private PeerConnection? _serverConnection;
    private CancellationTokenSource? _sessionCts;
    private bool _disposed;

    public event Action<WatchTogetherMessage>? RemoteEventReceived;
    public event Action<string>? StatusChanged;

    public bool IsHost { get; private set; }
    public bool IsConnected { get; private set; }
    public int ListeningPort { get; private set; }
    public string CurrentStatus { get; private set; } = "Disconnected";

    public int ConnectedClientsCount
    {
        get
        {
            lock (_stateLock)
            {
                if (IsHost) return _clients.Count;
                return _serverConnection != null && IsConnected ? 1 : 0;
            }
        }
    }

    /// <summary>
    /// Serializes a WatchTogetherMessage to a single-line JSON string (without trailing newline).
    /// </summary>
    public static string SerializeMessage(WatchTogetherMessage msg)
    {
        ArgumentNullException.ThrowIfNull(msg);
        return JsonSerializer.Serialize(msg, JsonOptions);
    }

    /// <summary>
    /// Parses a single newline-delimited JSON message line, returning null if blank or malformed.
    /// </summary>
    public static WatchTogetherMessage? DeserializeMessage(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return null;

        try
        {
            var msg = JsonSerializer.Deserialize<WatchTogetherMessage>(line.Trim(), JsonOptions);
            if (msg is null || string.IsNullOrWhiteSpace(msg.Action))
                return null;

            return msg;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Starts a TCP Watch Together host listening on all interfaces on the specified port.
    /// </summary>
    public void StartHost(int port = 9765)
    {
        if (port is < 0 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 0 and 65535.");

        ObjectDisposedException.ThrowIf(_disposed, this);

        Stop();

        var cts = new CancellationTokenSource();
        var listener = new TcpListener(IPAddress.Any, port);

        try
        {
            listener.Start();
            int boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;

            lock (_stateLock)
            {
                if (_disposed)
                {
                    listener.Stop();
                    cts.Dispose();
                    throw new ObjectDisposedException(nameof(WatchTogetherService));
                }

                _listener = listener;
                _sessionCts = cts;
                IsHost = true;
                IsConnected = true;
                ListeningPort = boundPort;
            }

            UpdateStatus($"Hosting on port {boundPort}");
            _ = AcceptLoopAsync(listener, cts.Token);
        }
        catch
        {
            try { listener.Stop(); } catch { }
            cts.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Connects as a client to an existing Watch Together host.
    /// </summary>
    public async Task ConnectAsync(string host, int port = 9765, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new ArgumentException("Host cannot be empty.", nameof(host));
        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");

        ObjectDisposedException.ThrowIf(_disposed, this);

        Stop();

        var cts = new CancellationTokenSource();
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, ct);
        var tcpClient = new TcpClient { NoDelay = true };

        UpdateStatus($"Connecting to {host}:{port}...");

        try
        {
            await tcpClient.ConnectAsync(host.Trim(), port, linkedCts.Token).ConfigureAwait(false);
            var connection = new PeerConnection(tcpClient, $"{host.Trim()}:{port}");

            lock (_stateLock)
            {
                if (_disposed || cts.IsCancellationRequested)
                {
                    connection.Dispose();
                    cts.Dispose();
                    throw new OperationCanceledException();
                }

                _sessionCts = cts;
                _serverConnection = connection;
                IsHost = false;
                IsConnected = true;
                ListeningPort = 0;
            }

            UpdateStatus($"Connected to {host.Trim()}:{port}");
            _ = ReadLoopAsync(connection, isServerConnection: true, cts.Token);
        }
        catch (Exception ex)
        {
            try { tcpClient.Dispose(); } catch { }
            cts.Dispose();
            UpdateStatus($"Connection failed: {ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// Broadcasts a playback action (PLAY, PAUSE, SEEK, LOAD) to connected peers.
    /// </summary>
    public async Task BroadcastAsync(string action, double position, string mediaTitle, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(action))
            return;

        var message = new WatchTogetherMessage(
            action,
            position,
            mediaTitle ?? string.Empty,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        byte[] payload = Encoding.UTF8.GetBytes(SerializeMessage(message) + "\n");

        List<PeerConnection>? targets = null;
        PeerConnection? singleTarget = null;

        lock (_stateLock)
        {
            if (_disposed || !IsConnected)
                return;

            if (IsHost)
            {
                if (_clients.Count == 0)
                    return;

                targets = new List<PeerConnection>(_clients);
            }
            else
            {
                singleTarget = _serverConnection;
            }
        }

        if (targets is not null)
        {
            await SendToPeersAsync(targets, payload, ct).ConfigureAwait(false);
        }
        else if (singleTarget is not null)
        {
            bool sent = await SendToPeerAsync(singleTarget, payload, ct).ConfigureAwait(false);
            if (!sent)
            {
                HandleServerDisconnected(singleTarget);
            }
        }
    }

    /// <summary>
    /// Stops hosting or disconnects from the remote host and cleans up all active sockets.
    /// </summary>
    public void Stop()
    {
        TcpListener? listenerToStop;
        PeerConnection? serverToDispose;
        List<PeerConnection> clientsToDispose;
        CancellationTokenSource? ctsToCancel;
        bool wasActive;

        lock (_stateLock)
        {
            wasActive = IsConnected || IsHost || _listener != null || _serverConnection != null || _clients.Count > 0;

            listenerToStop = _listener;
            _listener = null;

            serverToDispose = _serverConnection;
            _serverConnection = null;

            clientsToDispose = new List<PeerConnection>(_clients);
            _clients.Clear();

            ctsToCancel = _sessionCts;
            _sessionCts = null;

            IsHost = false;
            IsConnected = false;
            ListeningPort = 0;
        }

        try { ctsToCancel?.Cancel(); } catch { }
        try { listenerToStop?.Stop(); } catch { }
        serverToDispose?.Dispose();

        foreach (var client in clientsToDispose)
        {
            client.Dispose();
        }

        ctsToCancel?.Dispose();

        if (wasActive)
        {
            UpdateStatus("Disconnected");
        }
    }

    public void Dispose()
    {
        lock (_stateLock)
        {
            if (_disposed)
                return;
            _disposed = true;
        }

        Stop();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient tcpClient = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                tcpClient.NoDelay = true;

                string remoteLabel = tcpClient.Client.RemoteEndPoint?.ToString() ?? "client";
                var peer = new PeerConnection(tcpClient, remoteLabel);

                int count;
                lock (_stateLock)
                {
                    if (ct.IsCancellationRequested || _disposed || !ReferenceEquals(_listener, listener))
                    {
                        peer.Dispose();
                        break;
                    }

                    _clients.Add(peer);
                    count = _clients.Count;
                }

                UpdateStatus($"Hosting on port {ListeningPort} ({count} client{(count == 1 ? "" : "s")} connected)");
                _ = ReadLoopAsync(peer, isServerConnection: false, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
        catch (ObjectDisposedException)
        {
            // Listener stopped
        }
        catch (SocketException)
        {
            // Listener closed during shutdown
        }
    }

    private async Task ReadLoopAsync(PeerConnection peer, bool isServerConnection, CancellationToken ct)
    {
        try
        {
            using var reader = new StreamReader(
                peer.Stream,
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: false,
                bufferSize: 4096,
                leaveOpen: true);

            while (!ct.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                    break;

                WatchTogetherMessage? msg = DeserializeMessage(line);
                if (msg is null)
                    continue;

                RemoteEventReceived?.Invoke(msg);

                if (!isServerConnection)
                {
                    await RelayToOtherClientsAsync(peer, line, ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
        catch (IOException)
        {
            // Peer disconnected
        }
        catch (ObjectDisposedException)
        {
            // Socket disposed
        }
        finally
        {
            if (isServerConnection)
            {
                HandleServerDisconnected(peer);
            }
            else
            {
                RemoveClient(peer);
            }
        }
    }

    private async Task RelayToOtherClientsAsync(PeerConnection sender, string rawLine, CancellationToken ct)
    {
        List<PeerConnection> others;
        lock (_stateLock)
        {
            if (_disposed || !IsHost || _clients.Count <= 1)
                return;

            others = new List<PeerConnection>(_clients.Count);
            foreach (var client in _clients)
            {
                if (!ReferenceEquals(client, sender))
                    others.Add(client);
            }
        }

        if (others.Count == 0)
            return;

        byte[] payload = Encoding.UTF8.GetBytes(rawLine.TrimEnd('\r', '\n') + "\n");
        await SendToPeersAsync(others, payload, ct).ConfigureAwait(false);
    }

    private async Task SendToPeersAsync(List<PeerConnection> targets, byte[] payload, CancellationToken ct)
    {
        foreach (var peer in targets)
        {
            bool sent = await SendToPeerAsync(peer, payload, ct).ConfigureAwait(false);
            if (!sent)
            {
                RemoveClient(peer);
            }
        }
    }

    private static async Task<bool> SendToPeerAsync(PeerConnection peer, byte[] payload, CancellationToken ct)
    {
        if (peer.IsDisposed)
            return false;

        bool lockTaken = false;
        try
        {
            await peer.WriteLock.WaitAsync(ct).ConfigureAwait(false);
            lockTaken = true;

            if (peer.IsDisposed)
                return false;

            await peer.Stream.WriteAsync(payload, ct).ConfigureAwait(false);
            await peer.Stream.FlushAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return !peer.IsDisposed;
        }
        catch (IOException)
        {
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (SocketException)
        {
            return false;
        }
        finally
        {
            if (lockTaken)
            {
                try { peer.WriteLock.Release(); } catch { }
            }
        }
    }

    private void RemoveClient(PeerConnection peer)
    {
        bool removed;
        int remaining = 0;
        int port = 0;
        bool stillHosting = false;

        lock (_stateLock)
        {
            removed = _clients.Remove(peer);
            remaining = _clients.Count;
            port = ListeningPort;
            stillHosting = IsHost && !_disposed;
        }

        peer.Dispose();

        if (removed && stillHosting)
        {
            UpdateStatus($"Hosting on port {port} ({remaining} client{(remaining == 1 ? "" : "s")} connected)");
        }
    }

    private void HandleServerDisconnected(PeerConnection peer)
    {
        bool wasCurrent;
        lock (_stateLock)
        {
            wasCurrent = ReferenceEquals(_serverConnection, peer);
            if (wasCurrent)
            {
                _serverConnection = null;
                IsConnected = false;
                IsHost = false;
            }
        }

        peer.Dispose();

        if (wasCurrent)
        {
            UpdateStatus("Disconnected from host");
        }
    }

    private void UpdateStatus(string status)
    {
        CurrentStatus = status;
        StatusChanged?.Invoke(status);
    }
}
