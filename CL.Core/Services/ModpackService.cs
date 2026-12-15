using CL.Core.Helpers;
using CL.Core.Models;

using CmlLib.Core;
using CmlLib.Core.Installers;
using CmlLib.Core.ProcessBuilder;
using CurseForge.APIClient;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CL.Core.Platform;
using CL.Core.Interfaces;

using Path = System.IO.Path;

namespace CL.Core.Services
{
    public class InstalledModpack
    {
        public string Name { get; set; } = string.Empty;
        public string TypeSite { get; set; } = string.Empty;
        public string MinecraftVersion { get; set; } = string.Empty;
        public string LoaderVersion { get; set; } = string.Empty;
        public string LoaderType { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty;
        public string PathJson { get; set; } = string.Empty;
        public string UrlImage { get; set; } = string.Empty;
        public bool IsConsoleLogOpened { get; set; } = false;
        public int OPack { get; set; } = 4096;
        public int Wdith { get; set; } = 800;
        public int Height { get; set; } = 600;
        public bool EnterInServer { get; set; } = false;
        public string ServerIP { get; set; } = "IP Сервера";
        public string JavaPath { get; set; } = string.Empty;
        public string? AccentColor { get; set; }
        public string? BadgeText { get; set; }
        public string? BannerPath { get; set; }
        public string? Description { get; set; }
    }

    public static class ModpackPaths
    {
        internal static string? CustomInstalledModpacksJsonPath { get; set; }
        public static string DataDirectory => PlatformPaths.DataFolder();
        public static string InstalledModpacksJson => CustomInstalledModpacksJsonPath ?? Path.Combine(DataDirectory, "installed_modpacks.json");
    }
    public class ModpackService
    {

        private readonly GameSessionManager _gameSessionManager;
        private readonly GameLaunchService _gameLaunchService;
        private readonly ModDownloadService _modDownloadService;

        private readonly SemaphoreSlim _downloadSemaphore = new SemaphoreSlim(20);
        private readonly SemaphoreSlim _manualPromptLock = new SemaphoreSlim(1, 1);
        private static readonly SemaphoreSlim _modpacksJsonSemaphore = new SemaphoreSlim(1, 1);

        public ModpackService(GameSessionManager gameSessionManager, GameLaunchService gameLaunchService, ModDownloadService modDownloadService)
        {

            _gameSessionManager = gameSessionManager;
            _gameLaunchService = gameLaunchService;
            _modDownloadService = modDownloadService;
        }
        private async Task<ApiClient?> GetCfClientAsync() => await CurseForgeClientProvider.GetClientAsync();
        public List<InstalledModpack> LoadInstalledModpacks()
        {
            _modpacksJsonSemaphore.Wait();
            try
            {
                string jsonPath = ModpackPaths.InstalledModpacksJson;
                List<InstalledModpack> packs = ReadModpacksFromJsonUnsafe(jsonPath, out _);
                MergeOrphanedDiskModpacks(packs);
                return NormalizeAndDeduplicateModpacks(packs);
            }
            finally
            {
                _modpacksJsonSemaphore.Release();
            }
        }

        public void DeleteModpack(string modpackName)
        {
            if (string.IsNullOrWhiteSpace(modpackName)) return;

            _modpacksJsonSemaphore.Wait();
            try
            {
                string pathToJson = ModpackPaths.InstalledModpacksJson;
                if (!File.Exists(pathToJson)) return;

                List<InstalledModpack> modpacks = ReadModpacksFromJsonUnsafe(pathToJson, out bool wasCorrupt);
                if (wasCorrupt && modpacks.Count == 0) return;

                int removed = modpacks.RemoveAll(mp => string.Equals(mp.Name, modpackName, StringComparison.OrdinalIgnoreCase));
                if (removed > 0)
                {
                    WriteModpacksJsonAtomicUnsafe(pathToJson, modpacks);
                }
            }
            finally
            {
                _modpacksJsonSemaphore.Release();
            }
        }

