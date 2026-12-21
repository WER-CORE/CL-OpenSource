using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CL.Core.Input;

public sealed record QuickPlaceItem(string Label, string Path, string Kind);

public sealed record FileBrowserEntry(string Name, string FullPath, bool IsDirectory, long SizeBytes);

public sealed record FileOperationResult(bool Success, string? ResultPath = null, string? ErrorMessage = null);

public static class GamepadFileBrowserLogic
{
    public const long DefaultMaxPreviewBytes = 256 * 1024;

    private static readonly HashSet<string> PreviewableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".log",
        ".txt",
        ".json",
        ".toml",
        ".properties",
        ".yml",
        ".yaml",
        ".cfg",
        ".ini",
        ".conf",
        ".md",
        ".xml",
        ".csv",
        ".mcmeta",
        ".lang"
    };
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
        IReadOnlySet<string>? allowedExtensions,
        string? searchQuery = null)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return Array.Empty<FileBrowserEntry>();
        }

        string? query = string.IsNullOrWhiteSpace(searchQuery) ? null : searchQuery.Trim();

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
                if (query != null && !name.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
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
                if (query != null && !name.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;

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
        Func<string, string>? localize = null,
        string? startFolderPath = null,
        string? startFolderLabel = null)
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

        if (!string.IsNullOrWhiteSpace(startFolderPath))
        {
            string startLabel = !string.IsNullOrWhiteSpace(startFolderLabel)
                ? startFolderLabel
                : L("FileExplorer.StartFolder", "Стартова папка");
            AddIfExists(startLabel, startFolderPath, "Start");
        }

        AddIfExists(L("FilePicker.PlaceLauncher", ".ClMinecraft"), launcherDataPath, "Launcher");

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        AddIfExists(L("FilePicker.PlaceHome", "Домашня папка"), home, "Home");

        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        AddIfExists(L("FilePicker.PlaceDesktop", "Робочий стіл"), desktop, "Desktop");

        if (!string.IsNullOrWhiteSpace(home))
        {
            AddIfExists(L("FilePicker.PlaceDownloads", "Завантаження"), Path.Combine(home, "Downloads"), "Downloads");
        }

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

    public static bool ValidateEntryName(string? name, out string cleanName)
    {
        cleanName = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(cleanName) || cleanName == "." || cleanName == "..")
        {
            return false;
        }

        if (cleanName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return false;
        }

        if (cleanName.Contains('/') || cleanName.Contains('\\'))
        {
            return false;
        }

        return true;
    }

    public static FileOperationResult CreateDirectory(string parentDir, string folderName)
    {
        if (string.IsNullOrWhiteSpace(parentDir) || !Directory.Exists(parentDir))
        {
            return new FileOperationResult(false, ErrorMessage: "Parent directory does not exist.");
        }

        if (!ValidateEntryName(folderName, out string cleanName))
        {
            return new FileOperationResult(false, ErrorMessage: "Invalid folder name.");
        }

        try
        {
            string targetPath = Path.Combine(parentDir, cleanName);
            if (Directory.Exists(targetPath) || File.Exists(targetPath))
            {
                return new FileOperationResult(false, ErrorMessage: "Target already exists.");
            }

            Directory.CreateDirectory(targetPath);
            return new FileOperationResult(true, ResultPath: targetPath);
        }
        catch (Exception ex)
        {
            return new FileOperationResult(false, ErrorMessage: ex.Message);
        }
    }

    public static FileOperationResult RenameEntry(string sourcePath, string newName)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return new FileOperationResult(false, ErrorMessage: "Source path is empty.");
        }

        bool isDir = Directory.Exists(sourcePath);
        bool isFile = !isDir && File.Exists(sourcePath);
        if (!isDir && !isFile)
        {
            return new FileOperationResult(false, ErrorMessage: "Source entry does not exist.");
        }

        if (!ValidateEntryName(newName, out string cleanName))
        {
            return new FileOperationResult(false, ErrorMessage: "Invalid target name.");
        }

        string? parentDir = Path.GetDirectoryName(Path.GetFullPath(sourcePath));
        if (string.IsNullOrWhiteSpace(parentDir))
        {
            return new FileOperationResult(false, ErrorMessage: "Cannot rename a root directory.");
        }

        string targetPath = Path.Combine(parentDir, cleanName);
        StringComparison cmp = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(targetPath), StringComparison.Ordinal))
        {
            return new FileOperationResult(true, ResultPath: targetPath);
        }

        bool exactCaseRenameOnCaseInsensitiveFs = OperatingSystem.IsWindows() &&
            string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(targetPath), cmp);

        if (!exactCaseRenameOnCaseInsensitiveFs && (File.Exists(targetPath) || Directory.Exists(targetPath)))
        {
            return new FileOperationResult(false, ErrorMessage: "Target already exists.");
        }

        try
        {
            if (isDir)
            {
                Directory.Move(sourcePath, targetPath);
            }
            else
            {
                File.Move(sourcePath, targetPath);
            }
            return new FileOperationResult(true, ResultPath: targetPath);
        }
        catch (Exception ex)
        {
            return new FileOperationResult(false, ErrorMessage: ex.Message);
        }
    }

    public static FileOperationResult CopyEntry(string sourcePath, string destinationDir)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || string.IsNullOrWhiteSpace(destinationDir))
        {
            return new FileOperationResult(false, ErrorMessage: "Invalid source or destination path.");
        }

        if (!Directory.Exists(destinationDir))
        {
            return new FileOperationResult(false, ErrorMessage: "Destination directory does not exist.");
        }

        bool isDir = Directory.Exists(sourcePath);
        bool isFile = !isDir && File.Exists(sourcePath);
        if (!isDir && !isFile)
        {
            return new FileOperationResult(false, ErrorMessage: "Source entry does not exist.");
        }

        try
        {
            string fullSource = Path.GetFullPath(sourcePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string fullDestDir = Path.GetFullPath(destinationDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string entryName = Path.GetFileName(fullSource);
            if (string.IsNullOrEmpty(entryName))
            {
                return new FileOperationResult(false, ErrorMessage: "Cannot copy a root directory.");
            }

            string targetPath = Path.Combine(fullDestDir, entryName);
            if (File.Exists(targetPath) || Directory.Exists(targetPath))
            {
                return new FileOperationResult(false, ErrorMessage: "Target already exists.");
            }

            if (isFile)
            {
                File.Copy(fullSource, targetPath, overwrite: false);
                return new FileOperationResult(true, ResultPath: targetPath);
            }

            StringComparison cmp = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            string sourcePrefix = fullSource + Path.DirectorySeparatorChar;
            if (string.Equals(fullDestDir, fullSource, cmp) || fullDestDir.StartsWith(sourcePrefix, cmp))
            {
                return new FileOperationResult(false, ErrorMessage: "Cannot copy a directory into itself.");
            }

            CopyDirectoryRecursive(fullSource, targetPath);
            return new FileOperationResult(true, ResultPath: targetPath);
        }
        catch (Exception ex)
        {
            return new FileOperationResult(false, ErrorMessage: ex.Message);
        }
    }

    public static FileOperationResult DeleteEntry(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return new FileOperationResult(false, ErrorMessage: "Target path is empty.");
        }

        try
        {
            string fullPath = Path.GetFullPath(targetPath);
            if (GetParentDirectory(fullPath) == null)
            {
                return new FileOperationResult(false, ErrorMessage: "Cannot delete a root directory.");
            }

            if (Directory.Exists(fullPath))
            {
                Directory.Delete(fullPath, recursive: true);
                return new FileOperationResult(true, ResultPath: fullPath);
            }

            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
                return new FileOperationResult(true, ResultPath: fullPath);
            }

            return new FileOperationResult(false, ErrorMessage: "Target entry does not exist.");
        }
        catch (Exception ex)
        {
            return new FileOperationResult(false, ErrorMessage: ex.Message);
        }
    }

    public static bool IsPreviewableTextFile(string? filePath, long maxBytes = DefaultMaxPreviewBytes)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        string ext = Path.GetExtension(filePath);
        if (string.IsNullOrEmpty(ext) || !PreviewableExtensions.Contains(ext))
        {
            return false;
        }

        try
        {
            return new FileInfo(filePath).Length <= maxBytes;
        }
        catch
        {
            return false;
        }
    }

    public static string? ReadTextPreview(string filePath, long maxBytes = DefaultMaxPreviewBytes)
    {
        if (!IsPreviewableTextFile(filePath, maxBytes))
        {
            return null;
        }

        try
        {
            return File.ReadAllText(filePath, Encoding.UTF8);
        }
        catch
        {
            return null;
        }
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);

        foreach (string file in Directory.EnumerateFiles(sourceDir))
        {
            string targetFile = Path.Combine(destinationDir, Path.GetFileName(file));
            File.Copy(file, targetFile, overwrite: false);
        }

        foreach (string subDir in Directory.EnumerateDirectories(sourceDir))
        {
            string targetSubDir = Path.Combine(destinationDir, Path.GetFileName(subDir));
            CopyDirectoryRecursive(subDir, targetSubDir);
        }
    }
}
