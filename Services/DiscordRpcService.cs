using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace SSPlayer.Services;

/// <summary>
/// Lightweight, dependency-free Discord Rich Presence IPC client over \\.\pipe\discord-ipc-*.
/// Silently no-ops if Discord is not running or Rich Presence is disabled.
/// </summary>
public sealed class DiscordRpcService : IDisposable
{
    private const string DefaultClientId = "1345678901234567890";

    private NamedPipeClientStream? _pipe;
    private readonly SemaphoreSlim _ipcLock = new(1, 1);
    private bool _handshakeSent;
    private bool _disposed;

    public bool IsEnabled { get; set; }

    public static byte[] BuildFrameBytes(int opCode, string jsonPayload)
    {
        byte[] payloadBytes = Encoding.UTF8.GetBytes(jsonPayload);
        byte[] frame = new byte[8 + payloadBytes.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0, 4), opCode);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), payloadBytes.Length);
        Buffer.BlockCopy(payloadBytes, 0, frame, 8, payloadBytes.Length);
        return frame;
    }

    public void UpdatePresence(string title, double positionSec, double durationSec, bool isPaused)
    {
        if (!IsEnabled || _disposed) return;

        string cleanTitle = string.IsNullOrWhiteSpace(title) ? "Watching Video" : title;
        if (cleanTitle.Length > 120) cleanTitle = cleanTitle[..120];

        string stateText = isPaused ? "Paused" : "Playing";
        var activity = new Dictionary<string, object>
        {
            ["details"] = cleanTitle,
            ["state"] = stateText
        };

        if (!isPaused && durationSec > 0 && positionSec >= 0)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long end = now + (long)Math.Max(1, durationSec - positionSec);
            activity["timestamps"] = new { start = now - (long)positionSec, end };
        }

        var payloadObj = new
        {
            cmd = "SET_ACTIVITY",
            args = new
            {
                pid = Environment.ProcessId,
                activity
            },
            nonce = Guid.NewGuid().ToString("N")
        };

        string json = JsonSerializer.Serialize(payloadObj);
        _ = SendFrameBackgroundAsync(opCode: 1, json);
    }

    public void ClearPresence()
    {
        if (_disposed || _pipe == null || !_pipe.IsConnected) return;

        var payloadObj = new
        {
            cmd = "SET_ACTIVITY",
            args = new { pid = Environment.ProcessId },
            nonce = Guid.NewGuid().ToString("N")
        };

        string json = JsonSerializer.Serialize(payloadObj);
        _ = SendFrameBackgroundAsync(opCode: 1, json);
    }

    private async Task SendFrameBackgroundAsync(int opCode, string json)
    {
        if (_disposed) return;
        await _ipcLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            if (!EnsureConnected()) return;

            byte[] frame = BuildFrameBytes(opCode, json);
            await _pipe!.WriteAsync(frame).ConfigureAwait(false);
            await _pipe.FlushAsync().ConfigureAwait(false);
        }
        catch
        {
            ResetConnection();
        }
        finally
        {
            _ipcLock.Release();
        }
    }

    private bool EnsureConnected()
    {
        if (_pipe != null && _pipe.IsConnected && _handshakeSent)
            return true;

        ResetConnection();

        for (int i = 0; i < 4; i++)
        {
            try
            {
                var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
                pipe.Connect(150);
                _pipe = pipe;

                string handshake = JsonSerializer.Serialize(new { v = 1, client_id = DefaultClientId });
                byte[] frame = BuildFrameBytes(0, handshake);
                _pipe.Write(frame, 0, frame.Length);
                _pipe.Flush();
                _handshakeSent = true;
                return true;
            }
            catch
            {
                ResetConnection();
            }
        }

        return false;
    }

    private void ResetConnection()
    {
        _handshakeSent = false;
        try { _pipe?.Dispose(); } catch { }
        _pipe = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ResetConnection();
        _ipcLock.Dispose();
    }
}
