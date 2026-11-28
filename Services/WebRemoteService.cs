using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SSPlayer.Services;

/// <summary>
/// Lightweight, zero-dependency LAN Web Remote server using TcpListener.
/// Allows controlling SS Player (Play/Pause, Seek, Volume, Track, Fullscreen) from any phone or tablet on the same Wi-Fi.
/// </summary>
public sealed class WebRemoteService : IDisposable
{
    public int Port { get; private set; } = 8765;
    public bool IsRunning { get; private set; } = false;
    public string Pin { get; set; } = string.Empty;

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    // Status supplier callbacks
    public Func<object>? GetStatusCallback { get; set; }
    public Func<object>? GetDetailsCallback { get; set; }
    public Func<byte[]?>? GetCoverArtCallback { get; set; }

    // Command dispatch callback (runs on UI thread via DispatcherQueue)
    public Action<string, string?>? OnCommandReceived { get; set; }

    public WebRemoteService(int port = 8765)
    {
        Port = port;
    }

    public bool Start(int? port = null)
    {
        if (IsRunning) return true;
        if (port.HasValue && port.Value > 0) Port = port.Value;

        try
        {
            _cts = new CancellationTokenSource();
            _listener = new TcpListener(IPAddress.Any, Port);
            _listener.Start();
            IsRunning = true;

            Task.Run(() => AcceptClientsLoopAsync(_cts.Token));
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WebRemoteService] Failed to start server on port {Port}: {ex.Message}");
            IsRunning = false;
            return false;
        }
    }

    public void Stop()
    {
        if (!IsRunning) return;
        IsRunning = false;

        try
        {
            _cts?.Cancel();
            _listener?.Stop();
        }
        catch
        {
            // Ignore socket closure errors
        }
        finally
        {
            _listener = null;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async Task AcceptClientsLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _listener != null)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(token);
                _ = Task.Run(() => HandleClientAsync(client, token), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (!IsRunning) break;
                System.Diagnostics.Debug.WriteLine($"[WebRemoteService] Accept error: {ex.Message}");
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken token)
    {
        client.ReceiveTimeout = 5000;
        client.SendTimeout = 5000;

        using (client)
        using (var stream = client.GetStream())
        using (var reader = new StreamReader(stream, Encoding.UTF8))
        {
            try
            {
                string? requestLine = await reader.ReadLineAsync(token);
                if (string.IsNullOrWhiteSpace(requestLine)) return;

                // Example: GET /api/status HTTP/1.1
                var parts = requestLine.Split(' ');
                if (parts.Length < 2) return;

                string rawUrl = parts[1];

                // Drain incoming headers
                string? header;
                while (!string.IsNullOrEmpty(header = await reader.ReadLineAsync(token))) { }

                int qIdx = rawUrl.IndexOf('?');
                string routePath = qIdx >= 0 ? rawUrl[..qIdx] : rawUrl;
                var queryParams = ParseQueryParams(rawUrl);

                if (routePath == "/" || routePath.Equals("/index.html", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteBytesResponseAsync(stream, "200 OK", "text/html; charset=utf-8",
                        Encoding.UTF8.GetBytes(WebRemoteUi.GetHtml()), "no-store", token);
                }
                else if (routePath.Equals("/manifest.json", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteBytesResponseAsync(stream, "200 OK", "application/manifest+json; charset=utf-8",
                        Encoding.UTF8.GetBytes(WebRemoteUi.GetManifestJson()), "public, max-age=3600", token);
                }
                else if (routePath.Equals("/api/auth", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleAuthAsync(stream, queryParams, token);
                }
                else if (routePath.Equals("/api/status", StringComparison.OrdinalIgnoreCase))
                {
                    await ServeStatusAsync(stream, token);
                }
                else if (routePath.Equals("/api/details", StringComparison.OrdinalIgnoreCase))
                {
                    await ServeDetailsAsync(stream, queryParams, token);
                }
                else if (routePath.Equals("/api/cover", StringComparison.OrdinalIgnoreCase))
                {
                    await ServeCoverAsync(stream, token);
                }
                else if (routePath.Equals("/api/command", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleCommandAsync(stream, queryParams, token);
                }
                else
                {
                    await WriteBytesResponseAsync(stream, "404 Not Found", "text/plain; charset=utf-8",
                        Array.Empty<byte>(), "no-store", token);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[WebRemoteService] Request error: {ex.Message}");
            }
        }
    }

    private static Dictionary<string, string> ParseQueryParams(string rawUrl)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int qIdx = rawUrl.IndexOf('?');
        if (qIdx < 0 || qIdx >= rawUrl.Length - 1) return map;

        string query = rawUrl[(qIdx + 1)..];
        var pairs = query.Split('&', StringSplitOptions.RemoveEmptyEntries);
        foreach (var p in pairs)
        {
            var kv = p.Split('=', 2);
            if (kv.Length == 2)
            {
                string key = WebUtility.UrlDecode(kv[0]);
                string value = WebUtility.UrlDecode(kv[1]);
                map[key] = value;
            }
        }
        return map;
    }

    private bool IsPinAuthorized(Dictionary<string, string> queryParams)
    {
        if (string.IsNullOrEmpty(Pin)) return true;
        return queryParams.TryGetValue("pin", out string? supplied)
            && string.Equals(Pin, supplied, StringComparison.Ordinal);
    }

    private static async Task WriteBytesResponseAsync(
        Stream stream,
        string status,
        string contentType,
        byte[] body,
        string cacheControl,
        CancellationToken token)
    {
        string headers =
            $"HTTP/1.1 {status}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Cache-Control: {cacheControl}\r\n" +
            "Access-Control-Allow-Origin: *\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Connection: close\r\n\r\n";

        byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
        await stream.WriteAsync(headerBytes, token);
        if (body.Length > 0)
            await stream.WriteAsync(body, token);
        await stream.FlushAsync(token);
    }

    private async Task HandleAuthAsync(Stream stream, Dictionary<string, string> queryParams, CancellationToken token)
    {
        bool pinRequired = !string.IsNullOrEmpty(Pin);
        if (!IsPinAuthorized(queryParams))
        {
            await WriteBytesResponseAsync(stream, "401 Unauthorized", "application/json; charset=utf-8",
                Encoding.UTF8.GetBytes("{\"ok\":false,\"pinRequired\":true,\"error\":\"pin_required\"}"), "no-store", token);
            return;
        }

        string payload = JsonSerializer.Serialize(new { ok = true, pinRequired });
        await WriteBytesResponseAsync(stream, "200 OK", "application/json; charset=utf-8",
            Encoding.UTF8.GetBytes(payload), "no-store", token);
    }

    private async Task ServeStatusAsync(Stream stream, CancellationToken token)
    {
        string json = "{}";
        if (GetStatusCallback != null)
        {
            try
            {
                var statusObj = GetStatusCallback();
                json = JsonSerializer.Serialize(statusObj);
            }
            catch { }
        }

        await WriteBytesResponseAsync(stream, "200 OK", "application/json; charset=utf-8",
            Encoding.UTF8.GetBytes(json), "no-store", token);
    }

    private async Task ServeDetailsAsync(Stream stream, Dictionary<string, string> queryParams, CancellationToken token)
    {
        if (!IsPinAuthorized(queryParams))
        {
            await WriteBytesResponseAsync(stream, "401 Unauthorized", "application/json; charset=utf-8",
                Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"pin_required\"}"), "no-store", token);
            return;
        }

        string json = "{\"audioTracks\":[],\"subTracks\":[],\"chapters\":[],\"playlist\":[]}";
        if (GetDetailsCallback != null)
        {
            try
            {
                var detailsObj = GetDetailsCallback();
                json = JsonSerializer.Serialize(detailsObj);
            }
            catch { }
        }

        await WriteBytesResponseAsync(stream, "200 OK", "application/json; charset=utf-8",
            Encoding.UTF8.GetBytes(json), "no-store", token);
    }

    private async Task ServeCoverAsync(Stream stream, CancellationToken token)
    {
        byte[]? data = null;
        if (GetCoverArtCallback != null)
        {
            try { data = GetCoverArtCallback(); }
            catch { }
        }

        if (data == null || data.Length == 0)
        {
            await WriteBytesResponseAsync(stream, "404 Not Found", "text/plain; charset=utf-8",
                Array.Empty<byte>(), "no-store", token);
            return;
        }

        bool isPng = data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47;
        string mime = isPng ? "image/png" : "image/jpeg";
        await WriteBytesResponseAsync(stream, "200 OK", mime, data, "no-cache", token);
    }

    private async Task HandleCommandAsync(Stream stream, Dictionary<string, string> queryParams, CancellationToken token)
    {
        if (!IsPinAuthorized(queryParams))
        {
            await WriteBytesResponseAsync(stream, "401 Unauthorized", "application/json; charset=utf-8",
                Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"pin_required\"}"), "no-store", token);
            return;
        }

        queryParams.TryGetValue("cmd", out string? cmdRaw);
        queryParams.TryGetValue("val", out string? val);
        string cmd = (cmdRaw ?? string.Empty).Trim().ToLowerInvariant();

        if (!string.IsNullOrEmpty(cmd) && OnCommandReceived != null)
        {
            OnCommandReceived(cmd, val);
        }

        await WriteBytesResponseAsync(stream, "200 OK", "application/json; charset=utf-8",
            Encoding.UTF8.GetBytes("{\"ok\":true}"), "no-store", token);
    }

    public static List<string> GetLocalIpAddresses()
    {
        var ips = new List<string>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;

                var ipProps = ni.GetIPProperties();
                foreach (var addr in ipProps.UnicastAddresses)
                {
                    if (addr.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        string s = addr.Address.ToString();
                        if (!s.StartsWith("127.") && !s.StartsWith("169.254."))
                        {
                            ips.Add(s);
                        }
                    }
                }
            }
        }
        catch { }

        if (ips.Count == 0) ips.Add("127.0.0.1");
        return ips;
    }

    public string GetPrimaryUrl()
    {
        var ips = GetLocalIpAddresses();
        return $"http://{ips[0]}:{Port}/";
    }

    public void Dispose()
    {
        Stop();
    }
}
