using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace SSPlayer.Services;

public sealed record EpgProgram(
    string ChannelId,
    string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    string Description);

/// <summary>
/// Loads and queries XMLTV Electronic Program Guide (EPG) schedules for IPTV channels.
/// </summary>
public sealed class EpgService
{
    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private static readonly Regex XmltvDateRegex = new(
        @"^(\d{8,14})\s*([+-]\d{2}:?\d{2}|Z|UTC)?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly object _lock = new();
    private List<EpgProgram> _programs = new();
    private Dictionary<string, HashSet<string>> _nameToChannelIds = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<EpgProgram> ParseXmltv(string? xmlContent)
    {
        if (string.IsNullOrWhiteSpace(xmlContent))
            return Array.Empty<EpgProgram>();

        XDocument document;
        try
        {
            document = XDocument.Parse(xmlContent, LoadOptions.None);
        }
        catch
        {
            return Array.Empty<EpgProgram>();
        }

        XElement? root = document.Root;
        if (root is null)
            return Array.Empty<EpgProgram>();

        var nameMap = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement channelEl in root.Elements("channel"))
        {
            string? id = channelEl.Attribute("id")?.Value.Trim();
            if (string.IsNullOrWhiteSpace(id))
                continue;

            AddChannelAlias(nameMap, id, id);
            foreach (XElement displayNameEl in channelEl.Elements("display-name"))
            {
                string displayName = displayNameEl.Value.Trim();
                if (!string.IsNullOrWhiteSpace(displayName))
                {
                    AddChannelAlias(nameMap, displayName, id);
                }
            }
        }

        var parsedPrograms = new List<EpgProgram>();
        foreach (XElement progEl in root.Elements("programme"))
        {
            string? channelId = progEl.Attribute("channel")?.Value.Trim();
            if (string.IsNullOrWhiteSpace(channelId))
                continue;

            string? startRaw = progEl.Attribute("start")?.Value;
            if (!TryParseXmltvDate(startRaw, out DateTimeOffset start))
                continue;

            string? stopRaw = progEl.Attribute("stop")?.Value;
            if (!TryParseXmltvDate(stopRaw, out DateTimeOffset end) || end < start)
            {
                end = start;
            }

            string title = progEl.Element("title")?.Value.Trim() ?? string.Empty;
            string description = progEl.Element("desc")?.Value.Trim() ?? string.Empty;

            parsedPrograms.Add(new EpgProgram(channelId, title, start, end, description));
        }

        parsedPrograms.Sort((a, b) => a.Start.CompareTo(b.Start));

        lock (_lock)
        {
            _programs = parsedPrograms;
            _nameToChannelIds = nameMap;
        }

        return parsedPrograms;
    }

    public async Task<IReadOnlyList<EpgProgram>> LoadFromUrlAsync(string xmltvUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(xmltvUrl))
            return Array.Empty<EpgProgram>();

        using HttpResponseMessage response = await SharedHttpClient
            .GetAsync(xmltvUrl, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        string xmlContent = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseXmltv(xmlContent);
    }

    public EpgProgram? GetCurrentProgram(string? channelIdOrName, DateTimeOffset? now = null)
    {
        if (string.IsNullOrWhiteSpace(channelIdOrName))
            return null;

        string lookup = channelIdOrName.Trim();
        DateTimeOffset targetTime = now ?? DateTimeOffset.UtcNow;

        List<EpgProgram> programsSnapshot;
        HashSet<string>? mappedIds;

        lock (_lock)
        {
            programsSnapshot = _programs;
            _nameToChannelIds.TryGetValue(lookup, out mappedIds);
        }

        foreach (EpgProgram program in programsSnapshot)
        {
            bool channelMatches =
                string.Equals(program.ChannelId, lookup, StringComparison.OrdinalIgnoreCase) ||
                (mappedIds is not null && mappedIds.Contains(program.ChannelId));

            if (!channelMatches)
                continue;

            if (program.Start <= targetTime &&
                (targetTime < program.End || (program.End == program.Start && targetTime == program.Start)))
            {
                return program;
            }
        }

        return null;
    }

    private static void AddChannelAlias(
        Dictionary<string, HashSet<string>> map,
        string alias,
        string channelId)
    {
        if (!map.TryGetValue(alias, out HashSet<string>? ids))
        {
            ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            map[alias] = ids;
        }

        ids.Add(channelId);
    }

    private static bool TryParseXmltvDate(string? raw, out DateTimeOffset result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        string trimmed = raw.Trim();
        Match match = XmltvDateRegex.Match(trimmed);
        if (match.Success)
        {
            string digits = match.Groups[1].Value;
            string dateFormat = digits.Length switch
            {
                8 => "yyyyMMdd",
                10 => "yyyyMMddHH",
                12 => "yyyyMMddHHmm",
                14 => "yyyyMMddHHmmss",
                _ => string.Empty
            };

            if (!string.IsNullOrEmpty(dateFormat) &&
                DateTime.TryParseExact(
                    digits,
                    dateFormat,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateTime datePart))
            {
                TimeSpan offset = TimeSpan.Zero;
                if (match.Groups[2].Success && !TryParseOffset(match.Groups[2].Value, out offset))
                {
                    return false;
                }

                result = new DateTimeOffset(DateTime.SpecifyKind(datePart, DateTimeKind.Unspecified), offset);
                return true;
            }
        }

        return DateTimeOffset.TryParse(
            trimmed,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out result);
    }

    private static bool TryParseOffset(string rawOffset, out TimeSpan offset)
    {
        offset = TimeSpan.Zero;
        if (string.Equals(rawOffset, "Z", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(rawOffset, "UTC", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string cleaned = rawOffset.Replace(":", string.Empty, StringComparison.Ordinal);
        if (cleaned.Length != 5)
            return false;

        int sign = cleaned[0] switch
        {
            '+' => 1,
            '-' => -1,
            _ => 0
        };

        if (sign == 0)
            return false;

        if (!int.TryParse(cleaned.AsSpan(1, 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hours) ||
            !int.TryParse(cleaned.AsSpan(3, 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes))
        {
            return false;
        }

        if (hours > 23 || minutes > 59)
            return false;

        offset = new TimeSpan(sign * hours, sign * minutes, 0);
        return true;
    }
}
