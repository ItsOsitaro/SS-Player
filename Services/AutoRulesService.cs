using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace SSPlayer.Services;

/// <summary>
/// Configurable automation rule triggered by media path or local time of day.
/// </summary>
public sealed class AutoRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = false;
    public string TriggerType { get; set; } = "PathContains";
    public string TriggerValue { get; set; } = string.Empty;
    public string ActionType { get; set; } = "Shader";
    public string ActionValue { get; set; } = string.Empty;
}

/// <summary>
/// Evaluates and persists context-aware playback automation rules in auto_rules.json.
/// </summary>
public sealed class AutoRulesService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string FolderPath { get; }
    public string FilePath { get; }

    private readonly object _lock = new();

    public AutoRulesService(string? customFolder = null)
    {
        FolderPath = customFolder ?? AppPaths.DataDirectory;
        FilePath = Path.Combine(FolderPath, "auto_rules.json");
        EnsureInitialized();
    }

    private void EnsureInitialized()
    {
        lock (_lock)
        {
            try
            {
                AppPaths.EnsureDirectory(FolderPath);
                if (!File.Exists(FilePath))
                {
                    WriteRulesInternal(CreateDefaultRules());
                }
            }
            catch
            {
                // Ignore initialization errors
            }
        }
    }

    public List<AutoRule> LoadRules()
    {
        lock (_lock)
        {
            return ReadRulesInternal();
        }
    }

    public void SaveRules(IEnumerable<AutoRule> rules)
    {
        if (rules == null)
            return;

        lock (_lock)
        {
            WriteRulesInternal(rules.ToList());
        }
    }

    public void AddOrUpdateRule(AutoRule rule)
    {
        if (rule == null)
            return;

        lock (_lock)
        {
            var rules = ReadRulesInternal();
            string id = string.IsNullOrWhiteSpace(rule.Id) ? Guid.NewGuid().ToString("N") : rule.Id;
            rule.Id = id;

            int existingIndex = rules.FindIndex(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
            if (existingIndex >= 0)
            {
                rules[existingIndex] = rule;
            }
            else
            {
                rules.Add(rule);
            }

            WriteRulesInternal(rules);
        }
    }

    public bool RemoveRule(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;

        lock (_lock)
        {
            var rules = ReadRulesInternal();
            int removed = rules.RemoveAll(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
            {
                WriteRulesInternal(rules);
                return true;
            }

            return false;
        }
    }

    public List<AutoRule> EvaluateMatchingRules(string filePath, TimeSpan currentLocalTime)
    {
        var matches = new List<AutoRule>();

        lock (_lock)
        {
            var rules = ReadRulesInternal();
            foreach (var rule in rules)
            {
                if (!rule.Enabled)
                    continue;

                if (IsRuleMatched(rule, filePath, currentLocalTime))
                {
                    matches.Add(rule);
                }
            }
        }

        return matches;
    }

    private static bool IsRuleMatched(AutoRule rule, string filePath, TimeSpan currentLocalTime)
    {
        if (string.IsNullOrWhiteSpace(rule.TriggerType) || string.IsNullOrWhiteSpace(rule.TriggerValue))
            return false;

        if (string.Equals(rule.TriggerType, "PathContains", StringComparison.OrdinalIgnoreCase))
        {
            return !string.IsNullOrWhiteSpace(filePath) &&
                   filePath.Contains(rule.TriggerValue.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        if (string.Equals(rule.TriggerType, "TimeAfter", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseTimeThreshold(rule.TriggerValue, out var threshold))
            {
                TimeSpan timeOfDay = NormalizeTimeOfDay(currentLocalTime);
                return timeOfDay >= threshold;
            }

            return false;
        }

        return false;
    }

    private static bool TryParseTimeThreshold(string raw, out TimeSpan result)
    {
        string trimmed = raw.Trim();
        if (TimeSpan.TryParse(trimmed, CultureInfo.InvariantCulture, out result))
        {
            result = NormalizeTimeOfDay(result);
            return true;
        }

        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hour) &&
            hour >= 0 && hour < 24)
        {
            result = TimeSpan.FromHours(hour);
            return true;
        }

        result = TimeSpan.Zero;
        return false;
    }

    private static TimeSpan NormalizeTimeOfDay(TimeSpan value)
    {
        long ticks = value.Ticks % TimeSpan.TicksPerDay;
        if (ticks < 0)
            ticks += TimeSpan.TicksPerDay;

        return TimeSpan.FromTicks(ticks);
    }

    private List<AutoRule> ReadRulesInternal()
    {
        if (!File.Exists(FilePath))
            return CreateDefaultRules();

        try
        {
            string json = File.ReadAllText(FilePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
                return CreateDefaultRules();

            return JsonSerializer.Deserialize<List<AutoRule>>(json) ?? CreateDefaultRules();
        }
        catch
        {
            return CreateDefaultRules();
        }
    }

    private void WriteRulesInternal(List<AutoRule> rules)
    {
        string tempPath = FilePath + ".tmp";
        try
        {
            AppPaths.EnsureDirectory(FolderPath);
            string json = JsonSerializer.Serialize(rules, JsonOptions);
            File.WriteAllText(tempPath, json, Encoding.UTF8);
            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch
            {
                // Ignore temp cleanup failure
            }
        }
    }

    private static List<AutoRule> CreateDefaultRules()
    {
        return new List<AutoRule>
        {
            new()
            {
                Id = "starter-anime-shader",
                Name = "Anime Folder -> Anime4K Fast",
                Enabled = false,
                TriggerType = "PathContains",
                TriggerValue = "Anime",
                ActionType = "Shader",
                ActionValue = "Anime4K Fast"
            },
            new()
            {
                Id = "starter-late-night",
                Name = "Late Night (23:00+) -> NightMode",
                Enabled = false,
                TriggerType = "TimeAfter",
                TriggerValue = "23:00",
                ActionType = "NightMode",
                ActionValue = "true"
            }
        };
    }
}
