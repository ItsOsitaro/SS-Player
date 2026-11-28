using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SSPlayer.Models;

namespace SSPlayer.Services;

/// <summary>
/// Queries the Anitale API (<c>https://anitale.itsositaro.ir</c>) to determine whether
/// an anime episode is Canon, Filler, Mixed, or Recap, with two-tier caching
/// (memory + optional JSON disk cache) and silent offline/error resilience.
/// </summary>
public sealed class AnitaleFillerService
{
    public const string DefaultBaseUrl = "https://anitale.itsositaro.ir";

    private static readonly TimeSpan PositiveCacheTtl = TimeSpan.FromHours(24);
    private static readonly TimeSpan NegativeCacheTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan TransientErrorBackoff = TimeSpan.FromSeconds(45);
    private const int MaxDiskCacheEntries = 100;

    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string? _cacheFilePath;
    private readonly ConcurrentDictionary<string, CachedAnimeRecord> _showCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _negativeCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _diskIoLock = new(1, 1);
    private bool _diskLoaded = false;

    public AnitaleFillerService(
        HttpClient? httpClient = null,
        string? cacheDirectory = null,
        string baseUrl = DefaultBaseUrl)
    {
        _baseUrl = (baseUrl ?? DefaultBaseUrl).TrimEnd('/');

        if (httpClient != null)
        {
            _http = httpClient;
        }
        else
        {
            _http = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(5)
            };
        }