        public static void UpsertModpack(InstalledModpack modpack, bool replaceExisting = true)
        {
            if (modpack == null || string.IsNullOrWhiteSpace(modpack.Name)) return;

            _modpacksJsonSemaphore.Wait();
            try
            {
                string jsonPath = ModpackPaths.InstalledModpacksJson;
                string? dir = Path.GetDirectoryName(jsonPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                List<InstalledModpack> modpacks = ReadModpacksFromJsonUnsafe(jsonPath, out bool wasCorrupt);
                if (wasCorrupt && File.Exists(jsonPath))
                {
                    TryBackupCorruptModpacksJson(jsonPath);
                    MergeOrphanedDiskModpacks(modpacks);
                }

                NormalizeSingleModpack(modpack, GetEffectiveLauncherPath());

                int existingIndex = modpacks.FindIndex(m => string.Equals(m.Name, modpack.Name, StringComparison.OrdinalIgnoreCase));
                if (existingIndex >= 0)
                {
                    if (!replaceExisting) return;
                    modpacks[existingIndex] = modpack;
                }
                else
                {
                    modpacks.Add(modpack);
                }

                WriteModpacksJsonAtomicUnsafe(jsonPath, modpacks);
            }
            finally
            {
                _modpacksJsonSemaphore.Release();
            }
        }

        public void SaveModpack(InstalledModpack modpack)
        {
            UpsertModpack(modpack, replaceExisting: true);
        }

        public static string ResolveLoaderVersionSelection(
            string? loaderType,
            IReadOnlyList<string>? availableVersions,
            string? preferredVersion,
            bool preservePreferredIfMissing)
        {
            if (string.IsNullOrWhiteSpace(loaderType) ||
                string.Equals(loaderType, "Vanilla", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(loaderType, "Vanila", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            if (availableVersions is { Count: > 0 })
            {
                if (!string.IsNullOrWhiteSpace(preferredVersion) &&
                    availableVersions.Contains(preferredVersion, StringComparer.OrdinalIgnoreCase))
                {
                    return availableVersions.First(v => string.Equals(v, preferredVersion, StringComparison.OrdinalIgnoreCase));
                }

                return availableVersions[0];
            }

            return preservePreferredIfMissing && !string.IsNullOrWhiteSpace(preferredVersion)
                ? preferredVersion
                : string.Empty;
        }

        public static bool UpdateModpackLoader(
            string modpackName,
            string loaderType,
            string loaderVersion,
            InstalledModpack? fallbackModpack = null)
        {
            if (string.IsNullOrWhiteSpace(modpackName) || string.IsNullOrWhiteSpace(loaderType)) return false;

            _modpacksJsonSemaphore.Wait();
            try
            {
                string jsonPath = ResolveExistingModpacksJsonPath();
                if (string.IsNullOrWhiteSpace(jsonPath)) return false;

                string? dir = Path.GetDirectoryName(jsonPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                List<InstalledModpack> modpacks = ReadModpacksFromJsonUnsafe(jsonPath, out bool wasCorrupt);
                if (wasCorrupt && File.Exists(jsonPath))
                {
                    TryBackupCorruptModpacksJson(jsonPath);
                    MergeOrphanedDiskModpacks(modpacks);
                }

                InstalledModpack? target = modpacks.FirstOrDefault(p => string.Equals(p.Name, modpackName, StringComparison.OrdinalIgnoreCase));
                if (target == null)
                {
                    MergeOrphanedDiskModpacks(modpacks);
                    target = modpacks.FirstOrDefault(p => string.Equals(p.Name, modpackName, StringComparison.OrdinalIgnoreCase));
                }

                if (target == null && fallbackModpack != null)
                {
                    NormalizeSingleModpack(fallbackModpack, GetEffectiveLauncherPath());
                    modpacks.Add(fallbackModpack);
                    target = fallbackModpack;
                }

                if (target == null) return false;

                bool isVanilla = string.Equals(loaderType, "Vanilla", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(loaderType, "Vanila", StringComparison.OrdinalIgnoreCase);
                target.LoaderType = loaderType.Trim();
                target.LoaderVersion = isVanilla ? string.Empty : (loaderVersion ?? string.Empty);

                WriteModpacksJsonAtomicUnsafe(jsonPath, modpacks);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CL Launcher] Failed to update modpack loader: {ex.Message}");
                return false;
            }
            finally
            {
                _modpacksJsonSemaphore.Release();
            }
        }

        public static bool UpdateModpackProperty(
            string modpackName,
            string propertyName,
            object? value,
            InstalledModpack? fallbackModpack = null)
        {
            if (string.IsNullOrWhiteSpace(modpackName) || string.IsNullOrWhiteSpace(propertyName)) return false;

            _modpacksJsonSemaphore.Wait();
            try
            {
                string jsonPath = ResolveExistingModpacksJsonPath();
                if (string.IsNullOrWhiteSpace(jsonPath)) return false;

                string? dir = Path.GetDirectoryName(jsonPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                List<InstalledModpack> modpacks = ReadModpacksFromJsonUnsafe(jsonPath, out bool wasCorrupt);
                if (wasCorrupt && File.Exists(jsonPath))
                {
                    TryBackupCorruptModpacksJson(jsonPath);
                    MergeOrphanedDiskModpacks(modpacks);
                }

                InstalledModpack? target = modpacks.FirstOrDefault(p => string.Equals(p.Name, modpackName, StringComparison.OrdinalIgnoreCase));
                if (target == null)
                {
                    MergeOrphanedDiskModpacks(modpacks);
                    target = modpacks.FirstOrDefault(p => string.Equals(p.Name, modpackName, StringComparison.OrdinalIgnoreCase));
                }

                if (target == null && fallbackModpack != null)
                {
                    NormalizeSingleModpack(fallbackModpack, GetEffectiveLauncherPath());
                    modpacks.Add(fallbackModpack);
                    target = fallbackModpack;
                }

                if (target == null) return false;

                var property = typeof(InstalledModpack).GetProperty(propertyName);
                if (property == null || !property.CanWrite) return false;

                object? converted = value == null ? null : Convert.ChangeType(value, property.PropertyType);
                property.SetValue(target, converted);

                WriteModpacksJsonAtomicUnsafe(jsonPath, modpacks);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CL Launcher] Failed to update modpack property '{propertyName}': {ex.Message}");
                return false;
            }
            finally
            {
                _modpacksJsonSemaphore.Release();
            }
        }

        public static void RemapModpackPaths(string oldBasePath, string newBasePath)
        {
            if (string.IsNullOrWhiteSpace(oldBasePath) || string.IsNullOrWhiteSpace(newBasePath)) return;

            _modpacksJsonSemaphore.Wait();
            try
            {
                string jsonPath = ResolveExistingModpacksJsonPath();
                if (string.IsNullOrWhiteSpace(jsonPath) || !File.Exists(jsonPath)) return;

                List<InstalledModpack> modpacks = ReadModpacksFromJsonUnsafe(jsonPath, out bool wasCorrupt);
                if (wasCorrupt && modpacks.Count == 0) return;

                string normalizedOld = NormalizePathForPrefixMatch(oldBasePath);
                string normalizedNew = NormalizePathForPrefixMatch(newBasePath);
                bool hasChanges = false;

                foreach (var pack in modpacks)
                {
                    if (TryReplacePathPrefix(pack.Path, normalizedOld, normalizedNew, out string updatedPath))
                    {
                        pack.Path = updatedPath;
                        hasChanges = true;
                    }
                    if (TryReplacePathPrefix(pack.PathJson, normalizedOld, normalizedNew, out string updatedPathJson))
                    {
                        pack.PathJson = updatedPathJson;
                        hasChanges = true;
                    }
                    if (!string.IsNullOrEmpty(pack.UrlImage) &&
                        !pack.UrlImage.StartsWith("http", StringComparison.OrdinalIgnoreCase) &&
                        TryReplacePathPrefix(pack.UrlImage, normalizedOld, normalizedNew, out string updatedUrlImage))
                    {
                        pack.UrlImage = updatedUrlImage;
                        hasChanges = true;
                    }
                    if (!string.IsNullOrEmpty(pack.BannerPath) &&
                        !pack.BannerPath.StartsWith("http", StringComparison.OrdinalIgnoreCase) &&
                        TryReplacePathPrefix(pack.BannerPath, normalizedOld, normalizedNew, out string updatedBannerPath))
                    {
                        pack.BannerPath = updatedBannerPath;
                        hasChanges = true;
                    }
                }

                if (hasChanges)
                {
                    WriteModpacksJsonAtomicUnsafe(jsonPath, modpacks);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CL Launcher] Failed to remap modpack paths: {ex.Message}");
            }
            finally
            {
                _modpacksJsonSemaphore.Release();
            }
        }

        private static string NormalizePathForPrefixMatch(string path)
        {
            return path
                .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar)
                .TrimEnd(Path.DirectorySeparatorChar);
        }

        private static bool TryReplacePathPrefix(string? originalPath, string normalizedOld, string normalizedNew, out string updatedPath)
        {
            updatedPath = originalPath ?? string.Empty;
            if (string.IsNullOrEmpty(originalPath)) return false;

            string normalized = originalPath.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
            if (!normalized.StartsWith(normalizedOld, StringComparison.OrdinalIgnoreCase)) return false;

            if (normalized.Length > normalizedOld.Length && normalized[normalizedOld.Length] != Path.DirectorySeparatorChar)
            {
                return false;
            }

            updatedPath = normalizedNew + normalized.Substring(normalizedOld.Length);
            return !string.Equals(updatedPath, originalPath, StringComparison.Ordinal);
        }

        private static string ResolveExistingModpacksJsonPath()
        {
            string jsonPath = ModpackPaths.InstalledModpacksJson;
            if (File.Exists(jsonPath)) return jsonPath;

            string legacyPath = Path.Combine(AppContext.BaseDirectory, "Data", "installed_modpacks.json");
            return File.Exists(legacyPath) ? legacyPath : jsonPath;
        }

        private static string? GetEffectiveLauncherPath()
        {
            string? path = SettingsManager.Default?.PathLacunher;
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }

        private static void WriteModpacksJsonAtomicUnsafe(string jsonPath, List<InstalledModpack> modpacks)
        {
            string newJson = JsonConvert.SerializeObject(modpacks, Formatting.Indented);
            AtomicFileWriter.WriteAllTextAtomic(jsonPath, newJson);
        }

        private static void TryBackupCorruptModpacksJson(string jsonPath)
        {
            try
            {
                string backupPath = jsonPath + ".corrupt.bak";
                File.Copy(jsonPath, backupPath, overwrite: true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CL Launcher] Failed to backup corrupt modpacks config: {ex.Message}");
            }
        }

        private static List<InstalledModpack> ReadModpacksFromJsonUnsafe(string jsonPath, out bool wasCorrupt)
        {
            wasCorrupt = false;
            var result = new List<InstalledModpack>();
            if (!File.Exists(jsonPath)) return result;

            string json;
            try
            {
                json = File.ReadAllText(jsonPath, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                wasCorrupt = true;
                Debug.WriteLine($"[CL Launcher] Failed to read installed_modpacks.json: {ex.Message}");
                return result;
            }

            if (string.IsNullOrWhiteSpace(json)) return result;

            JToken root;
            try
            {
                root = JToken.Parse(json);
            }
            catch (Exception ex)
            {
                wasCorrupt = true;
                Debug.WriteLine($"[CL Launcher] Corrupt installed_modpacks.json: {ex.Message}");
                return result;
            }

            if (root is not JArray array)
            {
                wasCorrupt = true;
                Debug.WriteLine("[CL Launcher] installed_modpacks.json root is not a JSON array.");
                return result;
            }

            string? launcherRoot = GetEffectiveLauncherPath();
            for (int i = 0; i < array.Count; i++)
            {
                try
                {
                    if (array[i] is not JObject obj)
                    {
                        Debug.WriteLine($"[CL Launcher] Skipping non-object modpack entry at index {i}.");
                        continue;
                    }

                    InstalledModpack? pack = ParseModpackObject(obj, launcherRoot);
                    if (pack != null)
                    {
                        result.Add(pack);
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[CL Launcher] Skipping malformed modpack entry at index {i}: {ex.Message}");
                }
            }

            return result;
        }

        private static InstalledModpack? ParseModpackObject(JObject obj, string? launcherRoot)
        {
            string name = ReadString(obj, "Name", string.Empty).Trim();
            string path = ReadString(obj, "Path", string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(path))
            {
                name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                Debug.WriteLine("[CL Launcher] Skipping modpack entry with empty Name and Path.");
                return null;
            }

            var pack = new InstalledModpack
            {
                Name = name,
                TypeSite = ReadString(obj, "TypeSite", "Custom"),
                MinecraftVersion = ReadString(obj, "MinecraftVersion", string.Empty),
                LoaderVersion = ReadString(obj, "LoaderVersion", string.Empty),
                LoaderType = ReadString(obj, "LoaderType", "Vanilla"),
                Path = path,
                PathJson = ReadString(obj, "PathJson", string.Empty),
                UrlImage = ReadString(obj, "UrlImage", string.Empty),
                IsConsoleLogOpened = ReadBool(obj, "IsConsoleLogOpened", false),
                OPack = ReadInt(obj, "OPack", 4096, minValue: 512),
                Wdith = ReadInt(obj, "Wdith", 800, minValue: 320),
                Height = ReadInt(obj, "Height", 600, minValue: 240),
                EnterInServer = ReadBool(obj, "EnterInServer", false),
                ServerIP = ReadString(obj, "ServerIP", "IP Сервера"),
                JavaPath = ReadString(obj, "JavaPath", string.Empty),
                AccentColor = ReadNullableString(obj, "AccentColor"),
                BadgeText = ReadNullableString(obj, "BadgeText"),
                BannerPath = ReadNullableString(obj, "BannerPath"),
                Description = ReadNullableString(obj, "Description")
            };

            NormalizeSingleModpack(pack, launcherRoot);
            return pack;
        }

        private static string? ReadNullableString(JObject obj, string propertyName)
        {
            JToken? token = obj.GetValue(propertyName, StringComparison.OrdinalIgnoreCase);
            if (token == null || token.Type == JTokenType.Null) return null;

            string? value = token.Type == JTokenType.String ? token.Value<string>() : token.ToString();
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private static string ReadString(JObject obj, string propertyName, string defaultValue)
        {
            JToken? token = obj.GetValue(propertyName, StringComparison.OrdinalIgnoreCase);
            if (token == null || token.Type == JTokenType.Null) return defaultValue;

            return token.Type == JTokenType.String ? (token.Value<string>() ?? defaultValue) : token.ToString();
        }

        private static bool ReadBool(JObject obj, string propertyName, bool defaultValue)
        {
            JToken? token = obj.GetValue(propertyName, StringComparison.OrdinalIgnoreCase);
            if (token == null || token.Type == JTokenType.Null) return defaultValue;

            if (token.Type == JTokenType.Boolean) return token.Value<bool>();
            return bool.TryParse(token.ToString(), out bool parsed) ? parsed : defaultValue;
        }

        private static int ReadInt(JObject obj, string propertyName, int defaultValue, int minValue)
        {
            JToken? token = obj.GetValue(propertyName, StringComparison.OrdinalIgnoreCase);
            if (token == null || token.Type == JTokenType.Null) return defaultValue;

            if (token.Type == JTokenType.Integer)
            {
                int v = token.Value<int>();
                return v >= minValue ? v : defaultValue;
            }

            if (int.TryParse(token.ToString(), out int parsed) && parsed >= minValue)
            {
                return parsed;
            }

            return defaultValue;
        }

        private static void NormalizeSingleModpack(InstalledModpack pack, string? launcherRoot)
        {
            pack.Name = (pack.Name ?? string.Empty).Trim();
            pack.TypeSite = string.IsNullOrWhiteSpace(pack.TypeSite) ? "Custom" : pack.TypeSite.Trim();
            pack.MinecraftVersion ??= string.Empty;
            pack.LoaderVersion ??= string.Empty;
            pack.LoaderType = string.IsNullOrWhiteSpace(pack.LoaderType) ? "Vanilla" : pack.LoaderType.Trim();
            bool isProviderArchive = pack.TypeSite is "Modrinth" or "CurseForge";
            if (BabricService.IsLoader(pack.LoaderType) ||
                (isProviderArchive && BabricService.SupportsMinecraft(pack.MinecraftVersion) &&
                 (string.Equals(pack.LoaderType, "Fabric", StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(pack.LoaderType, "fabric-loader", StringComparison.OrdinalIgnoreCase))))
            {
                pack.LoaderType = BabricService.Name;
            }
            pack.Path ??= string.Empty;
            pack.PathJson ??= string.Empty;
            pack.UrlImage ??= string.Empty;
            pack.ServerIP ??= "IP Сервера";
            pack.JavaPath ??= string.Empty;
            pack.AccentColor = string.IsNullOrWhiteSpace(pack.AccentColor) ? null : pack.AccentColor.Trim();
            pack.BadgeText = string.IsNullOrWhiteSpace(pack.BadgeText) ? null : pack.BadgeText.Trim();
            pack.BannerPath = string.IsNullOrWhiteSpace(pack.BannerPath) ? null : pack.BannerPath.Trim();
            pack.Description = string.IsNullOrWhiteSpace(pack.Description) ? null : pack.Description.Trim();

            if (!string.IsNullOrWhiteSpace(launcherRoot))
            {
                if (!string.IsNullOrWhiteSpace(pack.Path) && !Path.IsPathRooted(pack.Path))
                {
                    pack.Path = Path.GetFullPath(Path.Combine(launcherRoot, pack.Path));
                }

                if ((string.IsNullOrWhiteSpace(pack.Path) || !Directory.Exists(pack.Path)) && !string.IsNullOrWhiteSpace(pack.Name))
                {
                    string defaultDir = Path.Combine(launcherRoot, "CLModpack", pack.Name);
                    if (Directory.Exists(defaultDir))
                    {
                        pack.Path = defaultDir;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(pack.BannerPath) &&
                !pack.BannerPath.StartsWith("http", StringComparison.OrdinalIgnoreCase) &&
                !Path.IsPathRooted(pack.BannerPath))
            {
                string? baseDir = !string.IsNullOrWhiteSpace(pack.Path)
                    ? pack.Path
                    : (!string.IsNullOrWhiteSpace(launcherRoot) ? launcherRoot : null);
                if (!string.IsNullOrWhiteSpace(baseDir))
                {
                    pack.BannerPath = Path.GetFullPath(Path.Combine(baseDir, pack.BannerPath));
                }
            }

            if (!string.IsNullOrWhiteSpace(pack.Path) && Directory.Exists(pack.Path))
            {
                if (!string.IsNullOrWhiteSpace(pack.PathJson) && !Path.IsPathRooted(pack.PathJson))
                {
                    pack.PathJson = Path.GetFullPath(Path.Combine(pack.Path, pack.PathJson));
                }

                if (string.IsNullOrWhiteSpace(pack.PathJson) || !File.Exists(pack.PathJson))
                {
                    string? discoveredManifest = FindManifestInModpackFolder(pack.Path);
                    if (!string.IsNullOrEmpty(discoveredManifest))
                    {
                        pack.PathJson = discoveredManifest;
                    }
                }
            }
        }

        private static string? FindManifestInModpackFolder(string folderPath)
        {
            string[] candidates =
            {
                Path.Combine(folderPath, "modpack.json"),
                Path.Combine(folderPath, "modrinth.index.json"),
                Path.Combine(folderPath, "manifest.json")
            };

            foreach (string candidate in candidates)
            {
                if (File.Exists(candidate)) return candidate;
            }

            return null;
        }

        private static void MergeOrphanedDiskModpacks(List<InstalledModpack> packs)
        {
            string? launcherRoot = GetEffectiveLauncherPath();
            if (string.IsNullOrWhiteSpace(launcherRoot)) return;

            string modpacksRoot = Path.Combine(launcherRoot, "CLModpack");
            if (!Directory.Exists(modpacksRoot)) return;

            var existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var existingPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in packs)
            {
                if (!string.IsNullOrWhiteSpace(p.Name)) existingNames.Add(p.Name);
                string? normalizedPath = TryNormalizeDirectoryPath(p.Path);
                if (!string.IsNullOrWhiteSpace(normalizedPath)) existingPaths.Add(normalizedPath);
            }

            IEnumerable<string> directories;
            try
            {
                directories = Directory.EnumerateDirectories(modpacksRoot);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CL Launcher] Failed to enumerate CLModpack folder: {ex.Message}");
                return;
            }

            foreach (string dir in directories)
            {
                try
                {
                    string folderName = Path.GetFileName(dir);
                    if (string.IsNullOrWhiteSpace(folderName) ||
                        folderName.StartsWith(".", StringComparison.Ordinal) ||
                        folderName.EndsWith("_temp", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string? normalizedDir = TryNormalizeDirectoryPath(dir);
                    if (existingNames.Contains(folderName) ||
                        (!string.IsNullOrWhiteSpace(normalizedDir) && existingPaths.Contains(normalizedDir)))
                    {
                        continue;
                    }

                    InstalledModpack? recovered = TryBuildModpackFromDiskFolder(dir, folderName);
                    if (recovered != null)
                    {
                        NormalizeSingleModpack(recovered, launcherRoot);
                        packs.Add(recovered);
                        existingNames.Add(recovered.Name);
                        if (!string.IsNullOrWhiteSpace(normalizedDir)) existingPaths.Add(normalizedDir);
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[CL Launcher] Skipping orphaned modpack folder '{dir}': {ex.Message}");
                }
            }
        }

        private static InstalledModpack? TryBuildModpackFromDiskFolder(string folderPath, string folderName)
        {
            string customJson = Path.Combine(folderPath, "modpack.json");
            if (File.Exists(customJson))
            {
                try
                {
                    var obj = JObject.Parse(File.ReadAllText(customJson, Encoding.UTF8));
                    string name = ReadString(obj, "Name", folderName).Trim();
                    string? manifestBanner = ReadNullableString(obj, "BannerPath");
                    return new InstalledModpack
                    {
                        Name = string.IsNullOrWhiteSpace(name) ? folderName : name,
                        TypeSite = "Custom",
                        MinecraftVersion = ReadString(obj, "Minecraft", string.Empty),
                        LoaderType = ReadString(obj, "Loader", "Vanilla"),
                        LoaderVersion = ReadString(obj, "LoaderVersion", string.Empty),
                        Path = folderPath,
                        PathJson = customJson,
                        UrlImage = FindIconInFolderStatic(folderPath),
                        AccentColor = ReadNullableString(obj, "AccentColor"),
                        BadgeText = ReadNullableString(obj, "BadgeText"),
                        BannerPath = ResolveLocalBannerPath(folderPath, manifestBanner),
                        Description = ReadNullableString(obj, "Description")
                    };
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[CL Launcher] Corrupt modpack.json in '{folderPath}', using defaults: {ex.Message}");
                    return new InstalledModpack
                    {
                        Name = folderName,
                        TypeSite = "Custom",
                        MinecraftVersion = string.Empty,
                        LoaderType = "Vanilla",
                        LoaderVersion = string.Empty,
                        Path = folderPath,
                        PathJson = customJson,
                        UrlImage = FindIconInFolderStatic(folderPath),
                        BannerPath = ResolveLocalBannerPath(folderPath, null)
                    };
                }
            }

            string modrinthJson = Path.Combine(folderPath, "modrinth.index.json");
            if (File.Exists(modrinthJson))
            {
                try
                {
                    var obj = JObject.Parse(File.ReadAllText(modrinthJson, Encoding.UTF8));
                    string name = ReadString(obj, "name", folderName).Trim();
                    var deps = obj["dependencies"] as JObject;
                    string mcVersion = deps?["minecraft"]?.ToString() ?? string.Empty;
                    var (loader, loaderVersion) = ReadModrinthLoader(deps, mcVersion);
                    return new InstalledModpack
                    {
                        Name = string.IsNullOrWhiteSpace(name) ? folderName : name,
                        TypeSite = "Modrinth",
                        MinecraftVersion = mcVersion,
                        LoaderType = string.IsNullOrWhiteSpace(loader) ? "Vanilla" : loader,
                        LoaderVersion = loaderVersion ?? string.Empty,
                        Path = folderPath,
                        PathJson = modrinthJson,
                        UrlImage = FindIconInFolderStatic(folderPath),
                        BannerPath = ResolveLocalBannerPath(folderPath, null)
                    };
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[CL Launcher] Corrupt modrinth.index.json in '{folderPath}': {ex.Message}");
                }
            }

            string cfJson = Path.Combine(folderPath, "manifest.json");
            if (File.Exists(cfJson))
            {
                try
                {
                    var obj = JObject.Parse(File.ReadAllText(cfJson, Encoding.UTF8));
                    string name = ReadString(obj, "name", folderName).Trim();
                    var mcObj = obj["minecraft"] as JObject;
                    string mcVersion = mcObj?["version"]?.ToString() ?? string.Empty;
                    var (loader, loaderVersion) = ReadCurseForgeLoader(mcObj?["modLoaders"] as JArray, mcVersion);
                    return new InstalledModpack
                    {
                        Name = string.IsNullOrWhiteSpace(name) ? folderName : name,
                        TypeSite = "CurseForge",
                        MinecraftVersion = mcVersion,
                        LoaderType = string.IsNullOrWhiteSpace(loader) ? "Vanilla" : loader,
                        LoaderVersion = loaderVersion ?? string.Empty,
                        Path = folderPath,
                        PathJson = cfJson,
                        UrlImage = FindIconInFolderStatic(folderPath),
                        BannerPath = ResolveLocalBannerPath(folderPath, null)
                    };
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[CL Launcher] Corrupt manifest.json in '{folderPath}': {ex.Message}");
                }
            }

            bool hasGameSubfolder = OrphanGameSubfolders.Any(sub => Directory.Exists(Path.Combine(folderPath, sub)));
            if (!hasGameSubfolder) return null;

            return new InstalledModpack
            {
                Name = folderName,
                TypeSite = "Custom",
                MinecraftVersion = string.Empty,
                LoaderType = "Vanilla",
                LoaderVersion = string.Empty,
                Path = folderPath,
                PathJson = string.Empty,
                UrlImage = FindIconInFolderStatic(folderPath),
                BannerPath = ResolveLocalBannerPath(folderPath, null)
            };
        }

        private static readonly string[] BannerFileNames =
        {
            "banner.png", "banner.jpg", "banner.jpeg", "banner.webp"
        };

        public static string? ResolveLocalBannerPath(string? folderPath, string? manifestBannerPath)
        {
            if (!string.IsNullOrWhiteSpace(manifestBannerPath))
            {
                string trimmed = manifestBannerPath.Trim();
                if (trimmed.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    return trimmed;
                }

                if (Path.IsPathRooted(trimmed) && File.Exists(trimmed))
                {
                    return trimmed;
                }

                if (!string.IsNullOrWhiteSpace(folderPath))
                {
                    string candidate = Path.Combine(folderPath, trimmed);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }

                    string fileOnly = Path.Combine(folderPath, Path.GetFileName(trimmed));
                    if (File.Exists(fileOnly))
                    {
                        return fileOnly;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            {
                return null;
            }

            foreach (string bannerFileName in BannerFileNames)
            {
                string candidate = Path.Combine(folderPath, bannerFileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static readonly string[] OrphanGameSubfolders =
        {
            "mods", "overrides", "saves", "resourcepacks", "shaderpacks", "config"
        };

        private static string FindIconInFolderStatic(string rootFolder)
        {
            string[] commonNames = { "icon.png", "icon.jpg", "icon.jpeg", "icon.webp", "logo.png", "pack.png" };
            foreach (string name in commonNames)
            {
                string fullPath = Path.Combine(rootFolder, name);
                if (File.Exists(fullPath)) return fullPath;
            }
            return string.Empty;
        }

        private static List<InstalledModpack> NormalizeAndDeduplicateModpacks(List<InstalledModpack> packs)
        {
            var result = new List<InstalledModpack>(packs.Count);
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string? launcherRoot = GetEffectiveLauncherPath();

            foreach (var pack in packs)
            {
                if (pack == null) continue;
                NormalizeSingleModpack(pack, launcherRoot);
                if (string.IsNullOrWhiteSpace(pack.Name)) continue;

                string? normalizedPath = TryNormalizeDirectoryPath(pack.Path);
                if (!seenNames.Add(pack.Name)) continue;
                if (!string.IsNullOrWhiteSpace(normalizedPath) && !seenPaths.Add(normalizedPath)) continue;

                result.Add(pack);
            }

            return result;
        }

        private static string? TryNormalizeDirectoryPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
        }
        public void DeleteModpackFolder(InstalledModpack value)
        {
            try
            {
                string modpackFolder = Path.Combine(SettingsManager.Default.PathLacunher, "CLModpack", value.Name);

                if (Directory.Exists(modpackFolder))
                {
                    Directory.Delete(modpackFolder, true);
                }

                if (!string.IsNullOrEmpty(value.Path) && Directory.Exists(value.Path))
                {
                    Directory.Delete(value.Path, true);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[CL Launcher] Помилка видалення папки збірки: {ex.Message}");

                ServiceLocator.Current.GetService<IDispatcherService>().Invoke(() =>
                {
                    ServiceLocator.Current.GetService<IDialogService>().ShowMessage(
                        LocalizationManager.GetString("Modpacks.DeleteFolderError", "Не вдалося повністю видалити файли збірки. Можливо, якась програма (або сама гра) досі використовує ці файли.\nСпробуйте пізніше або видаліть папку вручну."),
                        LocalizationManager.GetString("Dialogs.Error", "Помилка доступу"),
                        MascotEmotion.Alert);
                });
            }
        }
        public async void PlayModPack(string version, string versionMod, string loader, string nameModPack, string pathModPack, string pathJson, string typeSite, string javaPath, LaunchConfiguration config)
        {

            var cts = new CancellationTokenSource();
            var token = cts.Token;
            Process? launchedProcess = null;

            bool isOffline = config.IsOffline ||
                             SettingsManager.Default.OfflineModLauncher ||
                             !System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable();

            var versionDownloadWindow = ServiceLocator.Current.GetService<ITaskProgressService>();
            versionDownloadWindow.CTS = cts;
            versionDownloadWindow.Title = isOffline
                ? LocalizationManager.GetString("Modpacks.OfflineLaunch", "ОФЛАЙН ЗАПУСК ЗБІРКИ...")
                : LocalizationManager.GetString("Modpacks.DownloadTitle", "DownloadProgress - Завантаження версії та модів");

            if (!isOffline) versionDownloadWindow.ShowProgressWindow();

            ServiceLocator.Current.GetService<IMainWindowController>().SetInstallVersionOnPlay(true);

            try
            {
                string finalModPath = GetModpackGameDirectory(pathModPack);
                Directory.CreateDirectory(finalModPath);
                string savesPath = Path.Combine(finalModPath, "saves");
                System.Diagnostics.Debug.WriteLine($"[DEBUG] Шлях до сейвів: {savesPath}");

                if (SettingsManager.Default.EnableAutoBackup && SettingsManager.Default.EnableSubFiles_Backups)
                {
                    if (Directory.Exists(savesPath))
                    {
                        var worlds = Directory.GetDirectories(savesPath);

                        if (worlds.Length == 0)
                        {
                            System.Diagnostics.Debug.WriteLine("[DEBUG] Папка saves є, але вона пуста.");
                        }
                        else
                        {
                            await Task.Run(async () =>
                            {
                                foreach (var world in worlds)
                                {
                                    string worldName = new DirectoryInfo(world).Name;
                                    try
                                    {
                                        await WorldBackupService.AutoBackupWorldAsync(world).ConfigureAwait(false);
                                        System.Diagnostics.Debug.WriteLine($"[DEBUG] Бекап {worldName} готовий.");
                                    }
                                    catch (Exception ex)
                                    {
                                        ServiceLocator.Current.GetService<IDialogService>().ShowMessage($"Не змогла зберегти {worldName}.\n{ex.Message}", "Помилка", MascotEmotion.Sad);
                                    }
                                }
                            });
                        }
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine("[DEBUG] Папка 'saves' відсутня. Бекапити нічого.");
                    }
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine("[DEBUG] Авто-бекап вимкнено в налаштуваннях.");
                }

                bool downloadSuccess = true;
                string markerPath = Path.Combine(pathModPack, ".mods_installed");

                if (!isOffline && !File.Exists(markerPath))
                {
                    if (typeSite == "Modrinth")
                        downloadSuccess = await DownloadModsFromIndexJsonAsync(pathJson, finalModPath, versionDownloadWindow, token);
                    else if (typeSite == "CurseForge")
                    {
                        downloadSuccess = await DownloadModsFromManifestJsonAsync(pathJson, finalModPath, versionDownloadWindow, token);

                        string cfOverridesPath = Path.Combine(pathModPack, "overrides");
                        bool sameOverridesDir = string.Equals(
                            Path.GetFullPath(cfOverridesPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                            Path.GetFullPath(finalModPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
                        if (!sameOverridesDir && Directory.Exists(cfOverridesPath) && downloadSuccess)
                        {
                            try
                            {
                                foreach (var dirPath in Directory.GetDirectories(cfOverridesPath, "*", SearchOption.AllDirectories))
                                    Directory.CreateDirectory(dirPath.Replace(cfOverridesPath, finalModPath));

                                foreach (var filePath in Directory.GetFiles(cfOverridesPath, "*.*", SearchOption.AllDirectories))
                                    File.Copy(filePath, filePath.Replace(cfOverridesPath, finalModPath), overwrite: true);
                            }
                            catch (Exception ex)
                            {
                                System.Diagnostics.Debug.WriteLine($"[CL] Помилка копіювання overrides CurseForge: {ex.Message}");
                            }
                        }
                    }
                    else
                    {
                        string customJsonPath = Path.Combine(pathModPack, "modpack.json");
                        if (File.Exists(customJsonPath))
                        {
                            downloadSuccess = await DownloadModsFromCustomJsonAsync(customJsonPath, finalModPath, versionDownloadWindow, token);
                        }
                    }

                    if (downloadSuccess)
                    {
                        try { File.WriteAllText(markerPath, "Installed successfully"); } catch { }
                    }
                }

                token.ThrowIfCancellationRequested();

                var installedModpack = LoadInstalledModpacks().FirstOrDefault(m => m.Name.Equals(nameModPack, StringComparison.OrdinalIgnoreCase));
                if (installedModpack == null) throw new Exception(LocalizationManager.GetString("Modpacks.MissingSettings", "Не вдалося знайти збережені налаштування збірки."));

                var path = new MinecraftPath(finalModPath);

                int safeThreads = Math.Clamp(Environment.ProcessorCount * 2, 4, 16);

                var parallelInstaller = new ParallelGameInstaller(
                    maxChecker: 32,
                    maxDownloader: safeThreads,
                    boundedCapacity: 2048,
                    WebHelper.Client
                );

                var parameters = MinecraftLauncherParameters.CreateDefault(path);
                parameters.GameInstaller = parallelInstaller;

                if (isOffline)
                {
                    parameters.VersionLoader = new CmlLib.Core.VersionLoader.LocalJsonVersionLoader(path);
                }

                var launcher = new MinecraftLauncher(parameters);

                launcher.ByteProgressChanged += (sender, args) =>
                {
                    int byteProgress = args.TotalBytes > 0 ? (int)((double)args.ProgressedBytes / args.TotalBytes * 100) : 0;
                    if (!isOffline && versionDownloadWindow.IsLoaded) versionDownloadWindow.UpdateFileProgress(byteProgress);
                };
                launcher.FileProgressChanged += (sender, args) =>
                {
                    if (!isOffline && versionDownloadWindow.IsLoaded)
                    {
                        int fileProgress = args.TotalTasks > 0 ? (int)((double)args.ProgressedTasks / args.TotalTasks * 100) : 0;
                        versionDownloadWindow.UpdateFileTaskProgress(args.TotalTasks, args.ProgressedTasks, args.Name ?? string.Empty);
                        versionDownloadWindow.UpdateVersionProgress(fileProgress, version);
                    }
                };

                MLaunchOption mLaunch = new MLaunchOption
                {
                    MinimumRamMb = Math.Max(512, installedModpack.OPack / 4),
                    MaximumRamMb = installedModpack.OPack,
                    Session = config.Session,
                    ScreenWidth = installedModpack.Wdith,
                    ScreenHeight = installedModpack.Height,
                    ServerIp = !string.IsNullOrEmpty(config.ServerIp)
                        ? config.ServerIp
                        : ((installedModpack.EnterInServer && !string.IsNullOrWhiteSpace(installedModpack.ServerIP)) ? installedModpack.ServerIP.Split(':')[0] : null),
                    ServerPort = config.ServerPort > 0
                        ? config.ServerPort
                        : ((installedModpack.EnterInServer && !string.IsNullOrWhiteSpace(installedModpack.ServerIP) && installedModpack.ServerIP.Contains(':') && int.TryParse(installedModpack.ServerIP.Split(':')[1], out int port)) ? port : 0),

                    JavaPath = !string.IsNullOrWhiteSpace(javaPath)
                                ? javaPath
                                : (!string.IsNullOrWhiteSpace(installedModpack.JavaPath) ? installedModpack.JavaPath : null)
                };
                var activeJvmArgs = new List<string>();
                bool isBabricPack = BabricService.IsLoader(loader) || BabricService.IsLoader(installedModpack.LoaderType);

                if (!isBabricPack && config.AccountType != AccountType.LittleSkin && (config.AllowOfflineLan || config.JoinServer || config.AccountType == AccountType.Offline))
                {
                    try
                    {
                        AuthlibInjectorHelper.EnsureDownloaded();
                        string jarPath = AuthlibInjectorHelper.GetJarPath();
                        if (File.Exists(jarPath))
                        {
                            var mockServer = CL.Core.Services.P2P.P2PYggdrasilMockServer.Instance;
                            mockServer.Start();
                            if (mockServer.IsRunning && mockServer.Port > 0)
                            {
                                if (config.Session != null && !string.IsNullOrWhiteSpace(config.Session.Username))
                                {
                                    mockServer.RegisterProfile(config.Session.UUID, config.Session.Username);
                                }

                                activeJvmArgs.Add($@"-javaagent:{jarPath}=http://127.0.0.1:{mockServer.Port}/api/yggdrasil");
                            }
                        }
                    }
                    catch { }
                }

                if (config.AccountType == AccountType.LittleSkin)
                {
                    AuthlibInjectorHelper.EnsureDownloaded();
                    string jarPath = AuthlibInjectorHelper.GetJarPath();
                    activeJvmArgs.Add($@"-javaagent:{jarPath}=https://littleskin.cn/api/yggdrasil");
                }

                if (activeJvmArgs.Count > 0)
                {
                    mLaunch.ExtraJvmArguments = activeJvmArgs
                        .Select(arg => new MArgument { Values = new[] { arg } })
                        .ToArray();
                }

                LoaderType loaderType;
                string lowerLoader = loader.ToLower();

                string? versionModArg = versionMod;
                if (lowerLoader.Contains("vanilla") || lowerLoader.Contains("vanila"))
                {
                    loaderType = LoaderType.Vanilla;
                    versionModArg = null;
                }
                else if (isBabricPack) loaderType = LoaderType.Babric;
                else if (lowerLoader.Contains("quilt")) loaderType = LoaderType.Quilt;
                else if (lowerLoader.Contains("fabric")) loaderType = LoaderType.Fabric;
                else if (lowerLoader.Contains("neoforge")) loaderType = LoaderType.NeoForge;
                else if (lowerLoader.Contains("forge")) loaderType = LoaderType.Forge;
                else if (lowerLoader.Contains("optifine")) loaderType = LoaderType.Optifine;
                else if (lowerLoader.Contains("liteloader")) loaderType = LoaderType.LiteLoader;
                else
                {
                    if (Enum.TryParse(typeof(LoaderType), loader, true, out object? result) && result is LoaderType parsedLoader)
                        loaderType = parsedLoader;
                    else
                        loaderType = LoaderType.Vanilla;
                }

                string? versionName = null;
                if (isOffline)
                {
                    if (loaderType == LoaderType.Babric)
                    {
                        versionName = GameLaunchService.ResolveOfflineBabricVersion(version, versionModArg, path)
                            ?? throw new InvalidOperationException(LocalizationManager.GetString("GameLaunch.BabricOfflineMissing",
                                "Спочатку завантажте цю версію Babric онлайн, щоб запускати її офлайн."));
                    }
                    else if (string.IsNullOrWhiteSpace(versionModArg) || versionModArg.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            if (Directory.Exists(path.Versions))
                            {
                                var localDirs = Directory.GetDirectories(path.Versions).Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n));
                                var matched = localDirs.FirstOrDefault(d => !string.IsNullOrEmpty(d) && d.Contains(version, StringComparison.OrdinalIgnoreCase) && d.Contains(loader, StringComparison.OrdinalIgnoreCase));
                                if (!string.IsNullOrEmpty(matched)) versionName = matched;
                            }
                        }
                        catch { }
                    }

                    if (string.IsNullOrEmpty(versionName))
                    {
                        if (version.ToLower().Contains(loader.ToLower()))
                            versionName = version;
                        else
                        {
                            versionName = GameLaunchService.ResolveLoaderVersionName(loaderType, version, versionModArg);
                        }
                    }
                }
                else
                {
                    versionName = await _gameLaunchService.InstallVersionAsync(loaderType, version, versionModArg, launcher, token);
                }

                token.ThrowIfCancellationRequested();

                if (loaderType == LoaderType.Babric)
                {
                    versionModArg = BabricService.GetLoaderVersion(versionName);
                    await BabricService.PrepareGameDirectoryAsync(path, finalModPath, mLaunch, token);
                }

                string? effectiveServerIp = !string.IsNullOrEmpty(config.ServerIp) ? config.ServerIp : mLaunch.ServerIp;
                int effectiveServerPort = config.ServerPort > 0 ? config.ServerPort : mLaunch.ServerPort;
                Process process = await GameLaunchService.BuildGameProcessAsync(
                    launcher,
                    versionName,
                    mLaunch,
                    effectiveServerIp,
                    effectiveServerPort,
                    version,
                    isVersionValidated: !isOffline || loaderType == LoaderType.Babric,
                    cancellationToken: token);
                launchedProcess = process;

                if (SettingsManager.Default.EnableMod_Statistics) { _gameSessionManager.StartGameSession("mod"); }

                ServiceLocator.Current.GetService<IDispatcherService>().Invoke(() =>
                {
                    if (versionDownloadWindow.IsLoaded) versionDownloadWindow.CloseProgressWindow(cts);
                    ServiceLocator.Current.GetService<IMainWindowController>().Minimize();
                });

                await DiscordController.UpdatePresence(string.Format(LocalizationManager.GetString("DiscordRPC.PlayingModpack", "Грає в мод-збірку {0}"), nameModPack), resetTimer: true);

                PreviewConsoleLogger.Info(
                    $"Launching Modpack | Name={nameModPack} | Version={version} | Loader={loaderType} ({versionMod}) | RAM={config.MaximumRamMb}MB | Java={process.StartInfo.FileName}");

                StartModpackProcess(
                    process,
                    installedModpack.IsConsoleLogOpened,
                    ServiceLocator.Current.GetService<IMainWindowController>());

                GameLaunchService.ActiveMinecraftVersion = version;
                GameLaunchService.ActiveLoaderType = loaderType;
                GameLaunchService.ActiveLoaderVersion = versionMod;
                GameLaunchService.ActiveModpackName = nameModPack;
                GameLaunchService.ActiveModpackTypeSite = installedModpack.TypeSite ?? typeSite;
                GameLaunchService.ActiveGamePath = finalModPath;
                GameLaunchService.ActiveProcess = process;

                if (SettingsManager.Default.CloseLaucnher)
                {
                    ServiceLocator.Current.GetService<IMainWindowController>().Close();
                }
                await MemoryCleaner.FlushMemoryAsync(trimWorkingSet: true);
                await process.WaitForExitAsync();
                GameLaunchService.ClearActiveProcessState(process);
                int exitCode = process.ExitCode;

                if (!SettingsManager.Default.CloseLaucnher)
                {
                    _ = DiscordController.UpdatePresence(LocalizationManager.GetString("DiscordRPC.InHome", "В головному вікні"), resetTimer: true);
                }

                if (exitCode != 0)
                {
                    ServiceLocator.Current.GetService<IDispatcherService>().Invoke(() =>
                    {
                        ServiceLocator.Current.GetService<IMainWindowController>().Restore();

                        if (!installedModpack.IsConsoleLogOpened)
                        {
                            string logFilePath = Path.Combine(finalModPath, "logs", "latest.log");
                            ServiceLocator.Current.GetService<IMainWindowController>().ShowGameLogFromFile(logFilePath);
                        }

                        ServiceLocator.Current.GetService<IDialogService>().ShowMessage(
                            string.Format(LocalizationManager.GetString("GameLaunch.CrashDesc", "Йой! Майнкрафт впав (Код помилки: {0}).\nЯ відкрила логи, щоб ми могли знайти конфліктний мод або помилку."), exitCode),
                            LocalizationManager.GetString("GameLaunch.CrashTitle", "Краш гри!"),
                            MascotEmotion.Sad);
                    });
                }
                else
                {
                    if (SettingsManager.Default.CloseLaucnher)
                    {
                        ServiceLocator.Current.GetService<IDispatcherService>().Invoke(() => Environment.Exit(0));
                    }
                    else
                    {
                        ServiceLocator.Current.GetService<IDispatcherService>().Invoke(() =>
                        {
                            ServiceLocator.Current.GetService<IMainWindowController>().Restore();
                        });
                    }
                }
            }
            catch (OperationCanceledException)
            {
                ServiceLocator.Current.GetService<IDispatcherService>().Invoke(() =>
                {
                    if (versionDownloadWindow.IsLoaded) versionDownloadWindow.CloseProgressWindow(cts);
                    ServiceLocator.Current.GetService<IMainWindowController>().Restore();
                });
                ServiceLocator.Current.GetService<IDialogService>().ShowMessage(
                    LocalizationManager.GetString("Modpacks.LaunchCancelledDesc", "Добре, я зупинила завантаження модпаку.\nСпробуємо іншим разом!"),
                    LocalizationManager.GetString("GameLaunch.LaunchCancelledTitle", "Скасовано"),
                    MascotEmotion.Normal);
            }
            catch (Exception ex)
            {
                ServiceLocator.Current.GetService<IDispatcherService>().Invoke(() =>
                {
                    if (versionDownloadWindow.IsLoaded) versionDownloadWindow.CloseProgressWindow(cts);
                    ServiceLocator.Current.GetService<IMainWindowController>().Restore();
                });
                ServiceLocator.Current.GetService<IDialogService>().ShowMessage(
                    string.Format(LocalizationManager.GetString("Modpacks.LaunchCrashDesc", "Біда! Щось зламалося під час запуску модпаку.\n\nДеталі: {0}"), ex.Message),
                    LocalizationManager.GetString("Modpacks.ConfigCorruptedTitle", "Помилка"),
                    MascotEmotion.Sad);
            }
            finally
            {
                _gameSessionManager.StopGameSession();
                CleanupModpackProcess(ref launchedProcess);
                ServiceLocator.Current.GetService<IDispatcherService>().Invoke(() =>
                {
                    ServiceLocator.Current.GetService<IMainWindowController>().SetInstallVersionOnPlay(false);
                    ServiceLocator.Current.GetService<IMainWindowController>().SetPlayButtonText(LocalizationManager.GetString("GameLaunch.PlayBtnSelect", "ОБЕРІТЬ ВЕРСІЮ"));
                    if (versionDownloadWindow.IsLoaded) versionDownloadWindow.CloseProgressWindow(cts);
                });
                cts.Dispose();
            }
        }

        internal static void StartModpackProcess(Process process, bool isConsoleLogOpened, IMainWindowController windowController)
        {
            if (isConsoleLogOpened)
            {
                windowController.ShowGameLog(process);
            }
            else
            {
                process.StartInfo.RedirectStandardOutput = false;
                process.StartInfo.RedirectStandardError = false;
                process.Start();
            }
        }

        internal static void CleanupModpackProcess(ref Process? launchedProcess)
        {
            if (launchedProcess == null) return;

            GameLaunchService.ClearActiveProcessState(launchedProcess);
            launchedProcess.Dispose();
            launchedProcess = null;
        }
        private async Task<bool> DownloadModsFromManifestJsonAsync(string pathJson, string packFolder, ITaskProgressService progress, CancellationToken token)
        {
            if (!File.Exists(pathJson) || SettingsManager.Default.OfflineModLauncher) return false;

            try
            {
                string json = await File.ReadAllTextAsync(pathJson, token);
                var manifest = JObject.Parse(json);
                string? gameVersion = (string?)manifest["minecraft"]?["version"];
                string packLoader = ReadCurseForgeLoader(manifest["minecraft"]?["modLoaders"] as JArray, gameVersion).Loader;
                var files = manifest["files"] as JArray;
                if (files == null || files.Count == 0) return false;

                int total = files.Count;
                int completed = 0;
                int failedCount = 0;
                var downloadTasks = new List<Task>();

                var cfApi = await GetCfClientAsync();
                if (cfApi == null) return false;

                var allFiles = new Dictionary<int, CurseForge.APIClient.Models.Files.File>();
                var fileIds = files.Select(m => m.Value<int>("fileID")).Distinct().ToList();

                for (int i = 0; i < fileIds.Count; i += 50)
                {
                    token.ThrowIfCancellationRequested();
                    var chunk = fileIds.Skip(i).Take(50).ToList();
                    try
                    {
                        var resp = await cfApi.GetFilesAsync(new CurseForge.APIClient.Models.Files.GetModFilesRequestBody { FileIds = chunk });
                        if (resp?.Data != null)
                        {
                            foreach (var f in resp.Data) allFiles[f.Id] = f;
                        }
                    }
                    catch { }
                }

                foreach (var modEntry in files)
                {
                    downloadTasks.Add(Task.Run(async () =>
                    {
                        await _downloadSemaphore.WaitAsync(token);
                        try
                        {
                            token.ThrowIfCancellationRequested();
                            int projectId = modEntry.Value<int>("projectID");
                            int fileId = modEntry.Value<int>("fileID");

                            CurseForge.APIClient.Models.Files.File? data = null;
                            if (allFiles.TryGetValue(fileId, out var batchedData) && batchedData != null)
                            {
                                data = batchedData;
                            }
                            else
                            {
                                await Task.Delay(150, token);
                                try
                                {
                                    var file = await cfApi.GetModFileAsync(projectId, fileId);
                                    data = file?.Data;
                                }
                                catch { }
                            }

                            if (data == null) return;

                            string downloadUrl = data.DownloadUrl;
                            string fileName = data.FileName;
                            long fileLength = data.FileLength;

                            if (string.IsNullOrEmpty(downloadUrl) && !string.IsNullOrEmpty(fileName))
                            {
                                string strId = fileId.ToString();
                                if (strId.Length >= 4)
                                {
                                    string p1 = strId.Substring(0, strId.Length - 3);
                                    string p2 = strId.Substring(strId.Length - 3);
                                    downloadUrl = $"https://edge.forgecdn.net/files/{p1}/{p2}/{fileName}";
                                }
                            }

                            if (!string.IsNullOrEmpty(downloadUrl) && !string.IsNullOrEmpty(fileName))
                            {
                                string subFolder = GetFolderByFileType(fileName);
                                if (subFolder == "resourcepacks") subFolder = GetResourcePacksFolder(packLoader);
                                string targetDir = Path.Combine(packFolder, subFolder);
                                Directory.CreateDirectory(targetDir);
                                string fullPath = Path.Combine(targetDir, fileName);

                                bool needsDownload = !File.Exists(fullPath) && !File.Exists(fullPath + ".disabled") && !File.Exists(fullPath + ".installed");
                                if (!needsDownload && File.Exists(fullPath))
                                {
                                    long actualLength = new FileInfo(fullPath).Length;
                                    if (actualLength == 0 || (fileLength > 0 && actualLength != fileLength))
                                    {
                                        needsDownload = true;
                                    }
                                }

                                if (needsDownload)
                                {
                                    var activeItem = new ConcurrentDownloadItem { FileName = fileName, Progress = 0, Status = "Завантаження" };
                                    progress.AddActiveDownload(activeItem);

                                    progress.UpdateFileTaskProgress(total, completed, "");
                                    bool success = await DownloadFileWithProgress(downloadUrl, fullPath, progress, token, activeItem);

                                    progress.RemoveActiveDownload(activeItem);
                                    token.ThrowIfCancellationRequested();
                                    if (!success)
                                    {
                                        await HandleManualDownloadPrompt(downloadUrl, fullPath, fileName, token: token);
                                        if (!File.Exists(fullPath))
                                        {
                                            Interlocked.Increment(ref failedCount);
                                        }
                                    }
                                }
                            }
                        }
                        catch (OperationCanceledException) { throw; }
                        catch { Interlocked.Increment(ref failedCount); }
                        finally
                        {
                            _downloadSemaphore.Release();
                            Interlocked.Increment(ref completed);
                            progress.UpdateFileTaskProgress(total, completed, "");
                        }
                    }, token));
                }
                try { await Task.WhenAll(downloadTasks); }
                catch (OperationCanceledException) { return false; }
                return failedCount == 0 && !token.IsCancellationRequested;
            }
            catch (OperationCanceledException) { return false; }
            catch { return false; }
        }

        internal async Task<bool> DownloadModsFromIndexJsonAsync(string pathJson, string packFolder, ITaskProgressService progress, CancellationToken token, HttpClient? httpClient = null)
        {
            if (!File.Exists(pathJson) || SettingsManager.Default.OfflineModLauncher) return false;
            try
            {
                string json = await File.ReadAllTextAsync(pathJson);
                JObject index = JObject.Parse(json);
                var dependencies = index["dependencies"] as JObject;
                bool isBabric = BabricService.IsLoader(ReadModrinthLoader(dependencies, (string?)dependencies?["minecraft"]).Loader);
                var files = index["files"] as JArray;
                if (files == null || files.Count == 0) return false;

                int total = files.Count;
                int completed = 0;
                int failedCount = 0;
                var downloadTasks = new List<Task>();

                foreach (var file in files)
                {
                    downloadTasks.Add(Task.Run(async () =>
                    {
                        if (isBabric && (string?)file["env"]?["client"] == "unsupported")
                        {
                            Interlocked.Increment(ref completed);
                            return;
                        }

                        string fileName = "";

                        await _downloadSemaphore.WaitAsync(token);
                        try
                        {
                            token.ThrowIfCancellationRequested();
                            string? relativePath = file["path"]?.ToString();
                            var urls = file["downloads"] as JArray;
                            string? downloadUrl = urls?[0]?.ToString();
                            string? expectedSha1 = file["hashes"]?["sha1"]?.ToString();

                            if (!string.IsNullOrWhiteSpace(relativePath) && !string.IsNullOrWhiteSpace(downloadUrl))
                            {
                                fileName = Path.GetFileName(relativePath);
                                string fullPath;
                                if (isBabric)
                                {
                                    string[] segments = relativePath.Split('/');
                                    if (!segments.All(HistoricalVersionInstallerService.IsSafeVersionId))
                                    {
                                        Interlocked.Increment(ref failedCount);
                                        return;
                                    }
                                    fullPath = Path.Combine(packFolder, Path.Combine(segments));
                                }
                                else
                                {
                                    fullPath = Path.Combine(packFolder, GetFolderByFileType(fileName), fileName);
                                }
                                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                                bool needsDownload = !File.Exists(fullPath) && !File.Exists(fullPath + ".disabled") && !File.Exists(fullPath + ".installed");
                                if (!needsDownload && File.Exists(fullPath) && !string.IsNullOrEmpty(expectedSha1))
                                {
                                    string actualSha1 = await ComputeSha1Async(fullPath);
                                    if (!string.Equals(actualSha1, expectedSha1, StringComparison.OrdinalIgnoreCase))
                                    {
                                        System.Diagnostics.Debug.WriteLine($"[CL] SHA1 не збігається для {fileName}, перезавантажуємо.");
                                        needsDownload = true;
                                    }
                                }

                                if (needsDownload)
                                {
                                    var activeItem = new ConcurrentDownloadItem { FileName = fileName, Progress = 0, Status = "Завантаження" };
                                    progress.AddActiveDownload(activeItem);

                                    progress.UpdateFileTaskProgress(total, completed, "");
                                    bool success = await DownloadFileWithProgress(downloadUrl, fullPath, progress, token, activeItem, httpClient);

                                    progress.RemoveActiveDownload(activeItem);
                                    token.ThrowIfCancellationRequested();
                                    if (!success)
                                    {
                                        await HandleManualDownloadPrompt(downloadUrl, fullPath, fileName, token: token);
                                        if (!File.Exists(fullPath))
                                        {
                                            Interlocked.Increment(ref failedCount);
                                        }
                                    }
                                }
                            }
                        }
                        catch (OperationCanceledException) { throw; }
                        catch { Interlocked.Increment(ref failedCount); }
                        finally
                        {
                            _downloadSemaphore.Release();
                            Interlocked.Increment(ref completed);
                            progress.UpdateFileTaskProgress(total, completed, fileName);
                        }
                    }, token));
                }
                try { await Task.WhenAll(downloadTasks); }
                catch (OperationCanceledException) { return false; }
                return failedCount == 0 && !token.IsCancellationRequested;
            }
            catch (OperationCanceledException) { return false; }
            catch { return false; }
        }
        private async Task<bool> DownloadModsFromCustomJsonAsync(string jsonPath, string packFolder, ITaskProgressService progress, CancellationToken token)
        {
            if (SettingsManager.Default.OfflineModLauncher || !File.Exists(jsonPath)) return false;
            try
            {
                string json = await File.ReadAllTextAsync(jsonPath);
                List<ModInfo> mods = new List<ModInfo>();

                try
                {
                    var manifest = JsonConvert.DeserializeObject<CustomModpackManifest>(json);
                    if (manifest != null && manifest.Files != null && manifest.Files.Count > 0)
                    {
                        mods = manifest.Files;
                    }
                }
                catch { }

                if (mods.Count == 0)
                {
                    try
                    {
                        mods = JsonConvert.DeserializeObject<List<ModInfo>>(json) ?? new List<ModInfo>();
                    }
                    catch { return false; }
                }

                if (mods.Count == 0) return false;

                var processedIds = new HashSet<string>();
                var downloadTasks = new List<Task>();
                var queue = new Queue<ModInfo>(mods);

                int totalTasks = mods.Count;
                int completed = 0;
                int failedCount = 0;

                while (queue.Count > 0)
                {
                    var currentMod = queue.Dequeue();

                    string uniqueKey = !string.IsNullOrEmpty(currentMod.FileId) ? currentMod.FileId : currentMod.Url;
                    lock (processedIds)
                    {
                        if (processedIds.Contains(uniqueKey)) continue;
                        processedIds.Add(uniqueKey);
                    }

                    downloadTasks.Add(Task.Run(async () =>
                    {
                        await _downloadSemaphore.WaitAsync(token);
                        try
                        {
                            token.ThrowIfCancellationRequested();

                            string subFolder = currentMod.Type switch
                            {
                                "mod" => "mods",
                                "shader" => "shaderpacks",
                                "resourcepack" => GetResourcePacksFolder(currentMod.Loader),
                                "datapack" => "datapacks",
                                "map" => "saves",
                                _ => "mods"
                            };

                            string targetDir = Path.Combine(packFolder, subFolder);
                            Directory.CreateDirectory(targetDir);

                            string actualDownloadUrl = currentMod.Url;
                            if (string.IsNullOrEmpty(actualDownloadUrl) && !string.IsNullOrEmpty(currentMod.ProjectId) && !string.IsNullOrEmpty(currentMod.FileId))
                            {
                                try
                                {
                                    var cfApi = await GetCfClientAsync();
                                    if (cfApi != null)
                                    {
                                        var fileData = await cfApi.GetModFileAsync(int.Parse(currentMod.ProjectId), int.Parse(currentMod.FileId));
                                        if (fileData?.Data != null && !string.IsNullOrEmpty(fileData.Data.DownloadUrl))
                                        {
                                            actualDownloadUrl = fileData.Data.DownloadUrl;
                                        }
                                    }
                                }
                                catch { }
                            }

                            if (string.IsNullOrEmpty(actualDownloadUrl) && !string.IsNullOrEmpty(currentMod.FileId) && !string.IsNullOrEmpty(currentMod.FileName))
                            {
                                string fId = currentMod.FileId;
                                if (fId.Length >= 7)
                                {
                                    string part1 = fId.Substring(0, 4);
                                    string part2 = fId.Substring(4);
                                    actualDownloadUrl = $"https://edge.forgecdn.net/files/{part1}/{part2}/{Uri.EscapeDataString(currentMod.FileName)}";
                                }
                            }

                            string fileName = !string.IsNullOrEmpty(currentMod.FileName)
                                ? currentMod.FileName
                                : (string.IsNullOrEmpty(actualDownloadUrl) ? $"{currentMod.Name.Replace(" ", "_")}.jar" : Path.GetFileName(actualDownloadUrl));

                            if (!fileName.EndsWith(".jar") && !fileName.EndsWith(".zip"))
                                fileName = $"{currentMod.Name.Replace(" ", "_")}.zip";

                            string filePath = Path.Combine(targetDir, fileName);

                            if (!File.Exists(filePath) && !File.Exists(filePath + ".disabled") && !File.Exists(filePath + ".installed"))
                            {
                                progress.UpdateFileTaskProgress(totalTasks, completed, "");

                                bool success = false;
                                if (!string.IsNullOrEmpty(actualDownloadUrl))
                                {
                                    var activeItem = new ConcurrentDownloadItem { FileName = fileName, Progress = 0, Status = "Завантаження" };
                                    progress.AddActiveDownload(activeItem);

                                    success = await DownloadFileWithProgress(actualDownloadUrl, filePath, progress, token, activeItem);

                                    progress.RemoveActiveDownload(activeItem);
                                }

                                token.ThrowIfCancellationRequested();
                                if (!success)
                                {
                                    await HandleManualDownloadPrompt(actualDownloadUrl ?? "Порожнє посилання", filePath, fileName, token: token);
                                    if (!File.Exists(filePath))
                                    {
                                        Interlocked.Increment(ref failedCount);
                                    }
                                }
                            }

                            if (SettingsManager.Default.ModDep && currentMod.Type == "mod" && !string.IsNullOrEmpty(currentMod.FileId))
                            {
                                try
                                {
                                    var versionInfo = MapModInfoToVersionInfo(currentMod);
                                    var dependencies = await _modDownloadService.GetDependenciesModInfoAsync(versionInfo, currentMod.Loader, 0);

                                    foreach (var dep in dependencies)
                                    {
                                        string depKey = !string.IsNullOrEmpty(dep.FileId) ? dep.FileId : dep.Url;
                                        bool alreadyProcessed;
                                        lock (processedIds)
                                        {
                                            alreadyProcessed = processedIds.Contains(depKey);
                                        }
                                        if (!alreadyProcessed)
                                        {
                                            await DownloadDependencyRecursive(dep, packFolder, progress, token, processedIds);
                                        }
                                    }
                                }
                                catch (Exception ex) { Debug.WriteLine($"Dependency Error for {currentMod.Name}: {ex.Message}"); }
                            }
                            if (currentMod.Type == "map" && filePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(filePath))
                            {
                                try
                                {
                                    progress.UpdateFileTaskProgress(totalTasks, completed, $"Розпакування: {fileName}");

                                    string extractTarget = Path.Combine(targetDir, Path.GetFileNameWithoutExtension(fileName));

                                    if (Directory.Exists(extractTarget))
                                        Directory.Delete(extractTarget, true);

                                    ZipFile.ExtractToDirectory(filePath, extractTarget);

                                    File.WriteAllText(filePath + ".installed", "installed");
                                    File.Delete(filePath);

                                    var rootDir = new DirectoryInfo(extractTarget);
                                    var subDirs = rootDir.GetDirectories();
                                    var filesInRoot = rootDir.GetFiles();

                                    if (filesInRoot.Length == 0 && subDirs.Length == 1)
                                    {
                                        var nestedDir = subDirs[0];

                                        foreach (var file in nestedDir.GetFiles())
                                        {
                                            string destFile = Path.Combine(extractTarget, file.Name);
                                            file.MoveTo(destFile);
                                        }

                                        foreach (var dir in nestedDir.GetDirectories())
                                        {
                                            string destDir = Path.Combine(extractTarget, dir.Name);
                                            if (Directory.Exists(destDir)) Directory.Delete(destDir, true);
                                            dir.MoveTo(destDir);
                                        }

                                        nestedDir.Delete();
                                    }
                                }
                                catch (Exception ex)
                                {
                                    System.Diagnostics.Debug.WriteLine($"[CL Launcher] Помилка розпакування карти {fileName}: {ex.Message}");
                                }
                            }
                        }
                        catch (OperationCanceledException) { throw; }
                        catch { Interlocked.Increment(ref failedCount); }
                        finally
                        {
                            _downloadSemaphore.Release();
                            Interlocked.Increment(ref completed);
                            progress.UpdateFileTaskProgress(totalTasks, completed, "");
                        }
                    }, token));
                }

                try { await Task.WhenAll(downloadTasks); }
                catch (OperationCanceledException) { return false; }
                return failedCount == 0 && !token.IsCancellationRequested;
            }
            catch (OperationCanceledException) { return false; }
            catch { return false; }
        }
        private async Task DownloadDependencyRecursive(ModInfo mod, string packFolder, ITaskProgressService progress, CancellationToken token, HashSet<string> processedIds)
        {
            string uniqueKey = !string.IsNullOrEmpty(mod.FileId) ? mod.FileId : mod.Url;

            lock (processedIds)
            {
                if (processedIds.Contains(uniqueKey)) return;
                processedIds.Add(uniqueKey);
            }

            string targetDir = Path.Combine(packFolder, "mods");
            Directory.CreateDirectory(targetDir);
            string fileName = Path.GetFileName(mod.Url);
            string filePath = Path.Combine(targetDir, fileName);

            if (!File.Exists(filePath))
            {
                progress.UpdateFileTaskProgress(0, 0, $"Dep: {fileName}");
                await DownloadFileWithProgress(mod.Url, filePath, progress, token);
            }

            if (!string.IsNullOrEmpty(mod.FileId))
            {
                var versionInfo = MapModInfoToVersionInfo(mod);
                var subDeps = await _modDownloadService.GetDependenciesModInfoAsync(versionInfo, mod.Loader, 0);
                foreach (var subDep in subDeps)
                {
                    await DownloadDependencyRecursive(subDep, packFolder, progress, token, processedIds);
                }
            }
        }
        private ModVersionInfo MapModInfoToVersionInfo(ModInfo mod)
        {
            string site = "Modrinth";
            if (mod.Url.Contains("curseforge") || mod.Url.Contains("mediafile")) site = "CurseForge";

            return new ModVersionInfo
            {
                ModId = mod.ProjectId,
                VersionId = mod.FileId,
                DownloadUrl = mod.Url,
                VersionName = mod.Version,
                Site = site,
                GameVersions = new List<string> { mod.Version },
                Loaders = new List<string> { mod.Loader }
            };
        }
        internal async Task<bool> DownloadFileWithProgress(string url, string savePath, ITaskProgressService progress, CancellationToken token, ConcurrentDownloadItem? activeItem = null, HttpClient? httpClient = null)
        {
            string tempPath = savePath + ".tmp";
            var client = httpClient ?? WebHelper.Client;
            try
            {
                token.ThrowIfCancellationRequested();
                using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();

                long totalBytes = response.Content.Headers.ContentLength ?? -1;
                bool canReport = totalBytes > 0;
                long totalRead = 0;

                using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                using (var contentStream = await response.Content.ReadAsStreamAsync(token))
                {
                    byte[] buffer = new byte[81920];
                    int bytesRead;
                    long lastReportedBytes = 0;

                    while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, token)) > 0)
                    {
                        await fileStream.WriteAsync(buffer, 0, bytesRead, token);
                        totalRead += bytesRead;

                        if (canReport)
                        {
                            if (totalRead - lastReportedBytes > 102400 || totalRead == totalBytes)
                            {
                                lastReportedBytes = totalRead;
                                int percent = (int)(totalRead * 100 / totalBytes);
                                if (activeItem != null)
                                {
                                    activeItem.Progress = percent;
                                }
                                else
                                {
                                    progress.UpdateFileProgress(percent);
                                }
                            }
                        }
                    }
                }

                token.ThrowIfCancellationRequested();
                if (totalBytes > 0 && totalRead < totalBytes)
                {
                    TryDeleteTempFile(tempPath);
                    return false;
                }

                File.Move(tempPath, savePath, true);
                return true;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                TryDeleteTempFile(tempPath);
                throw;
            }
            catch
            {
                TryDeleteTempFile(tempPath);
                if (token.IsCancellationRequested)
                {
                    throw new OperationCanceledException(token);
                }
                return false;
            }
        }

        private static void TryDeleteTempFile(string tempPath)
        {
            if (!File.Exists(tempPath)) return;
            try { File.Delete(tempPath); } catch { }
        }

        private static async Task<string> ComputeSha1Async(string filePath)
        {
            using var sha1 = System.Security.Cryptography.SHA1.Create();
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
            byte[] hash = await Task.Run(() => sha1.ComputeHash(stream));
            return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
        }

        private static readonly string[] ModpackGameSubfolders =
        {
            "mods",
            "saves",
            "resourcepacks",
            "texturepacks",
            "shaderpacks"
        };

        public static string GetModpackGameDirectory(string modpackPath)
        {
            string primary = Path.Combine(modpackPath, "override");
            if (Directory.Exists(primary))
                return primary;

            string secondary = Path.Combine(modpackPath, "overrides");
            if (Directory.Exists(secondary))
                return secondary;

            string dotMinecraft = Path.Combine(modpackPath, ".minecraft");
            if (Directory.Exists(dotMinecraft))
                return dotMinecraft;

            if (Directory.Exists(modpackPath) &&
                ModpackGameSubfolders.Any(folder => Directory.Exists(Path.Combine(modpackPath, folder))))
            {
                return modpackPath;
            }

            return primary;
        }

        public static string GetResourcePacksFolder(string? loader) =>
            BabricService.IsLoader(loader) ? "texturepacks" : "resourcepacks";

        private string GetFolderByFileType(string fileName)
        {
            string ext = Path.GetExtension(fileName).ToLower();

            if (ext == ".jar" || ext == ".litemod")
                return "mods";

            if (ext == ".cfg" || ext == ".toml" || ext == ".properties")
                return "config";

            if (ext == ".zip")
            {
                string name = fileName.ToLower();
                if (name.Contains("shader") || name.Contains("bsl") || name.Contains("seus") || name.Contains("sildur") || name.Contains("complementary"))
                    return "shaderpacks";
                if (name.Contains("resource") || name.Contains("pack") || name.Contains("texture"))
                    return "resourcepacks";
            }

            return "mods";
        }

        internal async Task HandleManualDownloadPrompt(string url, string fullPath, string filename, string errorMessage = "", CancellationToken token = default)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            await _manualPromptLock.WaitAsync(token);
            try
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                var dialogService = ServiceLocator.Current.GetService<IDialogService>();
                if (dialogService == null)
                {
                    return;
                }

                bool result = await dialogService.AskQuestionAsync(
                    string.Format(LocalizationManager.GetString("DownloadManager.ManualDownloadPromptDesc", "Ой, я не змогла завантажити цей файл:\n{0}\n\nСпробуєш скачати його вручну?"), filename),
                    LocalizationManager.GetString("DownloadManager.ManualDownloadPromptTitle", "Помилка завантаження"),
                    MascotEmotion.Sad);

                if (result && !token.IsCancellationRequested)
                {
                    try
                    {
                        UrlOpener.Open(url);

                        dialogService.ShowMessage(
                            string.Format(LocalizationManager.GetString("DownloadManager.ManualDownloadInstructionDesc", "Я відкрила посилання. Будь ласка, збережи файл ось сюди:\n{0}"), fullPath),
                            LocalizationManager.GetString("DownloadManager.ManualDownloadInstructionTitle", "Інструкція"),
                            MascotEmotion.Alert);
                    }
                    catch (Exception ex)
                    {
                        dialogService.ShowMessage(
                            string.Format(LocalizationManager.GetString("DownloadManager.ManualDownloadBrowserErrorDesc", "Не вдалося відкрити посилання у браузері.\n{0}"), ex.Message),
                            LocalizationManager.GetString("DownloadManager.ManualDownloadBrowserErrorTitle", "Збій"),
                            MascotEmotion.Sad);
                    }
                }
            }
            finally
            {
                _manualPromptLock.Release();
            }
        }

        public void AddModpack(InstalledModpack modpack)
        {
            UpsertModpack(modpack, replaceExisting: false);
        }
        private string? FindIconInFolder(string rootFolder)
        {
            string[] commonNames = {
        "icon.png", "icon.jpg", "icon.jpeg",
        "instance.png", "instance.jpg",
        "logo.png", "pack.png", "manifest.png"
            };

            string[] foldersToCheck = {
        rootFolder,
        Path.Combine(rootFolder, "overrides"),
        Path.Combine(rootFolder, "override")
            };

            foreach (var folder in foldersToCheck)
            {
                if (!Directory.Exists(folder)) continue;

                try
                {
                    var files = Directory.GetFiles(folder);
                    foreach (var name in commonNames)
                    {
                        var match = Array.Find(files, f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
                        if (match != null)
                        {
                            return match;
                        }
                    }
                }
                catch { }
            }

            foreach (var folder in foldersToCheck)
            {
                if (!Directory.Exists(folder)) continue;

                try
                {
                    var imageFiles = Directory.EnumerateFiles(folder, "*.*", SearchOption.TopDirectoryOnly)
                                              .Where(s => s.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                                                          s.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                                                          s.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase));

                    var firstImage = imageFiles.FirstOrDefault();
                    if (firstImage != null)
                    {
                        return firstImage;
                    }
                }
                catch { }
            }

            return null;
        }
        public static (string Loader, string? Version) ReadModrinthLoader(JObject? dependencies, string? minecraftVersion)
        {
            if (dependencies == null)
                return ("Unknown", null);

            var loader = dependencies["babric-loader"] ?? dependencies["babric"];
            if (loader != null)
                return (BabricService.Name, loader.ToString());

            foreach (var (key, name) in new[]
            {
                ("quilt-loader", "Quilt"), ("neoforge", "NeoForge"), ("neoforge-loader", "NeoForge"),
                ("forge", "Forge"), ("forge-loader", "Forge")
            })
            {
                if (dependencies[key] is { } version)
                    return (name, version.ToString());
            }

            string? fabric = (dependencies["fabric-loader"] ?? dependencies["fabric"])?.ToString();
            if (fabric != null)
            {
                // Modrinth's mrpack format records the upstream Fabric loader version for Babric packs.
                return (BabricService.SupportsMinecraft(minecraftVersion) ? BabricService.Name : "Fabric", fabric);
            }

            return ("Unknown", null);
        }

        public static (string Loader, string? Version) ReadCurseForgeLoader(JArray? loaders, string? minecraftVersion)
        {
            string? id = (loaders?.FirstOrDefault(loader => loader["primary"]?.Value<bool>() == true)
                ?? loaders?.FirstOrDefault())?["id"]?.ToString();
            if (string.IsNullOrWhiteSpace(id))
                return ("Unknown", null);

            int separator = id.IndexOf('-');
            if (separator <= 0)
                return (id, null);

            string name = id[..separator];
            string version = id[(separator + 1)..];
            if (version.StartsWith("loader-", StringComparison.OrdinalIgnoreCase))
                version = version["loader-".Length..];

            if (BabricService.IsLoader(name) || (BabricService.SupportsMinecraft(minecraftVersion) &&
                name.Equals("Fabric", StringComparison.OrdinalIgnoreCase)))
                name = BabricService.Name;
            else
                name = name.ToLowerInvariant() switch
                {
                    "neoforge" => "NeoForge",
                    "liteloader" => "LiteLoader",
                    _ => char.ToUpperInvariant(name[0]) + name[1..]
                };

            return (name, version);
        }

        public async Task<InstalledModpack> ImportModpackFromFileAsync(string zipFilePath, bool overwrite = false)
        {
            string originalPackName = Path.GetFileNameWithoutExtension(zipFilePath);
            string packName = originalPackName;
            string extractPath = Path.Combine(SettingsManager.Default.PathLacunher, "CLModpack", packName);

            var existingPacks = LoadInstalledModpacks();
            bool isAlreadyRegistered = existingPacks.Any(p => string.Equals(p.Name, originalPackName, StringComparison.OrdinalIgnoreCase));

            if (Directory.Exists(extractPath))
            {
                if (overwrite || !isAlreadyRegistered)
                {
                    try { Directory.Delete(extractPath, true); } catch { }
                }
                else
                {
                    int counter = 1;
                    while (Directory.Exists(extractPath))
                    {
                        packName = $"{originalPackName} ({counter})";
                        extractPath = Path.Combine(SettingsManager.Default.PathLacunher, "CLModpack", packName);
                        counter++;
                    }
                }
            }

            try
            {
                Directory.CreateDirectory(extractPath);

            await Task.Run(() => ZipFile.ExtractToDirectory(zipFilePath, extractPath));

            var rootDir = new DirectoryInfo(extractPath);
            var subDirs = rootDir.GetDirectories();
            var files = rootDir.GetFiles();

            if (files.Length == 0 && subDirs.Length == 1)
            {
                var nestedDir = subDirs[0];

                foreach (var file in nestedDir.GetFiles())
                {
                    string destFile = Path.Combine(extractPath, file.Name);
                    file.MoveTo(destFile);
                }

                foreach (var dir in nestedDir.GetDirectories())
                {
                    string destDir = Path.Combine(extractPath, dir.Name);
                    if (Directory.Exists(destDir)) Directory.Delete(destDir, true);
                    dir.MoveTo(destDir);
                }

                nestedDir.Delete();
            }

            string clientOverridesPath = Path.Combine(extractPath, "client-overrides");
            string overridesPath = Path.Combine(extractPath, "overrides");

            if (Directory.Exists(clientOverridesPath))
            {
                if (!Directory.Exists(overridesPath)) Directory.CreateDirectory(overridesPath);

                foreach (var dirPath in Directory.GetDirectories(clientOverridesPath, "*", SearchOption.AllDirectories))
                {
                    Directory.CreateDirectory(dirPath.Replace(clientOverridesPath, overridesPath));
                }

                foreach (var newPath in Directory.GetFiles(clientOverridesPath, "*.*", SearchOption.AllDirectories))
                {
                    File.Move(newPath, newPath.Replace(clientOverridesPath, overridesPath), true);
                }

                Directory.Delete(clientOverridesPath, true);
            }

            string modrinthPath = Path.Combine(extractPath, "modrinth.index.json");
            string cursePath = Path.Combine(extractPath, "manifest.json");
            string customPath = Path.Combine(extractPath, "modpack.json");

            string? foundIconPath = null;
            InstalledModpack? newPack = null;

            if (File.Exists(modrinthPath))
            {
                try
                {
                    string json = await File.ReadAllTextAsync(modrinthPath);
                    JObject index = JObject.Parse(json);
                    string? iconFileName = index["icon"]?.ToString();

                    if (!string.IsNullOrEmpty(iconFileName))
                    {
                        string absoluteIconPath = Path.Combine(extractPath, iconFileName);
                        if (File.Exists(absoluteIconPath)) foundIconPath = absoluteIconPath;
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(foundIconPath))
            {
                foundIconPath = FindIconInFolder(extractPath);
            }

            string finalIconUrl = foundIconPath ?? $"{CL.Core.Platform.UIConfig.AssetScheme}/Icon/IconCL(Common).png";

            if (File.Exists(modrinthPath))
            {
                string json = await File.ReadAllTextAsync(modrinthPath);
                JObject index = JObject.Parse(json);

                string? version = index["dependencies"]?["minecraft"]?.ToString();
                var (loader, loaderVer) = ReadModrinthLoader(index["dependencies"] as JObject, version);

                newPack = new InstalledModpack
                {
                    Name = packName,
                    TypeSite = "Modrinth",
                    MinecraftVersion = version ?? "Unknown",
                    LoaderType = loader,
                    LoaderVersion = loaderVer ?? "Unknown",
                    Path = extractPath,
                    PathJson = modrinthPath,
                    UrlImage = finalIconUrl
                };
            }
            else if (File.Exists(cursePath))
            {
                string json = await File.ReadAllTextAsync(cursePath);
                JObject manifest = JObject.Parse(json);

                string? version = manifest["minecraft"]?["version"]?.ToString();
                var (loader, loaderVer) = ReadCurseForgeLoader(manifest["minecraft"]?["modLoaders"] as JArray, version);

                newPack = new InstalledModpack
                {
                    Name = manifest["name"]?.ToString() ?? packName,
                    TypeSite = "CurseForge",
                    MinecraftVersion = version ?? "Unknown",
                    LoaderType = loader,
                    LoaderVersion = loaderVer ?? "Unknown",
                    Path = extractPath,
                    PathJson = cursePath,
                    UrlImage = finalIconUrl
                };
            }
            else if (File.Exists(customPath))
            {
                string json = await File.ReadAllTextAsync(customPath);
                CustomModpackManifest? manifest = null;
                try
                {
                    manifest = JsonConvert.DeserializeObject<CustomModpackManifest>(json);
                }
                catch { }

                if (manifest != null && !string.IsNullOrEmpty(manifest.Minecraft))
                {
                    newPack = new InstalledModpack
                    {
                        Name = packName,
                        TypeSite = "Custom",
                        MinecraftVersion = manifest.Minecraft,
                        LoaderType = manifest.Loader ?? "Vanilla",
                        LoaderVersion = manifest.LoaderVersion ?? "Unknown",
                        Path = extractPath,
                        PathJson = customPath,
                        UrlImage = finalIconUrl,
                        AccentColor = string.IsNullOrWhiteSpace(manifest.AccentColor) ? null : manifest.AccentColor.Trim(),
                        BadgeText = string.IsNullOrWhiteSpace(manifest.BadgeText) ? null : manifest.BadgeText.Trim(),
                        BannerPath = ResolveLocalBannerPath(extractPath, manifest.BannerPath),
                        Description = string.IsNullOrWhiteSpace(manifest.Description) ? null : manifest.Description.Trim()
                    };
                }
                else
                {
                    var modList = JsonConvert.DeserializeObject<List<ModInfo>>(json);
                    string ver = modList?.FirstOrDefault(m => !string.IsNullOrEmpty(m.Version))?.Version ?? "Unknown";
                    string lType = modList?.FirstOrDefault(m => !string.IsNullOrEmpty(m.Loader))?.Loader
                        ?? modList?.FirstOrDefault(m => !string.IsNullOrEmpty(m.LoaderType))?.LoaderType
                        ?? "Forge";

                    newPack = new InstalledModpack
                    {
                        Name = packName,
                        TypeSite = "Custom",
                        MinecraftVersion = ver,
                        LoaderType = lType,
                        LoaderVersion = "Unknown",
                        Path = extractPath,
                        PathJson = customPath,
                        UrlImage = finalIconUrl,
                        AccentColor = string.IsNullOrWhiteSpace(manifest?.AccentColor) ? null : manifest?.AccentColor?.Trim(),
                        BadgeText = string.IsNullOrWhiteSpace(manifest?.BadgeText) ? null : manifest?.BadgeText?.Trim(),
                        BannerPath = ResolveLocalBannerPath(extractPath, manifest?.BannerPath),
                        Description = string.IsNullOrWhiteSpace(manifest?.Description) ? null : manifest?.Description?.Trim()
                    };
                }
            }
            else
            {
                newPack = new InstalledModpack
                {
                    Name = packName,
                    TypeSite = "Manual",
                    MinecraftVersion = "Unknown",
                    LoaderType = "Vanilla",
                    LoaderVersion = "",
                    Path = extractPath,
                    PathJson = "",
                    UrlImage = finalIconUrl
                };
            }

                AddModpack(newPack);
                return newPack;
            }
            catch
            {
                try
                {
                    if (Directory.Exists(extractPath))
                        Directory.Delete(extractPath, true);
                }
                catch { }
                throw;
            }
        }

        public async Task<InstalledModpack?> AutoDownloadAndInstallModpackAsync(
            string packName,
            string gameVersion,
            string loaderType,
            Action<string, double>? progressCallback = null,
            CancellationToken token = default,
            string? typeSite = null)
        {
            if (string.Equals(typeSite, "Custom", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string baseDir = SettingsManager.Default.PathLacunher;
            if (string.IsNullOrWhiteSpace(baseDir)) baseDir = PlatformPaths.DefaultLauncherPath();

            progressCallback?.Invoke($"Пошук «{packName}»...", 0.05);

            string? downloadUrl = null;
            string? fileName = null;
            string? iconUrl = null;

            bool allowModrinth = string.IsNullOrEmpty(typeSite) || string.Equals(typeSite, "Modrinth", StringComparison.OrdinalIgnoreCase);
            bool allowCurseForge = string.IsNullOrEmpty(typeSite) || string.Equals(typeSite, "CurseForge", StringComparison.OrdinalIgnoreCase);

            if (allowModrinth)
            {
                try
                {
                    string safeSearch = Uri.EscapeDataString(packName);
                    string safeLoader = loaderType?.ToLowerInvariant() ?? "fabric";
                    string safeVersion = gameVersion ?? "";

                    string searchUrl = $"https://api.modrinth.com/v2/search?query={safeSearch}&limit=5&sort=relevance";
                    string responseStr = await WebHelper.Client.GetStringAsync(searchUrl, token).ConfigureAwait(false);
                    var searchObj = JObject.Parse(responseStr);

                    if (searchObj["hits"] is JArray hits && hits.Count > 0)
                    {
                        JToken? matchedHit = hits.FirstOrDefault(h =>
                            string.Equals(h["title"]?.ToString(), packName, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(h["slug"]?.ToString(), packName, StringComparison.OrdinalIgnoreCase));

                        if (matchedHit != null)
                        {
                            string? projectId = matchedHit["project_id"]?.ToString();
                            iconUrl = matchedHit["icon_url"]?.ToString();

                            if (!string.IsNullOrEmpty(projectId))
                            {
                                string versionsUrl = $"https://api.modrinth.com/v2/project/{projectId}/version";
                                string verResponse = await WebHelper.Client.GetStringAsync(versionsUrl, token).ConfigureAwait(false);
                                var versions = JArray.Parse(verResponse);

                                foreach (var ver in versions)
                                {
                                    var gVers = ver["game_versions"]?.ToObject<List<string>>() ?? new();
                                    var loaders = ver["loaders"]?.ToObject<List<string>>() ?? new();

                                    bool versionMatches = string.IsNullOrEmpty(safeVersion) || gVers.Contains(safeVersion);
                                    bool loaderMatches = string.IsNullOrEmpty(safeLoader) || loaders.Contains(safeLoader) ||
                                        (BabricService.IsLoader(safeLoader) && BabricService.SupportsMinecraft(gameVersion) && loaders.Contains("fabric"));

                                    if (versionMatches && loaderMatches)
                                    {
                                        if (ver["files"] is JArray files)
                                        {
                                            foreach (var file in files)
                                            {
                                                string fName = file["filename"]?.ToString() ?? "";
                                                bool isPrimary = file["primary"]?.ToObject<bool>() == true;
                                                if (isPrimary || fName.EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase))
                                                {
                                                    downloadUrl = file["url"]?.ToString();
                                                    fileName = fName;
                                                    break;
                                                }
                                            }
                                        }
                                        if (!string.IsNullOrEmpty(downloadUrl)) break;
                                    }
                                }

                                if (string.IsNullOrEmpty(downloadUrl) && versions.Count > 0)
                                {
                                    var firstVer = versions.FirstOrDefault(v =>
                                        v["game_versions"]?.ToObject<List<string>>()?.Contains(safeVersion) == true)
                                        ?? versions.First();

                                    if (firstVer["files"] is JArray files)
                                    {
                                        foreach (var file in files)
                                        {
                                            string fName = file["filename"]?.ToString() ?? "";
                                            if (fName.EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase) || file["primary"]?.ToObject<bool>() == true)
                                            {
                                                downloadUrl = file["url"]?.ToString();
                                                fileName = fName;
                                                break;
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[ModpackService] Modrinth search error: {ex.Message}");
                }
            }

            if (string.IsNullOrEmpty(downloadUrl) && allowCurseForge)
            {
                try
                {
                    var cfClient = await GetCfClientAsync().ConfigureAwait(false);
                    if (cfClient != null)
                    {
                        var modLoaderType = (loaderType?.ToLowerInvariant()) switch
                        {
                            "forge" => CurseForge.APIClient.Models.Mods.ModLoaderType.Forge,
                            "fabric" => CurseForge.APIClient.Models.Mods.ModLoaderType.Fabric,
                            "quilt" => CurseForge.APIClient.Models.Mods.ModLoaderType.Quilt,
                            "neoforge" => CurseForge.APIClient.Models.Mods.ModLoaderType.NeoForge,
                            _ => CurseForge.APIClient.Models.Mods.ModLoaderType.Any
                        };

                        var cfSearch = await cfClient.SearchModsAsync(
                            gameId: 432,
                            searchFilter: packName,
                            classId: 4471,
                            pageSize: 5,
                            modLoaderType: modLoaderType,
                            gameVersion: gameVersion
                        ).ConfigureAwait(false);

                        if (cfSearch?.Data != null && cfSearch.Data.Count > 0)
                        {
                            var matchedMod = cfSearch.Data.FirstOrDefault(m =>
                                string.Equals(m.Name, packName, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(m.Slug, packName, StringComparison.OrdinalIgnoreCase));

                            if (matchedMod != null)
                            {
                                iconUrl = matchedMod.Logo?.Url;
                                var filesResponse = await cfClient.GetModFilesAsync(matchedMod.Id, pageSize: 20).ConfigureAwait(false);
                                if (filesResponse?.Data != null && filesResponse.Data.Count > 0)
                                {
                                    var matchingFile = filesResponse.Data.FirstOrDefault(f =>
                                        (string.IsNullOrEmpty(gameVersion) || f.GameVersions.Contains(gameVersion)) &&
                                        !string.IsNullOrEmpty(f.DownloadUrl))
                                        ?? filesResponse.Data.FirstOrDefault(f => !string.IsNullOrEmpty(f.DownloadUrl));

                                    if (matchingFile != null)
                                    {
                                        downloadUrl = matchingFile.DownloadUrl;
                                        fileName = matchingFile.FileName;
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[ModpackService] CurseForge search error: {ex.Message}");
                }
            }

            if (string.IsNullOrEmpty(downloadUrl))
            {
                return null;
            }

            progressCallback?.Invoke($"Завантаження «{packName}»...", 0.15);

            string tempFolder = Path.Combine(baseDir, "CLModpack", $"{packName}_TempDownload");
            Directory.CreateDirectory(tempFolder);
            string zipName = string.IsNullOrWhiteSpace(fileName) ? $"{packName}.zip" : fileName;
            string zipFilePath = Path.Combine(tempFolder, zipName);

            try
            {
                using (var response = await WebHelper.Client.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    long? totalBytes = response.Content.Headers.ContentLength;
                    await using var contentStream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                    await using var fileStream = new FileStream(zipFilePath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);

                    var buffer = new byte[8192];
                    long totalRead = 0;
                    int read;

                    while ((read = await contentStream.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                    {
                        await fileStream.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                        totalRead += read;

                        if (totalBytes is > 0)
                        {
                            double fraction = (double)totalRead / totalBytes.Value;
                            progressCallback?.Invoke($"Завантаження: {(int)(fraction * 100)}%", 0.15 + (fraction * 0.45));
                        }
                    }
                }

                progressCallback?.Invoke("Розпакування збірки...", 0.65);
                var installedPack = await ImportModpackFromFileAsync(zipFilePath, overwrite: true).ConfigureAwait(false);

                if (installedPack != null && !string.IsNullOrEmpty(iconUrl) &&
                    (string.IsNullOrEmpty(installedPack.UrlImage) || installedPack.UrlImage.Contains("IconCL(Common)")))
                {
                    try
                    {
                        string iconPath = Path.Combine(installedPack.Path, "icon.png");
                        byte[] imgBytes = await WebHelper.Client.GetByteArrayAsync(iconUrl, token).ConfigureAwait(false);
                        await File.WriteAllBytesAsync(iconPath, imgBytes, token).ConfigureAwait(false);
                        installedPack.UrlImage = iconPath;
                        AddModpack(installedPack);
                    }
                    catch { }
                }

                progressCallback?.Invoke("Збірку встановлено!", 1.0);
                return installedPack;
            }
            finally
            {
                try { if (Directory.Exists(tempFolder)) Directory.Delete(tempFolder, true); } catch { }
            }
        }
    }
}
