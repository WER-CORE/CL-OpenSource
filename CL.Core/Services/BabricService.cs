using CL.Core.Helpers;
using CL.Core.Platform;
using CmlLib.Core;
using CmlLib.Core.Java;
using CmlLib.Core.ProcessBuilder;
using CmlLib.Core.Version;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CL.Core.Services
{
    public sealed class BabricService
    {
        public const string Name = "Babric";
        public const string MinecraftVersion = "b1.7.3";
        public const byte HomeSelectionType = 6;
        internal const int PreferredJavaMajor = 21;
        internal const int MaxJavaMajor = 25;
        internal const long MinJvmLibraryBytes = 900 * 1024;
        private const string MetaUrl = "https://meta.babric.glass-launcher.net/v2/versions/loader";
        private const string ProfilePrefix = "babric-loader-";
        private const string UpstreamPrefix = "fabric-loader-";
        private const string ProfileSuffix = "-" + MinecraftVersion;
        private const string Java21Component = "java-runtime-delta";
        private const string LwjglVersion = "2.9.4+legacyfabric.17";
        private const string LwjglGroup = "org.lwjgl.lwjgl:";
        private const string LwjglRepository = "https://maven.legacyfabric.net/";
        private static readonly Regex LoaderVersionPattern = new(@"\A[0-9][0-9A-Za-z.+_-]*\z");
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> InstallLocks = new(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        private readonly HttpClient _httpClient;

        public BabricService(HttpClient? httpClient = null)
        {
            _httpClient = httpClient ?? WebHelper.Client;
        }

        public static bool IsLoader(string? loader) =>
            string.Equals(loader, Name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(loader, "babric-loader", StringComparison.OrdinalIgnoreCase);

        public static bool SupportsMinecraft(string? version) =>
            string.Equals(version, MinecraftVersion, StringComparison.OrdinalIgnoreCase);

        public static bool IsProfileName(string? name) =>
            name?.StartsWith(ProfilePrefix, StringComparison.OrdinalIgnoreCase) == true &&
            GetLoaderVersion(name) != null;

        public static string GetProfileName(string loaderVersion) =>
            $"{ProfilePrefix}{loaderVersion}{ProfileSuffix}";

        public static string? GetLoaderVersion(string? profileName)
        {
            if (profileName?.EndsWith(ProfileSuffix, StringComparison.OrdinalIgnoreCase) != true)
                return null;

            string prefix = profileName.StartsWith(ProfilePrefix, StringComparison.OrdinalIgnoreCase)
                ? ProfilePrefix : UpstreamPrefix;
            if (!profileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                profileName.Length <= prefix.Length + ProfileSuffix.Length)
                return null;

            string version = profileName[prefix.Length..^ProfileSuffix.Length];
            return IsValidLoaderVersion(version) ? version : null;
        }

        private static bool IsValidLoaderVersion(string? version) =>
            version != null && LoaderVersionPattern.IsMatch(version) && !version.Contains("..", StringComparison.Ordinal);

        public async Task<IReadOnlyList<string>> GetLoaderVersionsAsync(string minecraftVersion, CancellationToken token = default)
        {
            if (!SupportsMinecraft(minecraftVersion))
                return Array.Empty<string>();

            string json = await GetMetadataAsync($"{MetaUrl}/{MinecraftVersion}", token).ConfigureAwait(false);
            return JArray.Parse(json)
                .Select(entry => entry["loader"])
                .OfType<JObject>()
                .OrderByDescending(loader => loader["stable"]?.Value<bool?>() == true)
                .Select(loader => loader["version"]?.Value<string>())
                .OfType<string>()
                .Where(IsValidLoaderVersion)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }

        internal async Task<string> InstallAsync(string minecraftVersion, string? loaderVersion, MinecraftLauncher launcher, CancellationToken token)
        {
            string? embeddedLoader = GetLoaderVersion(minecraftVersion);
            if (!SupportsMinecraft(minecraftVersion) && embeddedLoader == null)
                throw new ArgumentException(LocalizationManager.GetString("GameLaunch.BabricUnsupportedVersion",
                    "Babric підтримує лише Minecraft Beta 1.7.3."), nameof(minecraftVersion));

            loaderVersion = embeddedLoader ?? loaderVersion?.Trim();
            if (GameLaunchService.IsAutoLoaderVersion(loaderVersion))
            {
                try
                {
                    loaderVersion = (await GetLoaderVersionsAsync(MinecraftVersion, token)).FirstOrDefault();
                }
                catch (HttpRequestException)
                {
                    string? local = FindInstalledProfile(launcher.MinecraftPath, MinecraftVersion, null);
                    if (local != null) return local;
                    throw;
                }
                if (loaderVersion == null)
                    throw new InvalidOperationException(LocalizationManager.GetString("GameLaunch.BabricNoLoaderVersions",
                        "У каталозі Babric немає доступних версій завантажувача."));
            }

            var installLock = InstallLocks.GetOrAdd(Path.GetFullPath(launcher.MinecraftPath.Versions), _ => new SemaphoreSlim(1, 1));
            await installLock.WaitAsync(token).ConfigureAwait(false);
            try
            {
                string runtimeRoot = Path.Combine(launcher.MinecraftPath.Runtime, Java21Component);
                string java21 = launcher.JavaPathResolver.GetJavaBinaryPath(new JavaVersion(Java21Component), launcher.RulesContext);
                CleanupCorruptedRuntimeDirectory(runtimeRoot, java21);

                string? installed = FindInstalledProfile(launcher.MinecraftPath, MinecraftVersion, loaderVersion);
                if (installed != null)
                {
                    var installedProfile = ReadProfile(launcher.MinecraftPath, installed);
                    if (UsesPrismLwjgl(installedProfile))
                    {
                        bool needsJava8 = NeedsLegacyJava8(installedProfile);
                        if (!HasCompatibleJava(launcher.MinecraftPath.BasePath, needsJava8) && !IsJavaRuntimeIntact(java21))
                        {
                            await launcher.InstallAsync(installed, token).ConfigureAwait(false);
                            if (CleanupCorruptedRuntimeDirectory(runtimeRoot, java21) && !HasCompatibleJava(launcher.MinecraftPath.BasePath, needsJava8))
                                await launcher.InstallAsync(installed, token).ConfigureAwait(false);
                        }
                        return installed;
                    }
                }

                string profileName = await WriteProfileAsync(launcher.MinecraftPath, loaderVersion!, token);
                await launcher.InstallAsync(profileName, token);
                if (CleanupCorruptedRuntimeDirectory(runtimeRoot, java21) && !HasCompatibleJava(launcher.MinecraftPath.BasePath, false))
                    await launcher.InstallAsync(profileName, token).ConfigureAwait(false);

                if (!HistoricalVersionInstallerService.TryValidateInstallation(profileName, launcher.MinecraftPath, out string? error))
                    throw new InvalidOperationException(error);

                return profileName;
            }
            finally
            {
                installLock.Release();
            }
        }

        public async Task<string> WriteProfileAsync(MinecraftPath path, string loaderVersion, CancellationToken token = default)
        {
            if (!IsValidLoaderVersion(loaderVersion))
                throw new ArgumentException($"Invalid Babric loader version '{loaderVersion}'.", nameof(loaderVersion));

            string json = await GetMetadataAsync(
                $"{MetaUrl}/{MinecraftVersion}/{Uri.EscapeDataString(loaderVersion)}/profile/json", token).ConfigureAwait(false);
            var profile = JObject.Parse(json);
            string expectedId = $"{UpstreamPrefix}{loaderVersion}{ProfileSuffix}";
            if (!string.Equals((string?)profile["id"], expectedId, StringComparison.Ordinal) ||
                !IsBabricProfile(profile) || string.IsNullOrWhiteSpace((string?)profile["mainClass"]))
                throw new InvalidDataException($"Unexpected Babric profile returned for loader {loaderVersion}.");

            // Babric Meta uses Fabric's ID format. Give the profile its own ID in the shared versions directory.
            string profileName = GetProfileName(loaderVersion);
            profile["id"] = profileName;
            profile["type"] = "old_beta";
            profile["jar"] = MinecraftVersion;
            profile["javaVersion"] = new JObject
            {
                ["component"] = Java21Component,
                ["majorVersion"] = PreferredJavaMajor
            };
            ApplyPrismLwjgl((JArray)profile["libraries"]!);
            string profilePath = Path.Combine(path.Versions, profileName, $"{profileName}.json");
            await AtomicFileWriter.WriteAllTextAtomicAsync(profilePath, profile.ToString(Formatting.None), token).ConfigureAwait(false);
            return profileName;
        }

        private static void ApplyPrismLwjgl(JArray libraries)
        {
            // The official Babric Prism instance uses this LWJGL build for modern Java and ARM natives.
            // The older Meta profile's Linux natives link against the Java 8 libjawt ABI.
            foreach (var library in libraries.OfType<JObject>().Where(IsLwjglLibrary).ToArray())
                library.Remove();

            libraries.Add(LwjglJar("lwjgl", 1081524, "b0d3b134274c82aa401c90b42f0572063b1bf735"));
            libraries.Add(LwjglJar("lwjgl_util", 180575, "60b2bc63267f55fda5295d470e61d9fc672fa14c"));
            libraries.Add(new JObject
            {
                ["name"] = $"{LwjglGroup}lwjgl-platform:{LwjglVersion}",
                ["extract"] = new JObject { ["exclude"] = new JArray("META-INF/") },
                ["natives"] = new JObject
                {
                    ["linux"] = "natives-linux", ["osx"] = "natives-osx", ["windows"] = "natives-windows"
                },
                ["downloads"] = new JObject
                {
                    ["classifiers"] = new JObject
                    {
                        ["natives-linux"] = LwjglDownload("lwjgl-platform", "-natives-linux", 4434288, "6b4690115497fae88493aaf2e102993fe1a3dd1a"),
                        ["natives-osx"] = LwjglDownload("lwjgl-platform", "-natives-osx", 1599360, "720009ad4fb3ebc510d2452e97dec3b0c6b4182f"),
                        ["natives-windows"] = LwjglDownload("lwjgl-platform", "-natives-windows", 2491132, "ef651faca2fc0fdf97ef53ed56bbe0881655a96e")
                    }
                }
            });
        }

        private static JObject LwjglJar(string artifact, int size, string sha1) => new()
        {
            ["name"] = $"{LwjglGroup}{artifact}:{LwjglVersion}",
            ["downloads"] = new JObject { ["artifact"] = LwjglDownload(artifact, "", size, sha1) }
        };

        private static JObject LwjglDownload(string artifact, string classifier, int size, string sha1)
        {
            string relativePath = $"org/lwjgl/lwjgl/{artifact}/{LwjglVersion}/{artifact}-{LwjglVersion}{classifier}.jar";
            return new JObject
            {
                ["path"] = relativePath,
                ["url"] = LwjglRepository + relativePath,
                ["size"] = size,
                ["sha1"] = sha1
            };
        }

        private static bool IsLwjglLibrary(JObject library) =>
            ((string?)library["name"])?.StartsWith(LwjglGroup, StringComparison.Ordinal) == true;

        private static bool UsesPrismLwjgl(JObject? profile) =>
            profile?["libraries"] is JArray libraries &&
            libraries.OfType<JObject>().Any(library =>
                (string?)library["name"] == $"{LwjglGroup}lwjgl-platform:{LwjglVersion}");

        private static JObject? ReadProfile(MinecraftPath path, string id)
        {
            string file = Path.Combine(path.Versions, id, $"{id}.json");
            return File.Exists(file) ? JObject.Parse(File.ReadAllText(file)) : null;
        }

        internal static bool NeedsLegacyJava8(JObject? profile) =>
            OperatingSystem.IsLinux() && !UsesPrismLwjgl(profile) &&
            profile?["libraries"] is JArray libraries && libraries.OfType<JObject>().Any(IsLwjglLibrary);

        internal static bool HasCompatibleJava(string basePath, bool needsJava8)
        {
            int maxVersion = needsJava8 ? 8 : MaxJavaMajor;
            return JavaLocator.Detect(basePath).Any(java =>
                java.MajorVersion >= 8 &&
                java.MajorVersion <= maxVersion &&
                IsJavaRuntimeIntact(java.Executable));
        }

        internal static bool IsJavaRuntimeIntact(string? javaExecutable)
        {
            if (string.IsNullOrWhiteSpace(javaExecutable) || !File.Exists(javaExecutable))
                return false;

            try
            {
                if (new FileInfo(javaExecutable).Length <= 0)
                    return false;

                string? jvmLib = FindJvmLibraryPath(javaExecutable);
                return jvmLib != null && new FileInfo(jvmLib).Length > MinJvmLibraryBytes;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        internal static bool CleanupCorruptedRuntimeDirectory(string runtimeRoot, string? expectedExecutable = null)
        {
            if (string.IsNullOrWhiteSpace(runtimeRoot) || !Directory.Exists(runtimeRoot))
                return false;

            string? executable = !string.IsNullOrWhiteSpace(expectedExecutable) && File.Exists(expectedExecutable)
                ? expectedExecutable
                : FindRuntimeExecutable(runtimeRoot);

            if (IsJavaRuntimeIntact(executable))
                return false;

            try
            {
                Directory.Delete(runtimeRoot, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static string? FindRuntimeExecutable(string runtimeRoot)
        {
            try
            {
                return Directory.EnumerateFiles(runtimeRoot, JavaLocator.ExecutableName, SearchOption.AllDirectories)
                    .FirstOrDefault();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static string? FindJvmLibraryPath(string javaExecutable)
        {
            string? binDir = Path.GetDirectoryName(javaExecutable);
            if (string.IsNullOrEmpty(binDir))
                return null;

            string? javaHome = Path.GetDirectoryName(binDir);
            var candidates = new List<string>
            {
                Path.Combine(binDir, "server", "jvm.dll"),
                Path.Combine(binDir, "client", "jvm.dll")
            };

            if (!string.IsNullOrEmpty(javaHome))
            {
                candidates.Add(Path.Combine(javaHome, "jre", "bin", "server", "jvm.dll"));
                candidates.Add(Path.Combine(javaHome, "jre", "bin", "client", "jvm.dll"));
                candidates.Add(Path.Combine(javaHome, "lib", "server", "libjvm.so"));
                candidates.Add(Path.Combine(javaHome, "lib", "client", "libjvm.so"));
                candidates.Add(Path.Combine(javaHome, "lib", "server", "libjvm.dylib"));
                candidates.Add(Path.Combine(javaHome, "lib", "amd64", "server", "libjvm.so"));
                candidates.Add(Path.Combine(javaHome, "lib", "aarch64", "server", "libjvm.so"));
                candidates.Add(Path.Combine(javaHome, "jre", "lib", "amd64", "server", "libjvm.so"));
                candidates.Add(Path.Combine(javaHome, "jre", "lib", "aarch64", "server", "libjvm.so"));
                candidates.Add(Path.Combine(javaHome, "jre", "lib", "server", "libjvm.dylib"));
            }

            return candidates.FirstOrDefault(File.Exists);
        }

        internal static void ConfigureJava(MinecraftPath path, string profilePath, MLaunchOption options)
        {
            CleanupCorruptedRuntimeDirectory(Path.Combine(path.Runtime, Java21Component));

            var requirement = HistoricalLaunchCompatibilityService.ReadJavaRequirement(profilePath, path.Library);
            var profile = JObject.Parse(File.ReadAllText(profilePath));
            bool needsJava8 = NeedsLegacyJava8(profile);
            if (needsJava8)
                requirement = requirement with { MajorVersion = 8, AdvisedMaxVersion = 8 };

            string compatibilityMessage = needsJava8
                ? LocalizationManager.GetString("GameLaunch.BabricLegacyNativesJava",
                    "Цей профіль Babric потребує Java 8. Для новішої Java перевстановіть Babric у лаунчері онлайн.")
                : JavaCompatibilityMessage();
            var os = HistoricalLaunchCompatibilityService.GetCurrentOSPlatform();
            var arch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture;
            bool rosetta = HistoricalLaunchCompatibilityService.IsRosetta2Installed();
            bool IsSupported(JavaInstallation java) =>
                java.MajorVersion >= requirement.MinVersion &&
                java.MajorVersion <= requirement.AdvisedMaxVersion &&
                IsJavaRuntimeIntact(java.Executable);

            JavaSelectionResult selection;
            if (!string.IsNullOrWhiteSpace(options.JavaPath))
            {
                var java = JavaLocator.Inspect(options.JavaPath, "user");
                if (java == null || !IsSupported(java))
                    throw new InvalidOperationException(compatibilityMessage);
                selection = HistoricalLaunchCompatibilityService.ValidateExplicitJavaChoice(java, requirement, os, arch, rosetta);
            }
            else
            {
                var available = JavaLocator.Detect(path.BasePath).Where(IsSupported).ToList();
                if (available.Count == 0)
                    throw new InvalidOperationException(compatibilityMessage);
                selection = HistoricalLaunchCompatibilityService.SelectCompatibleJava(available, requirement, os, arch, rosetta);
            }

            if (!selection.Success || selection.Selected == null)
                throw new InvalidOperationException(selection.DiagnosticMessage ?? compatibilityMessage);
            options.JavaPath = selection.Selected.Executable;
        }

        private static string JavaCompatibilityMessage() => LocalizationManager.GetString(
            "GameLaunch.BabricJavaVersion", "Для Babric потрібна Java від 8 до 25. Оберіть сумісну Java у налаштуваннях.");

        internal static void ConfigureServer(MLaunchOption options, string? serverIp, int serverPort)
        {
            if (string.IsNullOrWhiteSpace(serverIp))
                return;

            options.ServerIp = serverIp;
            options.ServerPort = serverPort > 0 ? serverPort : 25565;
            // The legacy applet only connects when both --server and --port are present.
            // CmlLib omits --port for Minecraft's default port.
            if (options.ServerPort == 25565 && !options.ExtraGameArguments.Any(arg => arg.Values.Contains("--port")))
                options.ExtraGameArguments = options.ExtraGameArguments.Concat(new[] { new MArgument("--port"), new MArgument("25565") });
        }

        internal static async Task PrepareGameDirectoryAsync(MinecraftPath path, string gameDirectory, MLaunchOption options, CancellationToken token)
        {
            string resources = Path.Combine(gameDirectory, "resources");
            string assetIndex = Path.Combine(path.Assets, "indexes", "pre-1.6.json");
            if (File.Exists(assetIndex))
            {
                var index = JObject.Parse(await File.ReadAllTextAsync(assetIndex, token).ConfigureAwait(false));
                if (index["objects"] is JObject assets)
                {
                    foreach (var entry in assets.Properties())
                    {
                        token.ThrowIfCancellationRequested();
                        string? hash = (string?)entry.Value["hash"];
                        if (hash?.Length != 40 || !hash.All(Uri.IsHexDigit) ||
                            !entry.Name.Split('/').All(HistoricalVersionInstallerService.IsSafeVersionId))
                            continue;

                        string destination = Path.Combine(resources, entry.Name.Replace('/', Path.DirectorySeparatorChar));
                        if (File.Exists(destination))
                            continue;

                        string source = Path.Combine(path.Assets, "objects", hash[..2], hash);
                        if (!File.Exists(source))
                            continue;

                        byte[] bytes = await File.ReadAllBytesAsync(source, token).ConfigureAwait(false);
                        await AtomicFileWriter.WriteAllBytesAtomicAsync(destination, bytes, token).ConfigureAwait(false);
                    }
                }
            }

            options.ArgumentDictionary = new Dictionary<string, string>(options.ArgumentDictionary)
            {
                ["game_directory"] = gameDirectory,
                ["game_assets"] = resources
            };
        }

        internal static IVersion PrepareLaunchVersion(IVersion source, MinecraftPath path, MLaunchOption launchOption)
        {
            var version = source.ToMutableVersion();
            var parent = source.ParentVersion?.ToMutableVersion()
                ?? throw new InvalidDataException("Babric requires the Minecraft Beta 1.7.3 parent profile.");
            version.MainJarId = parent.MainJarId;
            version.ParentVersion = parent;

            // The Mojang profile launches via LaunchWrapper and carries a second ASM implementation.
            // Babric's profile supplies Knot, its own ASM and a replacement LWJGL.
            parent.LibraryList.RemoveAll(library =>
                library.Name.StartsWith("org.ow2.asm:asm-all:", StringComparison.Ordinal) ||
                library.Name.StartsWith("net.minecraft:launchwrapper:", StringComparison.Ordinal) ||
                library.Name.StartsWith("org.lwjgl.lwjgl:", StringComparison.Ordinal));

            // Mojang's pre-1.6 asset index uses map_to_resources.
            if (!launchOption.ArgumentDictionary.ContainsKey("game_assets"))
            {
                launchOption.ArgumentDictionary = new Dictionary<string, string>(launchOption.ArgumentDictionary)
                {
                    ["game_assets"] = Path.Combine(path.BasePath, "resources")
                };
            }
            return version;
        }

        public static bool IsBabricProfile(JObject profile) =>
            SupportsMinecraft((string?)profile["inheritsFrom"]) &&
            profile["libraries"] is JArray libraries &&
            libraries.OfType<JObject>().Any(lib =>
                ((string?)lib["name"])?.StartsWith("babric:intermediary", StringComparison.OrdinalIgnoreCase) == true);

        public static bool IsBabricProfile(string profilePath)
        {
            try
            {
                return IsBabricProfile(JObject.Parse(File.ReadAllText(profilePath)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return false;
            }
        }

        public static string? FindInstalledProfile(MinecraftPath path, string minecraftVersion, string? loaderVersion)
        {
            if (!SupportsMinecraft(minecraftVersion) && GetLoaderVersion(minecraftVersion) == null)
                return null;

            if (GetLoaderVersion(minecraftVersion) is { } embeddedVersion)
                loaderVersion = embeddedVersion;

            if (IsValidLoaderVersion(loaderVersion))
            {
                string canonical = GetProfileName(loaderVersion!);
                string upstream = $"{UpstreamPrefix}{loaderVersion}{ProfileSuffix}";
                if (IsInstalled(path, canonical)) return canonical;
                return IsInstalled(path, upstream) ? upstream : null;
            }

            return GameLaunchService.IsAutoLoaderVersion(loaderVersion)
                ? GetInstalledProfiles(path).FirstOrDefault()
                : null;
        }

        public static IEnumerable<string> GetInstalledLoaderVersions(MinecraftPath path) =>
            GetInstalledProfiles(path).Select(name => GetLoaderVersion(name)!).Distinct(StringComparer.Ordinal);

        private static IEnumerable<string> GetInstalledProfiles(MinecraftPath path)
        {
            if (!Directory.Exists(path.Versions))
                return Enumerable.Empty<string>();

            return Directory.EnumerateDirectories(path.Versions)
                .Select(dir => Path.GetFileName(dir)!)
                .Select(name => (Name: name, LoaderVersion: GetLoaderVersion(name)))
                .Where(profile => profile.LoaderVersion != null)
                .OrderByDescending(profile => Version.TryParse(profile.LoaderVersion, out var version) ? version : null)
                .ThenByDescending(profile => profile.LoaderVersion, StringComparer.Ordinal)
                .ThenByDescending(profile => IsProfileName(profile.Name))
                .Select(profile => profile.Name)
                .Where(name => IsInstalled(path, name));
        }

        private static bool IsInstalled(MinecraftPath path, string name) =>
            IsBabricProfile(Path.Combine(path.Versions, name, $"{name}.json")) &&
            HistoricalVersionInstallerService.IsVersionInstalled(name, path);

        private Task<string> GetMetadataAsync(string url, CancellationToken token) =>
            HttpRetryHelper.GetStringAsync(_httpClient, url, "ClegendaryLauncher/1.0", token);
    }
}
