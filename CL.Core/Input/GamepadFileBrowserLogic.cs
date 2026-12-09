using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CL.Core.Input;

public sealed record QuickPlaceItem(string Label, string Path, string Kind);

public sealed record FileBrowserEntry(string Name, string FullPath, bool IsDirectory, long SizeBytes);

public static class GamepadFileBrowserLogic
{
    public static HashSet<string> ParseAllowedExtensions(IEnumerable<string>? patterns)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (patterns == null) return result;

        foreach (string rawPattern in patterns)
        {
            if (string.IsNullOrWhiteSpace(rawPattern)) continue;
            string[] tokens = rawPattern.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawToken in tokens)
            {
                string token = rawToken.Trim();
                if (string.IsNullOrEmpty(token)) continue;
                if (token == "*" || token == "*.*")
                {
                    result.Clear();
                    return result;
                }

                if (token.StartsWith("*.", StringComparison.Ordinal))
                {
                    token = token.Substring(1);
                }
                else if (token.StartsWith('*'))
                {
                    token = token.TrimStart('*');
                }

                if (string.IsNullOrEmpty(token)) continue;
                if (!token.StartsWith('.'))
                {
                    token = "." + token;
                }

                result.Add(token);
            }
        }

        return result;
    }

    public static bool MatchesAllowedExtensions(string fileName, IReadOnlySet<string>? allowedExtensions)
    {
        if (allowedExtensions == null || allowedExtensions.Count == 0)
        {
            return true;
        }

        string ext = Path.GetExtension(fileName);
        return !string.IsNullOrEmpty(ext) && allowedExtensions.Contains(ext);
    }

    public static IReadOnlyList<FileBrowserEntry> ListEntries(
        string directoryPath,
        bool foldersOnly,
        IReadOnlySet<string>? allowedExtensions)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return Array.Empty<FileBrowserEntry>();
        }

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false
        };

        var dirs = new List<FileBrowserEntry>();
        try
        {
            foreach (string dir in Directory.EnumerateDirectories(directoryPath, "*", options))
            {
                string name = Path.GetFileName(dir);
                if (string.IsNullOrEmpty(name)) continue;
                dirs.Add(new FileBrowserEntry(name, dir, IsDirectory: true, SizeBytes: 0));
            }
        }
        catch
        {
        }

        dirs.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));

        if (foldersOnly)
        {
            return dirs;
        }

        var files = new List<FileBrowserEntry>();
        try
        {
            foreach (string file in Directory.EnumerateFiles(directoryPath, "*", options))
            {
                string name = Path.GetFileName(file);
                if (string.IsNullOrEmpty(name)) continue;
                if (!MatchesAllowedExtensions(name, allowedExtensions)) continue;

                long size = 0;
                try
                {
                    size = new FileInfo(file).Length;
                }
                catch
                {
                }

                files.Add(new FileBrowserEntry(name, file, IsDirectory: false, SizeBytes: size));
            }
        }
        catch
        {
        }

        files.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));

        if (files.Count == 0)
        {
            return dirs;
        }

        var combined = new List<FileBrowserEntry>(dirs.Count + files.Count);
        combined.AddRange(dirs);
        combined.AddRange(files);
        return combined;
    }

    public static string? GetParentDirectory(string? currentPath)
    {
        if (string.IsNullOrWhiteSpace(currentPath)) return null;

        try
        {
            var info = new DirectoryInfo(currentPath);
            return info.Parent?.FullName;
        }
        catch
        {
            return null;
        }
    }

    public static string BuildSavePath(string directoryPath, string fileName, string? defaultExtension)
    {
        if (string.IsNullOrWhiteSpace(directoryPath)) return string.Empty;

        string trimmedName = (fileName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName)) return string.Empty;

        if (string.IsNullOrWhiteSpace(Path.GetExtension(trimmedName)) &&
            !string.IsNullOrWhiteSpace(defaultExtension))
        {
            string ext = defaultExtension.Trim();
            if (!ext.StartsWith('.'))
            {
                ext = "." + ext;
            }
            trimmedName += ext;
        }

        return Path.Combine(directoryPath, trimmedName);
    }

    public static IReadOnlyList<QuickPlaceItem> BuildQuickPlaces(
        string? launcherDataPath,
        Func<string, string>? localize = null)
    {
        string L(string key, string fallback)
        {
            string? val = localize?.Invoke(key);
            return string.IsNullOrWhiteSpace(val) ? fallback : val;
        }

        var seen = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var items = new List<QuickPlaceItem>();

        void AddIfExists(string label, string? rawPath, string kind)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) return;
            try
            {
                string full = Path.GetFullPath(rawPath);
                if (!Directory.Exists(full)) return;
                if (!seen.Add(full)) return;
                items.Add(new QuickPlaceItem(label, full, kind));
            }
            catch
            {
            }
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        AddIfExists(L("FilePicker.PlaceHome", "Домашня папка"), home, "Home");

        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        AddIfExists(L("FilePicker.PlaceDesktop", "Робочий стіл"), desktop, "Desktop");

        if (!string.IsNullOrWhiteSpace(home))
        {
            AddIfExists(L("FilePicker.PlaceDownloads", "Завантаження"), Path.Combine(home, "Downloads"), "Downloads");
        }

        AddIfExists(L("FilePicker.PlaceLauncher", ".ClMinecraft"), launcherDataPath, "Launcher");

        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady) continue;
                    string root = drive.RootDirectory.FullName;
                    string label = !string.IsNullOrWhiteSpace(drive.VolumeLabel)
                        ? $"{drive.VolumeLabel} ({drive.Name.TrimEnd('\\')})"
                        : drive.Name;
                    AddIfExists(label, root, "Drive");
                }
                catch
                {
                }
            }
        }
        catch
        {
        }

        if (OperatingSystem.IsLinux())
        {
            var mediaRoots = new List<string>();
            if (!string.IsNullOrWhiteSpace(Environment.UserName))
            {
                mediaRoots.Add(Path.Combine("/run/media", Environment.UserName));
            }
            mediaRoots.Add("/run/media");
            mediaRoots.Add("/media");

            foreach (string mediaRoot in mediaRoots)
            {
                if (!Directory.Exists(mediaRoot)) continue;
                try
                {
                    foreach (string sub in Directory.EnumerateDirectories(mediaRoot).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                    {
                        string leaf = Path.GetFileName(sub);
                        if (string.IsNullOrWhiteSpace(leaf)) continue;
                        AddIfExists(leaf, sub, "Drive");
                    }
                }
                catch
                {
                }
            }
        }

        return items;
    }
}
