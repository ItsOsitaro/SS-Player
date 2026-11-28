using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace SSPlayer.Services;

/// <summary>
/// Exports and imports SS Player configuration, user data, and custom shaders as ZIP archives
/// with atomic writes and zip-slip path traversal protection.
/// </summary>
public sealed class BackupService
{
    public static readonly IReadOnlyList<string> BackupFiles = new[]
    {
        "config.json",
        "keybindings.json",
        "bookmarks.json",
        "history.json",
        "profiles.json",
        "highlights.json",
        "network_shares.json",
        "auto_rules.json"
    };

    private static readonly HashSet<string> AllowedJsonFiles = new(BackupFiles, StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> AllowedShaderExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".glsl",
        ".hook",
        ".shader",
        ".hlsl"
    };

    public int ExportBackup(string destZipPath, string? sourceDataDir = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destZipPath);

        string dataDir = string.IsNullOrWhiteSpace(sourceDataDir)
            ? AppPaths.DataDirectory
            : sourceDataDir;

        string fullDestZip = Path.GetFullPath(destZipPath);
        string? destParent = Path.GetDirectoryName(fullDestZip);
        if (!string.IsNullOrWhiteSpace(destParent))
        {
            AppPaths.EnsureDirectory(destParent);
        }

        string tempZipPath = fullDestZip + "." + Guid.NewGuid().ToString("N") + ".tmp";
        int exportedCount = 0;

        try
        {
            using (ZipArchive archive = ZipFile.Open(tempZipPath, ZipArchiveMode.Create))
            {
                foreach (string fileName in BackupFiles)
                {
                    string srcFile = Path.Combine(dataDir, fileName);
                    if (File.Exists(srcFile))
                    {
                        archive.CreateEntryFromFile(srcFile, fileName, CompressionLevel.Optimal);
                        exportedCount++;
                    }
                }

                string shadersDir = Path.Combine(dataDir, "shaders");
                if (Directory.Exists(shadersDir))
                {
                    var options = new EnumerationOptions
                    {
                        IgnoreInaccessible = true,
                        RecurseSubdirectories = true
                    };

                    foreach (string shaderPath in Directory.EnumerateFiles(shadersDir, "*", options))
                    {
                        string ext = Path.GetExtension(shaderPath);
                        if (!AllowedShaderExtensions.Contains(ext))
                            continue;

                        string relativeEntry = Path.GetRelativePath(dataDir, shaderPath).Replace('\\', '/');
                        archive.CreateEntryFromFile(shaderPath, relativeEntry, CompressionLevel.Optimal);
                        exportedCount++;
                    }
                }
            }

            File.Move(tempZipPath, fullDestZip, overwrite: true);
            return exportedCount;
        }
        finally
        {
            TryDeleteFile(tempZipPath);
        }
    }

    public int ImportBackup(string srcZipPath, string? destDataDir = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(srcZipPath);

        string fullSrcZip = Path.GetFullPath(srcZipPath);
        if (!File.Exists(fullSrcZip))
        {
            throw new FileNotFoundException("Backup archive not found.", fullSrcZip);
        }

        string dataDir = string.IsNullOrWhiteSpace(destDataDir)
            ? AppPaths.DataDirectory
            : destDataDir;

        AppPaths.EnsureDirectory(dataDir);

        string fullDataDir = Path.GetFullPath(dataDir);
        string rootWithSeparator = fullDataDir.EndsWith(Path.DirectorySeparatorChar)
            ? fullDataDir
            : fullDataDir + Path.DirectorySeparatorChar;

        int importedCount = 0;

        using ZipArchive archive = ZipFile.OpenRead(fullSrcZip);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) ||
                entry.FullName.EndsWith('/') ||
                entry.FullName.EndsWith('\\'))
            {
                continue;
            }

            string normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrWhiteSpace(normalized))
                continue;

            string? targetRelativePath = ResolveAllowedRelativePath(normalized);
            if (targetRelativePath is null)
                continue;

            string candidatePath = Path.GetFullPath(Path.Combine(fullDataDir, targetRelativePath));
            if (!candidatePath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? targetParent = Path.GetDirectoryName(candidatePath);
            if (!string.IsNullOrWhiteSpace(targetParent))
            {
                AppPaths.EnsureDirectory(targetParent);
            }

            string tempTarget = candidatePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                entry.ExtractToFile(tempTarget, overwrite: true);
                File.Move(tempTarget, candidatePath, overwrite: true);
                importedCount++;
            }
            finally
            {
                TryDeleteFile(tempTarget);
            }
        }

        return importedCount;
    }

    private static string? ResolveAllowedRelativePath(string normalizedEntry)
    {
        string[] segments = normalizedEntry.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            return null;

        foreach (string seg in segments)
        {
            if (seg is "." or "..")
                return null;
        }

        if (segments.Length == 1)
        {
            string fileName = segments[0];
            if (AllowedJsonFiles.Contains(fileName))
                return fileName;

            if (AllowedShaderExtensions.Contains(Path.GetExtension(fileName)))
                return Path.Combine("shaders", fileName);

            return null;
        }

        if (string.Equals(segments[0], "shaders", StringComparison.OrdinalIgnoreCase) &&
            AllowedShaderExtensions.Contains(Path.GetExtension(segments[^1])))
        {
            return Path.Combine(segments);
        }

        return null;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }
}
