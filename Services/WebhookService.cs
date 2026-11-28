using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace SSPlayer.Services;

/// <summary>
/// Sends non-blocking HTTP JSON webhook notifications on playback state changes.
/// </summary>
public sealed class WebhookService
{
    private static readonly HttpClient DefaultHttpClient = CreateDefaultHttpClient();

    private readonly HttpClient _http;

    public bool IsEnabled { get; set; }
    public string EndpointUrl { get; set; } = string.Empty;

    public WebhookService(HttpClient? httpClient = null)
    {
        _http = httpClient ?? DefaultHttpClient;
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SSPlayer/1.0");
        return client;
    }

    public async Task SendEventAsync(
        string eventName,
        string? title,
        bool isFullscreen,
        bool isPaused,
        CancellationToken ct = default)
    {
        if (!IsEnabled || string.IsNullOrWhiteSpace(eventName))
            return;

        if (!Uri.TryCreate(EndpointUrl?.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return;
        }

        try
        {
            var payload = new
            {
                @event = eventName,
                title = title ?? string.Empty,
                fullscreen = isFullscreen,
                paused = isPaused,
                timestamp = DateTimeOffset.UtcNow.ToString("o")
            };

            string json = JsonSerializer.Serialize(payload);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync(uri, content, ct).ConfigureAwait(false);
        }
        catch
        {
            // Ignore network and cancellation errors silently
        }
    }
}
