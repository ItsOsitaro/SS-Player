using System.IO;

namespace SSPlayer.Services;

/// <summary>
/// Represents an mpv Lua script file discovered in the scripts directory.
/// </summary>
public sealed class LuaScriptEntry
{
    public string FileName { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
}

/// <summary>
/// Manages user Lua scripts in the scripts folder by toggling .lua and .lua.disabled extensions.
/// </summary>
public sealed class LuaScriptService
{
    private const string LuaExtension = ".lua";
    private const string DisabledSuffix = ".lua.disabled";

    public string ScriptsDirectory { get; }

    private readonly object _lock = new();

    public LuaScriptService(string? customFolder = null)
    {
        ScriptsDirectory = customFolder ?? AppPaths.ScriptsDirectory;
        EnsureDirectory();
    }

    private void EnsureDirectory()
    {
        try
        {
            AppPaths.EnsureDirectory(ScriptsDirectory);
        }
        catch
        {
            // Ignore directory creation errors
        }
    }

    public List<LuaScriptEntry> ListScripts()
    {
        lock (_lock)
        {
            if (!Directory.Exists(ScriptsDirectory))
                return new List<LuaScriptEntry>();

            var byLogicalName = new Dictionary<string, LuaScriptEntry>(StringComparer.OrdinalIgnoreCase);

            try
            {
                foreach (string path in Directory.EnumerateFiles(ScriptsDirectory, "*", SearchOption.TopDirectoryOnly))
                {
                    string name = Path.GetFileName(path);
                    if (name.EndsWith(LuaExtension, StringComparison.OrdinalIgnoreCase))
                    {
                        byLogicalName[name] = new LuaScriptEntry
                        {
                            FileName = name,
                            FullPath = path,
                            IsEnabled = true
                        };
                    }
                    else if (name.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase))
                    {
                        string logicalName = name[..^".disabled".Length];
                        if (!byLogicalName.ContainsKey(logicalName))
                        {
                            byLogicalName[logicalName] = new LuaScriptEntry
                            {
                                FileName = logicalName,
                                FullPath = path,
                                IsEnabled = false
                            };
                        }
                    }
                }
            }
            catch
            {
                return new List<LuaScriptEntry>();
            }

            return byLogicalName.Values
                .OrderBy(e => e.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public bool SetScriptEnabled(string fileName, bool enabled)
    {
        string? logicalName = NormalizeLogicalLuaFileName(fileName);
        if (logicalName == null)
            return false;

        lock (_lock)
        {
            EnsureDirectory();

            string enabledPath = Path.Combine(ScriptsDirectory, logicalName);
            string disabledPath = enabledPath + ".disabled";

            try
            {
                if (enabled)
                {
                    if (File.Exists(disabledPath))
                    {
                        File.Move(disabledPath, enabledPath, overwrite: true);
                        return true;
                    }

                    return File.Exists(enabledPath);
                }
                else
                {
                    if (File.Exists(enabledPath))
                    {
                        File.Move(enabledPath, disabledPath, overwrite: true);
                        return true;
                    }

                    return File.Exists(disabledPath);
                }
            }
            catch
            {
                return false;
            }
        }
    }

    public List<string> GetEnabledScriptPaths()
    {
        return ListScripts()
            .Where(s => s.IsEnabled)
            .Select(s => s.FullPath)
            .ToList();
    }

    private static string? NormalizeLogicalLuaFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return null;

        string name = Path.GetFileName(fileName.Trim());
        if (string.IsNullOrWhiteSpace(name))
            return null;

        if (name.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^".disabled".Length];
        }

        if (!name.EndsWith(LuaExtension, StringComparison.OrdinalIgnoreCase) ||
            name.Length <= LuaExtension.Length)
        {
            return null;
        }

        return name;
    }
}
