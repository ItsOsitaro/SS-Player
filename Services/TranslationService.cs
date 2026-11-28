using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace SSPlayer.Services;

/// <summary>
/// Translates subtitle lines and SRT content via LibreTranslate (when custom endpoint is provided)
/// with automatic fallback to the free MyMemory translation API.
/// </summary>
public sealed class TranslationService
{
    private static readonly HttpClient DefaultHttpClient = CreateDefaultHttpClient();

    private readonly HttpClient _http;

    public TranslationService(HttpClient? httpClient = null)
    {
        _http = httpClient ?? DefaultHttpClient;
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SSPlayer/1.0");
        return client;
    }

    public async Task<string?> TranslateLineAsync(
        string text,
        string targetLang = "fa",
        string? customEndpoint = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return text;

        string target = string.IsNullOrWhiteSpace(targetLang) ? "fa" : targetLang.Trim();

        if (Uri.TryCreate(customEndpoint?.Trim(), UriKind.Absolute, out var libreUri) &&
            (libreUri.Scheme == Uri.UriSchemeHttp || libreUri.Scheme == Uri.UriSchemeHttps))
        {
            string? libreResult = await TryTranslateViaLibreTranslateAsync(libreUri, text, target, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(libreResult))
                return libreResult;
        }

        return await TryTranslateViaMyMemoryAsync(text, target, ct).ConfigureAwait(false);
    }

    public async Task<string> TranslateSrtContentAsync(
        string srtContent,
        string targetLang = "fa",
        string? customEndpoint = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(srtContent))
            return srtContent ?? string.Empty;

        string lineEnding = srtContent.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string[] lines = srtContent.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var output = new List<string>(lines.Length);

        bool inCue = false;

        for (int i = 0; i < lines.Length; i++)
        {
            ct.ThrowIfCancellationRequested();

            string line = lines[i];
            string trimmed = line.Trim().TrimStart('\uFEFF');

            if (string.IsNullOrWhiteSpace(trimmed))
            {
                inCue = false;
                output.Add(line);
                continue;
            }

            if (!inCue && IsCueIndexLine(trimmed))
            {
                output.Add(line);
                continue;
            }

            if (trimmed.Contains("-->", StringComparison.Ordinal))
            {
                inCue = true;
                output.Add(line);
                continue;
            }

            string? translated = await TranslateLineAsync(line, targetLang, customEndpoint, ct).ConfigureAwait(false);
            output.Add(string.IsNullOrWhiteSpace(translated) ? line : translated);
        }

        return string.Join(lineEnding, output);
    }

    public static string? ParseLibreTranslateJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            if (doc.RootElement.TryGetProperty("translatedText", out var prop) &&
                prop.ValueKind == JsonValueKind.String)
            {
                string? value = prop.GetString();
                return string.IsNullOrEmpty(value) ? null : value;
            }
        }
        catch
        {
            // Ignore malformed LibreTranslate JSON
        }

        return null;
    }

    public static string? ParseMyMemoryJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            if (root.TryGetProperty("responseStatus", out var statusProp) &&
                statusProp.ValueKind == JsonValueKind.Number &&
                statusProp.TryGetInt32(out int statusCode) &&
                statusCode != 200)
            {
                return null;
            }

            if (root.TryGetProperty("responseData", out var dataProp) &&
                dataProp.ValueKind == JsonValueKind.Object &&
                dataProp.TryGetProperty("translatedText", out var textProp) &&
                textProp.ValueKind == JsonValueKind.String)
            {
                string? value = textProp.GetString();
                return string.IsNullOrEmpty(value) ? null : value;
            }
        }
        catch
        {
            // Ignore malformed MyMemory JSON
        }

        return null;
    }

    private async Task<string?> TryTranslateViaLibreTranslateAsync(
        Uri endpoint,
        string text,
        string targetLang,
        CancellationToken ct)
    {
        try
        {
            var payload = new
            {
                q = text,
                source = "auto",
                target = targetLang,
                format = "text"
            };

            string json = JsonSerializer.Serialize(payload);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync(endpoint, content, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseLibreTranslateJson(body);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<string?> TryTranslateViaMyMemoryAsync(
        string text,
        string targetLang,
        CancellationToken ct)
    {
        try
        {
            string url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair=en|{Uri.EscapeDataString(targetLang)}";
            using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseMyMemoryJson(body);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsCueIndexLine(string trimmed)
    {
        if (trimmed.Length == 0)
            return false;

        foreach (char c in trimmed)
        {
            if (c < '0' || c > '9')
                return false;
        }

        return true;
    }
}