        if (!_http.DefaultRequestHeaders.UserAgent.Any())
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("SSPlayer/1.0");
        }
        if (!_http.DefaultRequestHeaders.Accept.Any())
        {
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        string? resolvedDir = cacheDirectory ?? SafeResolveAppDataDir();
        if (!string.IsNullOrWhiteSpace(resolvedDir))
        {
            _cacheFilePath = Path.Combine(resolvedDir, "anitale_filler_cache.json");
        }
    }

    private static string? SafeResolveAppDataDir()
    {
        try
        {
            return AppPaths.DataDirectory;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Synchronously resolves episode filler status ONLY from in-memory/disk cache (no network I/O).
    /// Ideal for populating Playlist UI badges immediately once a series has been fetched.
    /// </summary>
    public AnimeEpisodeFillerInfo? TryGetCachedEpisodeFiller(string? filePathOrUrl)
    {
        var parsed = AnimeTitleParser.Parse(filePathOrUrl);
        if (!parsed.IsValid) return null;

        EnsureDiskCacheLoadedSync();

        foreach (string candidate in BuildTitleCandidates(parsed))
        {
            string key = NormalizeTitleKey(candidate);
            if (_showCache.TryGetValue(key, out var record) && record.ExpiresAtUtc > DateTimeOffset.UtcNow)
            {
                var info = record.ResolveEpisode(parsed.EpisodeNumber);
                if (info != null)
                    return info;
            }
        }
        return null;
    }

    /// <summary>
    /// Parses the media filename/path and resolves episode filler metadata asynchronously from cache or Anitale API.
    /// Never throws; returns <c>null</c> cleanly if offline, timed out, or not found.
    /// </summary>
    public async Task<AnimeEpisodeFillerInfo?> GetEpisodeFillerAsync(
        string? filePathOrUrl,
        CancellationToken cancellationToken = default)
    {
        var parsed = AnimeTitleParser.Parse(filePathOrUrl);
        if (!parsed.IsValid)
            return null;

        await EnsureDiskCacheLoadedAsync(cancellationToken).ConfigureAwait(false);

        var candidates = BuildTitleCandidates(parsed);

        // 1. Check smart cache first (instant hit when advancing Ep 5 -> Ep 6)
        foreach (string candidate in candidates)
        {
            string key = NormalizeTitleKey(candidate);
            if (_showCache.TryGetValue(key, out var cached) && cached.ExpiresAtUtc > DateTimeOffset.UtcNow)
            {
                var resolved = cached.ResolveEpisode(parsed.EpisodeNumber);
                if (resolved != null)
                    return resolved;
            }
        }

        // 2. Check if all candidates are currently negative-cached
        bool allNegativeCached = true;
        foreach (string candidate in candidates)
        {
            string key = NormalizeTitleKey(candidate);
            if (!_negativeCache.TryGetValue(key, out var negUntil) || negUntil <= DateTimeOffset.UtcNow)
            {
                allNegativeCached = false;
                break;
            }
        }
        if (allNegativeCached)
            return null;

        // 3. Query Anitale API across candidates
        bool hadTransientError = false;
        foreach (string candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string key = NormalizeTitleKey(candidate);
            if (_negativeCache.TryGetValue(key, out var negUntil) && negUntil > DateTimeOffset.UtcNow)
                continue;

            var (record, transientError) = await FetchShowRecordAsync(candidate, parsed.EpisodeNumber, cancellationToken)
                .ConfigureAwait(false);

            if (record != null)
            {
                StoreShowRecord(candidate, record);
                _ = SaveDiskCacheAsync();

                var info = record.ResolveEpisode(parsed.EpisodeNumber);
                if (info != null)
                    return info;
            }
            else if (transientError)
            {
                hadTransientError = true;
                _negativeCache[key] = DateTimeOffset.UtcNow.Add(TransientErrorBackoff);
            }
            else
            {
                _negativeCache[key] = DateTimeOffset.UtcNow.Add(NegativeCacheTtl);
            }
        }

        // Avoid keeping long negative cache if network had transient issues
        if (hadTransientError)
        {
            foreach (string candidate in candidates)
            {
                _negativeCache[NormalizeTitleKey(candidate)] = DateTimeOffset.UtcNow.Add(TransientErrorBackoff);
            }
        }

        return null;
    }

    private async Task<(CachedAnimeRecord? record, bool transientError)> FetchShowRecordAsync(
        string titleQuery,
        int episodeNumber,
        CancellationToken ct)
    {
        try
        {
            // Step A: Preferred fast lookup endpoint
            string lookupUrl = $"{_baseUrl}/api/fillers/lookup?title={Uri.EscapeDataString(titleQuery)}&ep={episodeNumber}";
            using (var resp = await _http.GetAsync(lookupUrl, ct).ConfigureAwait(false))
            {
                if (resp.StatusCode == HttpStatusCode.OK)
                {
                    string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var record = TryParseLookupOrDetailJson(json, titleQuery);
                    if (record != null)
                        return (record, false);
                }
                else if (resp.StatusCode != HttpStatusCode.NotFound &&
                         (int)resp.StatusCode >= 500)
                {
                    return (null, true);
                }
            }

            // Step B: Compatibility fallback via /api/fillers?q=... + /api/fillers/{malId or slug}
            string searchUrl = $"{_baseUrl}/api/fillers?q={Uri.EscapeDataString(titleQuery)}";
            using (var searchResp = await _http.GetAsync(searchUrl, ct).ConfigureAwait(false))
            {
                if (!searchResp.IsSuccessStatusCode)
                    return (null, (int)searchResp.StatusCode >= 500);

                string searchJson = await searchResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var matchedSummary = TryParseBestSearchMatch(searchJson, titleQuery);
                if (matchedSummary == null)
                    return (null, false);

                // Fetch full episode details if possible so titles and exact per-episode kinds are populated
                string idSegment = matchedSummary.MalId > 0
                    ? matchedSummary.MalId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : Uri.EscapeDataString(matchedSummary.Slug);

                if (!string.IsNullOrWhiteSpace(idSegment))
                {
                    try
                    {
                        string detailUrl = $"{_baseUrl}/api/fillers/{idSegment}";
                        using var detailResp = await _http.GetAsync(detailUrl, ct).ConfigureAwait(false);
                        if (detailResp.IsSuccessStatusCode)
                        {
                            string detailJson = await detailResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                            var detailed = TryParseLookupOrDetailJson(detailJson, titleQuery);
                            if (detailed != null)
                                return (detailed, false);
                        }
                    }
                    catch
                    {
                        // Fallback cleanly to summary ranges below if detail fetch failed
                    }
                }

                // If summary item already contains ranges, we can still classify episodes offline
                if (matchedSummary.HasAnyData)
                    return (matchedSummary, false);

                return (null, false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Network timeout, DNS failure, SSL error -> silent offline degradation
            return (null, true);
        }
    }

    private void StoreShowRecord(string queryTitle, CachedAnimeRecord record)
    {
        record.ExpiresAtUtc = DateTimeOffset.UtcNow.Add(PositiveCacheTtl);

        foreach (string alias in new[] { queryTitle, record.Title, record.TitleFa, record.Slug })
        {
            string k = NormalizeTitleKey(alias);
            if (!string.IsNullOrEmpty(k))
            {
                _showCache[k] = record;
                _negativeCache.TryRemove(k, out _);
            }
        }
    }

    private static IReadOnlyList<string> BuildTitleCandidates(AnimeParseResult parsed)
    {
        var list = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(parsed.AlternateSeasonTitle))
            list.Add(parsed.AlternateSeasonTitle);
        if (!string.IsNullOrWhiteSpace(parsed.AnimeTitle) &&
            !list.Contains(parsed.AnimeTitle, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(parsed.AnimeTitle);
        }
        return list;
    }

    public static string NormalizeTitleKey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;
        string lower = raw.Trim().ToLowerInvariant();
        return Regex.Replace(lower, @"[^\p{L}\p{N}]+", " ").Trim();
    }

    // ──────────────────────────────────────────────────────────────────
    // JSON Parsing (Resilient to /lookup, /{id}, and ?q= payloads)
    // ──────────────────────────────────────────────────────────────────

    internal static CachedAnimeRecord? TryParseLookupOrDetailJson(string json, string fallbackQuery)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("ok", out var okProp) && okProp.ValueKind == JsonValueKind.False)
                return null;

            JsonElement showEl = root;
            if (root.TryGetProperty("show", out var nestedShow) && nestedShow.ValueKind == JsonValueKind.Object)
                showEl = nestedShow;
            else if (root.TryGetProperty("data", out var nestedData) && nestedData.ValueKind == JsonValueKind.Object)
                showEl = nestedData;

            var record = ParseShowElement(showEl);
            if (record == null)
                return null;

            // If title match quality check is needed (e.g. lookup returns an unrelated popular fallback? Check loose relevance)
            if (root.TryGetProperty("episode", out var epEl) && epEl.ValueKind == JsonValueKind.Object)
            {
                var single = ParseEpisodeElement(epEl);
                if (single != null)
                    record.Episodes[single.Number] = single;
            }

            if (root.TryGetProperty("episodes", out var epsEl) && epsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in epsEl.EnumerateArray())
                {
                    var ep = ParseEpisodeElement(item);
                    if (ep != null)
                        record.Episodes[ep.Number] = ep;
                }
            }

            if (!record.HasAnyData &&
                root.TryGetProperty("kind", out var topKind) &&
                topKind.ValueKind == JsonValueKind.String &&
                root.TryGetProperty("ep", out var topEp) &&
                topEp.TryGetInt32(out int epNo))
            {
                record.Episodes[epNo] = new CachedEpisodeEntry
                {
                    Number = epNo,
                    Kind = AnimeEpisodeFillerInfo.ParseKind(topKind.GetString())
                };
            }

            if (!record.HasAnyData)
                return null;

            return IsReasonableMatch(fallbackQuery, record.Title, record.TitleFa, record.Slug) ? record : null;
        }
        catch
        {
            return null;
        }
    }

    internal static CachedAnimeRecord? TryParseBestSearchMatch(string json, string queryTitle)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            JsonElement itemsEl;
            if (root.TryGetProperty("items", out itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
            {
            }
            else if (root.ValueKind == JsonValueKind.Array)
            {
                itemsEl = root;
            }
            else
            {
                return null;
            }

            CachedAnimeRecord? best = null;
            int bestScore = int.MinValue;

            foreach (var el in itemsEl.EnumerateArray())
            {
                var candidate = ParseShowElement(el);
                if (candidate == null) continue;

                int score = ComputeMatchScore(queryTitle, candidate.Title, candidate.TitleFa, candidate.Slug);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }

            return bestScore >= 40 ? best : null;
        }
        catch
        {
            return null;
        }
    }

    private static CachedAnimeRecord? ParseShowElement(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;

        string title = GetStringProp(el, "title") ?? string.Empty;
        string titleFa = GetStringProp(el, "titleFa") ?? GetStringProp(el, "title_fa") ?? string.Empty;
        string slug = GetStringProp(el, "slug") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(slug))
            return null;

        int malId = GetIntProp(el, "malId") ?? GetIntProp(el, "mal_id") ?? 0;
        int fillerPct = GetIntProp(el, "fillerPercent") ?? GetIntProp(el, "filler_percent") ?? 0;

        var record = new CachedAnimeRecord
        {
            Title = title,
            TitleFa = titleFa,
            Slug = slug,
            MalId = malId,
            FillerPercent = fillerPct
        };

        if (el.TryGetProperty("ranges", out var rangesEl) && rangesEl.ValueKind == JsonValueKind.Object)
        {
            ParseRangeArray(rangesEl, "canon", record.CanonRanges);
            ParseRangeArray(rangesEl, "filler", record.FillerRanges);
            ParseRangeArray(rangesEl, "mixed", record.MixedRanges);
            ParseRangeArray(rangesEl, "recap", record.RecapRanges);
        }

        if (el.TryGetProperty("episodes", out var epsEl) && epsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in epsEl.EnumerateArray())
            {
                var ep = ParseEpisodeElement(item);
                if (ep != null)
                    record.Episodes[ep.Number] = ep;
            }
        }

        return record;
    }

    private static CachedEpisodeEntry? ParseEpisodeElement(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;

        int? num = GetIntProp(el, "number") ?? GetIntProp(el, "ep") ?? GetIntProp(el, "episode");
        if (!num.HasValue || num.Value <= 0) return null;

        string? kindRaw = GetStringProp(el, "kind") ?? GetStringProp(el, "type") ?? GetStringProp(el, "status");
        var kind = AnimeEpisodeFillerInfo.ParseKind(kindRaw);
        if (kind == AnimeFillerKind.Unknown) return null;

        return new CachedEpisodeEntry
        {
            Number = num.Value,
            Kind = kind,
            Title = GetStringProp(el, "title") ?? string.Empty,
            TitleFa = GetStringProp(el, "titleFa") ?? GetStringProp(el, "title_fa") ?? string.Empty
        };
    }

    private static void ParseRangeArray(JsonElement rangesEl, string propName, List<EpisodeRange> dest)
    {
        if (!rangesEl.TryGetProperty(propName, out var arr) || arr.ValueKind != JsonValueKind.Array)
            return;

        foreach (var r in arr.EnumerateArray())
        {
            int? start = GetIntProp(r, "start") ?? GetIntProp(r, "from");
            int? end = GetIntProp(r, "end") ?? GetIntProp(r, "to") ?? start;
            if (start.HasValue && end.HasValue && start.Value > 0 && end.Value >= start.Value)
                dest.Add(new EpisodeRange { Start = start.Value, End = end.Value });
        }
    }

    private static int ComputeMatchScore(string query, string title, string titleFa, string slug)
    {
        string q = NormalizeTitleKey(query);
        if (string.IsNullOrEmpty(q)) return 0;

        int best = 0;
        foreach (string candidate in new[] { title, titleFa, slug.Replace('-', ' ') })
        {
            string c = NormalizeTitleKey(candidate);
            if (string.IsNullOrEmpty(c)) continue;

            if (c == q) return 100;
            if (c.StartsWith(q, StringComparison.Ordinal) || q.StartsWith(c, StringComparison.Ordinal))
                best = Math.Max(best, 80 - Math.Abs(c.Length - q.Length));

            var qWords = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var cWords = c.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int shared = qWords.Intersect(cWords, StringComparer.Ordinal).Count();
            if (shared > 0)
            {
                int coverage = (shared * 100) / Math.Max(qWords.Length, cWords.Length);
                best = Math.Max(best, coverage);
            }
        }
        return best;
    }

    private static bool IsReasonableMatch(string query, string title, string titleFa, string slug)
        => ComputeMatchScore(query, title, titleFa, slug) >= 40;

    private static string? GetStringProp(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static int? GetIntProp(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out int v)
            ? v
            : null;

    // ──────────────────────────────────────────────────────────────────
    // Optional Local JSON Cache Persistence
    // ──────────────────────────────────────────────────────────────────

    private void EnsureDiskCacheLoadedSync()
    {
        if (_diskLoaded || string.IsNullOrEmpty(_cacheFilePath)) return;
        _diskLoaded = true;
        try
        {
            if (!File.Exists(_cacheFilePath)) return;
            string json = File.ReadAllText(_cacheFilePath);
            LoadCacheEntriesFromJson(json);
        }
        catch { }
    }

    private async Task EnsureDiskCacheLoadedAsync(CancellationToken ct)
    {
        if (_diskLoaded || string.IsNullOrEmpty(_cacheFilePath)) return;
        await _diskIoLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_diskLoaded) return;
            _diskLoaded = true;
            if (!File.Exists(_cacheFilePath)) return;
            string json = await File.ReadAllTextAsync(_cacheFilePath, ct).ConfigureAwait(false);
            LoadCacheEntriesFromJson(json);
        }
        catch { }
        finally
        {
            _diskIoLock.Release();
        }
    }

    private void LoadCacheEntriesFromJson(string json)
    {
        var items = JsonSerializer.Deserialize<List<CachedAnimeRecord>>(json);
        if (items == null) return;
        var now = DateTimeOffset.UtcNow;
        foreach (var rec in items)
        {
            if (rec.ExpiresAtUtc <= now) continue;
            foreach (string alias in new[] { rec.Title, rec.TitleFa, rec.Slug })
            {
                string k = NormalizeTitleKey(alias);
                if (!string.IsNullOrEmpty(k))
                    _showCache[k] = rec;
            }
        }
    }

    private async Task SaveDiskCacheAsync()
    {
        if (string.IsNullOrEmpty(_cacheFilePath)) return;
        await _diskIoLock.WaitAsync().ConfigureAwait(false);
        try
        {
            string? dir = Path.GetDirectoryName(_cacheFilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var now = DateTimeOffset.UtcNow;
            var distinct = _showCache.Values
                .Where(r => r.ExpiresAtUtc > now)
                .GroupBy(r => r.MalId > 0 ? $"m:{r.MalId}" : $"s:{r.Slug}")
                .Select(g => g.First())
                .OrderByDescending(r => r.ExpiresAtUtc)
                .Take(MaxDiskCacheEntries)
                .ToList();

            string json = JsonSerializer.Serialize(distinct);
            await File.WriteAllTextAsync(_cacheFilePath, json).ConfigureAwait(false);
        }
        catch { }
        finally
        {
            _diskIoLock.Release();
        }
    }

    // ──────────────────────────────────────────────────────────────────
    // Internal Cache Models
    // ──────────────────────────────────────────────────────────────────

    internal sealed class CachedAnimeRecord
    {
        public string Title { get; set; } = string.Empty;
        public string TitleFa { get; set; } = string.Empty;
        public string Slug { get; set; } = string.Empty;
        public int MalId { get; set; }
        public int FillerPercent { get; set; }
        public DateTimeOffset ExpiresAtUtc { get; set; }
        public Dictionary<int, CachedEpisodeEntry> Episodes { get; set; } = new();
        public List<EpisodeRange> CanonRanges { get; set; } = new();
        public List<EpisodeRange> FillerRanges { get; set; } = new();
        public List<EpisodeRange> MixedRanges { get; set; } = new();
        public List<EpisodeRange> RecapRanges { get; set; } = new();

        public bool HasAnyData =>
            Episodes.Count > 0 || CanonRanges.Count > 0 || FillerRanges.Count > 0 ||
            MixedRanges.Count > 0 || RecapRanges.Count > 0;

        public AnimeEpisodeFillerInfo? ResolveEpisode(int ep)
        {
            if (ep <= 0) return null;

            string epTitle = string.Empty;
            string epTitleFa = string.Empty;
            AnimeFillerKind kind = AnimeFillerKind.Unknown;

            if (Episodes.TryGetValue(ep, out var entry))
            {
                kind = entry.Kind;
                epTitle = entry.Title;
                epTitleFa = entry.TitleFa;
            }

            if (kind == AnimeFillerKind.Unknown)
            {
                if (FillerRanges.Any(r => ep >= r.Start && ep <= r.End)) kind = AnimeFillerKind.Filler;
                else if (MixedRanges.Any(r => ep >= r.Start && ep <= r.End)) kind = AnimeFillerKind.Mixed;
                else if (RecapRanges.Any(r => ep >= r.Start && ep <= r.End)) kind = AnimeFillerKind.Recap;
                else if (CanonRanges.Any(r => ep >= r.Start && ep <= r.End)) kind = AnimeFillerKind.Canon;
            }

            if (kind == AnimeFillerKind.Unknown) return null;

            return new AnimeEpisodeFillerInfo
            {
                AnimeTitle = Title,
                AnimeTitleFa = TitleFa,
                Slug = Slug,
                MalId = MalId,
                EpisodeNumber = ep,
                Kind = kind,
                EpisodeTitle = epTitle,
                EpisodeTitleFa = epTitleFa,
                FillerPercent = FillerPercent
            };
        }
    }

    internal sealed class CachedEpisodeEntry
    {
        public int Number { get; set; }
        public AnimeFillerKind Kind { get; set; }
        public string Title { get; set; } = string.Empty;
        public string TitleFa { get; set; } = string.Empty;
    }

    internal sealed class EpisodeRange
    {
        public int Start { get; set; }
        public int End { get; set; }
    }
}
