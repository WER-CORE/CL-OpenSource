using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CL.Core.Interfaces;
using CL.Core.Models;
using CL.Core.Platform;
using CL.Core.Services;
using Newtonsoft.Json;
using Xunit;

namespace CL.Core.Tests;

[Collection("ServiceLocatorAndSettings")]
public class ModsAndModpacksStabilityTests
{
    private sealed class NoOpDialogService : IDialogService
    {
        public void ShowMessage(string message, string? title = null, MascotEmotion emotion = MascotEmotion.Normal) { }
        public Task ShowMessageAsync(string message, string? title = null, MascotEmotion emotion = MascotEmotion.Normal) => Task.CompletedTask;
        public bool AskQuestion(string message, string? title = null, MascotEmotion emotion = MascotEmotion.Normal) => false;
        public Task<bool> AskQuestionAsync(string message, string? title = null, MascotEmotion emotion = MascotEmotion.Normal) => Task.FromResult(false);
        public Task<string?> OpenFileDialogAsync(string title, string filter) => Task.FromResult<string?>(string.Empty);
        public Task<string?> OpenFolderDialogAsync(string title) => Task.FromResult<string?>(string.Empty);
        public Task<string?> SaveFileDialogAsync(string title, string defaultFileName, string extension) => Task.FromResult<string?>(string.Empty);
    }

    private sealed class FakeProgressService : ITaskProgressService
    {
        public string Title { get; set; } = string.Empty;
        public CancellationTokenSource CTS { get; set; } = new CancellationTokenSource();
        public bool IsLoaded { get; set; } = true;
        public void ShowProgressWindow() => IsLoaded = true;
        public void CloseProgressWindow() => IsLoaded = false;
        public void UpdateVersionProgress(int progress, object version) { }
        public void UpdateFileTaskProgress(int totalFiles, int downloadedFiles, string fileName) { }
        public void UpdateFileProgress(int progress) { }
        public void AddActiveDownload(ConcurrentDownloadItem item) { }
        public void RemoveActiveDownload(ConcurrentDownloadItem item) { }
    }

    private sealed class FakeHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public int RequestCount { get; private set; }

        public FakeHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return _responder(request, cancellationToken);
        }
    }

    private sealed class IsolatedTestScope : IDisposable
    {
        private readonly string _prevFolder;
        private readonly AppSettings _prevSettings;
        private readonly string? _prevModpacksJson;

        public string RootDir { get; }
        public string LauncherDir { get; }
        public string DataDir { get; }
        public string InstalledJsonPath { get; }

        public IsolatedTestScope()
        {
            RootDir = Path.Combine(Path.GetTempPath(), $"cl-task02b-{Guid.NewGuid():N}");
            LauncherDir = Path.Combine(RootDir, "launcher");
            DataDir = Path.Combine(RootDir, "data");
            Directory.CreateDirectory(LauncherDir);
            Directory.CreateDirectory(DataDir);
            InstalledJsonPath = Path.Combine(DataDir, "installed_modpacks.json");

            _prevFolder = SettingsManager.FolderPath;
            _prevSettings = SettingsManager.Default;
            _prevModpacksJson = ModpackPaths.CustomInstalledModpacksJsonPath;

            SettingsManager.FolderPath = DataDir;
            SettingsManager.Default = new AppSettings
            {
                PathLacunher = LauncherDir,
                OfflineModLauncher = false
            };
            ModpackPaths.CustomInstalledModpacksJsonPath = InstalledJsonPath;

            ServiceLocator.Current.Register<IDialogService, NoOpDialogService>(new NoOpDialogService());
        }

        public void Dispose()
        {
            SettingsManager.FolderPath = _prevFolder;
            SettingsManager.Default = _prevSettings;
            ModpackPaths.CustomInstalledModpacksJsonPath = _prevModpacksJson;
            if (Directory.Exists(RootDir))
            {
                try { Directory.Delete(RootDir, true); } catch { }
            }
        }
    }

    private static ModpackService CreateModpackService()
    {
        var gm = new GameSessionManager();
        var la = new LastActionService();
        var gl = new GameLaunchService(gm, la);
        var md = new ModDownloadService();
        return new ModpackService(gm, gl, md);
    }

    private static HttpResponseMessage CreateTruncatedResponse(byte[] actualPayload, long declaredLength)
    {
        var content = new ByteArrayContent(actualPayload);
        content.Headers.ContentLength = declaredLength;
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    [Fact]
    public async Task ModDownloadService_TruncatedResponse_RejectsPartialJarAndCleansTempFile()
    {
        using var scope = new IsolatedTestScope();
        var service = new ModDownloadService();
        string targetPath = Path.Combine(scope.LauncherDir, "mods", "example.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

        using var handler = new FakeHttpMessageHandler((req, ct) =>
            Task.FromResult(CreateTruncatedResponse(Encoding.UTF8.GetBytes("truncated-jar"), 512)));
        using var client = new HttpClient(handler);

        await Assert.ThrowsAsync<IOException>(() =>
            service.DownloadFileHelperAsync("https://example.test/example.jar", targetPath, CancellationToken.None, null, client));

        Assert.False(File.Exists(targetPath));
        Assert.False(File.Exists(targetPath + ".tmp"));
        Assert.Equal(3, handler.RequestCount);
    }

    [Fact]
    public async Task ModDownloadService_HttpRequestExceptionExhausted_CleansUpTempFile()
    {
        using var scope = new IsolatedTestScope();
        var service = new ModDownloadService();
        string targetPath = Path.Combine(scope.LauncherDir, "mods", "failing.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        await File.WriteAllTextAsync(targetPath + ".tmp", "stale-tmp");

        using var handler = new FakeHttpMessageHandler((req, ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        using var client = new HttpClient(handler);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.DownloadFileHelperAsync("https://example.test/failing.jar", targetPath, CancellationToken.None, null, client));

        Assert.False(File.Exists(targetPath));
        Assert.False(File.Exists(targetPath + ".tmp"));
    }

    [Fact]
    public async Task ModDownloadService_ExistingFile_ReplacesAtomically()
    {
        using var scope = new IsolatedTestScope();
        var service = new ModDownloadService();
        string targetPath = Path.Combine(scope.LauncherDir, "mods", "sodium.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        await File.WriteAllTextAsync(targetPath, "old-broken-jar");

        byte[] validPayload = Encoding.UTF8.GetBytes("valid-new-mod-jar-contents");
        using var handler = new FakeHttpMessageHandler((req, ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(validPayload)
            }));
        using var client = new HttpClient(handler);

        await service.DownloadFileHelperAsync("https://example.test/sodium.jar", targetPath, CancellationToken.None, null, client);

        Assert.True(File.Exists(targetPath));
        Assert.Equal(validPayload, await File.ReadAllBytesAsync(targetPath));
        Assert.False(File.Exists(targetPath + ".tmp"));
    }

    [Fact]
    public async Task ModpackService_DownloadFileWithProgress_TruncatedStream_ReturnsFalseAndLeavesNoPartialFile()
    {
        using var scope = new IsolatedTestScope();
        var service = CreateModpackService();
        string targetPath = Path.Combine(scope.LauncherDir, "mods", "pack-mod.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

        using var handler = new FakeHttpMessageHandler((req, ct) =>
            Task.FromResult(CreateTruncatedResponse(Encoding.UTF8.GetBytes("short-body"), 1024)));
        using var client = new HttpClient(handler);

        bool result = await service.DownloadFileWithProgress(
            "https://example.test/pack-mod.jar",
            targetPath,
            new FakeProgressService(),
            CancellationToken.None,
            httpClient: client);

        Assert.False(result);
        Assert.False(File.Exists(targetPath));
        Assert.False(File.Exists(targetPath + ".tmp"));
    }

    [Fact]
    public async Task ModpackService_DownloadModsFromIndexJson_DisabledAndInstalledMods_DoNotFailWithFileNotFound()
    {
        using var scope = new IsolatedTestScope();
        var service = CreateModpackService();

        string packFolder = Path.Combine(scope.LauncherDir, "CLModpack", "PackWithDisabled");
        string modsDir = Path.Combine(packFolder, "mods");
        Directory.CreateDirectory(modsDir);

        await File.WriteAllTextAsync(Path.Combine(modsDir, "alpha.jar.disabled"), "disabled-mod");
        await File.WriteAllTextAsync(Path.Combine(modsDir, "beta.jar.installed"), "installed-mod");

        string indexPath = Path.Combine(packFolder, "modrinth.index.json");
        var indexPayload = new
        {
            files = new[]
            {
                new
                {
                    path = "mods/alpha.jar",
                    downloads = new[] { "https://example.test/alpha.jar" },
                    hashes = new { sha1 = "0123456789abcdef0123456789abcdef01234567" }
                },
                new
                {
                    path = "mods/beta.jar",
                    downloads = new[] { "https://example.test/beta.jar" },
                    hashes = new { sha1 = "fedcba9876543210fedcba9876543210fedcba98" }
                }
            }
        };
        await File.WriteAllTextAsync(indexPath, JsonConvert.SerializeObject(indexPayload));

        using var handler = new FakeHttpMessageHandler((req, ct) =>
            throw new InvalidOperationException("No HTTP download should occur for already disabled/installed mods."));
        using var client = new HttpClient(handler);

        bool ok = await service.DownloadModsFromIndexJsonAsync(
            indexPath,
            packFolder,
            new FakeProgressService(),
            CancellationToken.None,
            client);

        Assert.True(ok);
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task ModpackService_ImportModpackFromFile_CorruptedZip_CleansUpExtractDirectory()
    {
        using var scope = new IsolatedTestScope();
        var service = CreateModpackService();

        string corruptZip = Path.Combine(scope.RootDir, "broken-pack.zip");
        await File.WriteAllTextAsync(corruptZip, "this is definitely not a zip archive");
        string expectedExtractDir = Path.Combine(scope.LauncherDir, "CLModpack", "broken-pack");

        await Assert.ThrowsAnyAsync<Exception>(() => service.ImportModpackFromFileAsync(corruptZip));

        Assert.False(Directory.Exists(expectedExtractDir));
        Assert.Empty(service.LoadInstalledModpacks());
    }

    [Fact]
    public async Task ModpackService_AddAndDeleteModpack_ConcurrentCalls_PreserveValidJsonAndLeaveNoTempFiles()
    {
        using var scope = new IsolatedTestScope();
        var service = CreateModpackService();

        var addTasks = Enumerable.Range(1, 8).Select(i => Task.Run(() =>
            service.AddModpack(new InstalledModpack
            {
                Name = $"Pack_{i}",
                TypeSite = "Modrinth",
                MinecraftVersion = "1.20.1",
                LoaderType = "fabric",
                LoaderVersion = "0.15.0",
                Path = Path.Combine(scope.LauncherDir, "CLModpack", $"Pack_{i}"),
                PathJson = string.Empty,
                UrlImage = string.Empty
            })));

        await Task.WhenAll(addTasks);
        Assert.Equal(8, service.LoadInstalledModpacks().Count);

        var deleteTasks = Enumerable.Range(1, 4).Select(i => Task.Run(() =>
            service.DeleteModpack($"Pack_{i}")));

        await Task.WhenAll(deleteTasks);

        var remaining = service.LoadInstalledModpacks();
        Assert.Equal(4, remaining.Count);
        for (int i = 5; i <= 8; i++)
        {
            Assert.Contains(remaining, p => p.Name == $"Pack_{i}");
        }
        Assert.Empty(Directory.GetFiles(scope.DataDir, "*.tmp"));
    }

    [Fact]
    public async Task ModpackService_LoadInstalledModpacks_AfterReinit_PreservesLegacyCyrillicAndOrphanedDiskPacks()
    {
        using var scope = new IsolatedTestScope();

        string cyrillicDir = Path.Combine(scope.LauncherDir, "CLModpack", "Моя Збірка 1.20");
        string standardDir = Path.Combine(scope.LauncherDir, "CLModpack", "StandardPack");
        string orphanDir = Path.Combine(scope.LauncherDir, "CLModpack", "Загублена Збірка");
        string tempDir = Path.Combine(scope.LauncherDir, "CLModpack", "Extract_temp");
        Directory.CreateDirectory(cyrillicDir);
        Directory.CreateDirectory(standardDir);
        Directory.CreateDirectory(orphanDir);
        Directory.CreateDirectory(tempDir);

        File.WriteAllText(
            Path.Combine(orphanDir, "modpack.json"),
            JsonConvert.SerializeObject(new
            {
                Name = "Загублена Збірка",
                Minecraft = "1.20.4",
                Loader = "Fabric",
                LoaderVersion = "0.15.11"
            }),
            Encoding.UTF8);

        string legacyJson = """
            [
              {
                "Name": "Моя Збірка 1.20",
                "MinecraftVersion": "1.20.1",
                "OPack": null,
                "Height": "invalid"
              },
              "corrupted-entry",
              {
                "Name": "StandardPack",
                "TypeSite": "Modrinth",
                "MinecraftVersion": "1.21.1",
                "LoaderType": "Fabric",
                "LoaderVersion": "0.16.0",
                "Path": "CLModpack/StandardPack"
              }
            ]
            """;
        File.WriteAllText(scope.InstalledJsonPath, legacyJson, Encoding.UTF8);

        var firstService = CreateModpackService();
        var loadedFirst = firstService.LoadInstalledModpacks();

        Assert.Equal(3, loadedFirst.Count);

        var cyrillicPack = Assert.Single(loadedFirst, p => p.Name == "Моя Збірка 1.20");
        Assert.Equal("Vanilla", cyrillicPack.LoaderType);
        Assert.Equal("Custom", cyrillicPack.TypeSite);
        Assert.Equal(4096, cyrillicPack.OPack);
        Assert.Equal(600, cyrillicPack.Height);
        Assert.Equal(cyrillicDir, cyrillicPack.Path);

        var standardPack = Assert.Single(loadedFirst, p => p.Name == "StandardPack");
        Assert.Equal(Path.GetFullPath(standardDir), Path.GetFullPath(standardPack.Path));

        var orphanPack = Assert.Single(loadedFirst, p => p.Name == "Загублена Збірка");
        Assert.Equal("Fabric", orphanPack.LoaderType);
        Assert.Equal("1.20.4", orphanPack.MinecraftVersion);
        Assert.Equal(orphanDir, orphanPack.Path);

        Assert.DoesNotContain(loadedFirst, p => p.Name == "Extract_temp");

        var updateTasks = new[]
        {
            Task.Run(() => ModpackService.UpdateModpackProperty("Моя Збірка 1.20", "OPack", 6144)),
            Task.Run(() => ModpackService.UpsertModpack(new InstalledModpack
            {
                Name = "Нова Збірка",
                TypeSite = "Custom",
                MinecraftVersion = "1.21.4",
                LoaderType = "NeoForge",
                LoaderVersion = "21.4.1",
                Path = Path.Combine(scope.LauncherDir, "CLModpack", "Нова Збірка")
            }))
        };
        await Task.WhenAll(updateTasks);

        var reinitializedService = CreateModpackService();
        var reloaded = reinitializedService.LoadInstalledModpacks();

        Assert.Equal(4, reloaded.Count);
        Assert.Equal(6144, Assert.Single(reloaded, p => p.Name == "Моя Збірка 1.20").OPack);
        Assert.Contains(reloaded, p => p.Name == "StandardPack");
        Assert.Contains(reloaded, p => p.Name == "Загублена Збірка");
        Assert.Contains(reloaded, p => p.Name == "Нова Збірка");
        Assert.Empty(Directory.GetFiles(scope.DataDir, "*.tmp"));
    }

    [Fact]
    public void ModpackService_UpdatePathAndCustomization_PersistsAllFieldsAcrossReload()
    {
        using var scope = new IsolatedTestScope();

        string initialDir = Path.Combine(scope.LauncherDir, "CLModpack", "CustomPack");
        string customDir = Path.Combine(scope.RootDir, "MovedModpacks", "CustomPack");
        string iconPath = Path.Combine(customDir, "icon.png");
        string orphanDir = Path.Combine(scope.LauncherDir, "CLModpack", "DiskOnlyPack");
        Directory.CreateDirectory(initialDir);
        Directory.CreateDirectory(customDir);
        Directory.CreateDirectory(orphanDir);
        File.WriteAllBytes(iconPath, new byte[] { 137, 80, 78, 71 });
        File.WriteAllText(
            Path.Combine(orphanDir, "modpack.json"),
            JsonConvert.SerializeObject(new
            {
                Name = "DiskOnlyPack",
                Minecraft = "1.20.1",
                Loader = "Fabric",
                LoaderVersion = "0.15.11"
            }),
            Encoding.UTF8);

        var service = CreateModpackService();
        service.AddModpack(new InstalledModpack
        {
            Name = "CustomPack",
            TypeSite = "Custom",
            MinecraftVersion = "1.20.1",
            LoaderType = "Fabric",
            LoaderVersion = "0.15.0",
            Path = initialDir,
            PathJson = string.Empty,
            UrlImage = string.Empty
        });

        Assert.True(ModpackService.UpdateModpackProperty("CustomPack", "Path", customDir));
        Assert.True(ModpackService.UpdateModpackProperty("CustomPack", "UrlImage", iconPath));
        Assert.True(ModpackService.UpdateModpackProperty("CustomPack", "OPack", 6144));
        Assert.True(ModpackService.UpdateModpackProperty("CustomPack", "Wdith", 1280));
        Assert.True(ModpackService.UpdateModpackProperty("CustomPack", "Height", 720));
        Assert.True(ModpackService.UpdateModpackProperty("CustomPack", "JavaPath", @"C:\Java\bin\javaw.exe"));
        Assert.True(ModpackService.UpdateModpackProperty("CustomPack", "IsConsoleLogOpened", true));
        Assert.True(ModpackService.UpdateModpackProperty("CustomPack", "EnterInServer", true));
        Assert.True(ModpackService.UpdateModpackProperty("CustomPack", "ServerIP", "play.example.org"));

        Assert.True(ModpackService.UpdateModpackProperty("DiskOnlyPack", "OPack", 5120));
        Assert.True(ModpackService.UpdateModpackProperty("DiskOnlyPack", "UrlImage", iconPath));

        var reloaded = CreateModpackService().LoadInstalledModpacks();

        var customPack = Assert.Single(reloaded, p => p.Name == "CustomPack");
        Assert.Equal(customDir, customPack.Path);
        Assert.Equal(iconPath, customPack.UrlImage);
        Assert.Equal(6144, customPack.OPack);
        Assert.Equal(1280, customPack.Wdith);
        Assert.Equal(720, customPack.Height);
        Assert.Equal(@"C:\Java\bin\javaw.exe", customPack.JavaPath);
        Assert.True(customPack.IsConsoleLogOpened);
        Assert.True(customPack.EnterInServer);
        Assert.Equal("play.example.org", customPack.ServerIP);

        var diskPack = Assert.Single(reloaded, p => p.Name == "DiskOnlyPack");
        Assert.Equal(5120, diskPack.OPack);
        Assert.Equal(iconPath, diskPack.UrlImage);

        var jsonOnDisk = JsonConvert.DeserializeObject<List<InstalledModpack>>(File.ReadAllText(scope.InstalledJsonPath, Encoding.UTF8));
        Assert.NotNull(jsonOnDisk);
        Assert.Contains(jsonOnDisk!, p => p.Name == "DiskOnlyPack" && p.OPack == 5120 && p.UrlImage == iconPath);
    }

    [Fact]
    public void ModpackService_SelectingJavaFromInstalledList_PersistsJavaPathAcrossReload()
    {
        using var scope = new IsolatedTestScope();

        string packDir = Path.Combine(scope.LauncherDir, "CLModpack", "JavaTestPack");
        Directory.CreateDirectory(packDir);

        string installedJdk21 = Path.Combine(scope.RootDir, "jdk-21", "bin", "java.exe");
        string installedJdk17 = Path.Combine(scope.RootDir, "jdk-17", "bin", "java.exe");

        var service = CreateModpackService();
        service.AddModpack(new InstalledModpack
        {
            Name = "JavaTestPack",
            TypeSite = "Custom",
            MinecraftVersion = "1.21.1",
            LoaderType = "Fabric",
            LoaderVersion = "0.16.5",
            Path = packDir,
            PathJson = string.Empty,
            UrlImage = string.Empty,
            JavaPath = string.Empty
        });

        Assert.True(ModpackService.UpdateModpackProperty("JavaTestPack", nameof(InstalledModpack.JavaPath), installedJdk21));
        var afterFirstSelect = Assert.Single(CreateModpackService().LoadInstalledModpacks(), p => p.Name == "JavaTestPack");
        Assert.Equal(installedJdk21, afterFirstSelect.JavaPath);

        Assert.True(ModpackService.UpdateModpackProperty("JavaTestPack", nameof(InstalledModpack.JavaPath), installedJdk17));
        var afterSecondSelect = Assert.Single(CreateModpackService().LoadInstalledModpacks(), p => p.Name == "JavaTestPack");
        Assert.Equal(installedJdk17, afterSecondSelect.JavaPath);

        Assert.True(ModpackService.UpdateModpackProperty("JavaTestPack", nameof(InstalledModpack.JavaPath), string.Empty));
        var afterClear = Assert.Single(CreateModpackService().LoadInstalledModpacks(), p => p.Name == "JavaTestPack");
        Assert.Equal(string.Empty, afterClear.JavaPath);
    }

    [Fact]
    public void ModpackService_SwitchingLoaderFromFabricToNeoForge_AndVanilla_ReplacesAndPersistsLoaderVersion()
    {
        using var scope = new IsolatedTestScope();

        string packDir = Path.Combine(scope.LauncherDir, "CLModpack", "LoaderSwitchPack");
        Directory.CreateDirectory(packDir);

        var service = CreateModpackService();
        service.AddModpack(new InstalledModpack
        {
            Name = "LoaderSwitchPack",
            TypeSite = "Custom",
            MinecraftVersion = "1.21.1",
            LoaderType = "Fabric",
            LoaderVersion = "0.16.5",
            Path = packDir,
            PathJson = string.Empty,
            UrlImage = string.Empty
        });

        var neoForgeVersions = new[] { "21.1.72", "21.1.71", "21.1.70" };
        string resolvedNeoForge = ModpackService.ResolveLoaderVersionSelection(
            "NeoForge",
            neoForgeVersions,
            preferredVersion: null,
            preservePreferredIfMissing: false);
        Assert.Equal("21.1.72", resolvedNeoForge);

        Assert.True(ModpackService.UpdateModpackLoader("LoaderSwitchPack", "NeoForge", resolvedNeoForge));

        var afterNeoForge = Assert.Single(CreateModpackService().LoadInstalledModpacks(), p => p.Name == "LoaderSwitchPack");
        Assert.Equal("NeoForge", afterNeoForge.LoaderType);
        Assert.Equal("21.1.72", afterNeoForge.LoaderVersion);

        string resolvedVanilla = ModpackService.ResolveLoaderVersionSelection(
            "Vanilla",
            neoForgeVersions,
            preferredVersion: "21.1.72",
            preservePreferredIfMissing: false);
        Assert.Equal(string.Empty, resolvedVanilla);

        Assert.True(ModpackService.UpdateModpackLoader("LoaderSwitchPack", "Vanilla", resolvedVanilla));

        var afterVanilla = Assert.Single(CreateModpackService().LoadInstalledModpacks(), p => p.Name == "LoaderSwitchPack");
        Assert.Equal("Vanilla", afterVanilla.LoaderType);
        Assert.Equal(string.Empty, afterVanilla.LoaderVersion);
    }

    [Fact]
    public void ModpackService_VisualCustomizationFields_RoundTripAndRemapCorrectly()
    {
        using var scope = new IsolatedTestScope();

        string packDir = Path.Combine(scope.LauncherDir, "CLModpack", "CustomLookPack");
        Directory.CreateDirectory(packDir);
        string bannerFile = Path.Combine(packDir, "banner.png");
        File.WriteAllBytes(bannerFile, new byte[] { 137, 80, 78, 71 });

        var service = CreateModpackService();
        service.AddModpack(new InstalledModpack
        {
            Name = "CustomLookPack",
            TypeSite = "Custom",
            MinecraftVersion = "1.21.1",
            LoaderType = "Fabric",
            LoaderVersion = "0.16.5",
            Path = packDir,
            PathJson = string.Empty,
            UrlImage = string.Empty,
            AccentColor = "#10B981",
            BadgeText = "RPG",
            BannerPath = "banner.png",
            Description = "Cozy survival pack"
        });

        var loaded = Assert.Single(service.LoadInstalledModpacks(), p => p.Name == "CustomLookPack");
        Assert.Equal("#10B981", loaded.AccentColor);
        Assert.Equal("RPG", loaded.BadgeText);
        Assert.Equal(Path.GetFullPath(bannerFile), loaded.BannerPath);
        Assert.Equal("Cozy survival pack", loaded.Description);

        string newLauncherDir = Path.Combine(scope.RootDir, "moved-launcher");
        string movedPackDir = Path.Combine(newLauncherDir, "CLModpack", "CustomLookPack");
        Directory.CreateDirectory(movedPackDir);
        string movedBannerFile = Path.Combine(movedPackDir, "banner.png");
        File.Copy(bannerFile, movedBannerFile, true);

        ModpackService.RemapModpackPaths(scope.LauncherDir, newLauncherDir);
        var afterRemap = Assert.Single(service.LoadInstalledModpacks(), p => p.Name == "CustomLookPack");
        Assert.Equal(movedPackDir, afterRemap.Path);
        Assert.Equal(movedBannerFile, afterRemap.BannerPath);

        Assert.True(ModpackService.UpdateModpackProperty("CustomLookPack", nameof(InstalledModpack.AccentColor), null));
        Assert.True(ModpackService.UpdateModpackProperty("CustomLookPack", nameof(InstalledModpack.BadgeText), null));
        Assert.True(ModpackService.UpdateModpackProperty("CustomLookPack", nameof(InstalledModpack.BannerPath), null));
        Assert.True(ModpackService.UpdateModpackProperty("CustomLookPack", nameof(InstalledModpack.Description), null));

        var afterClear = Assert.Single(service.LoadInstalledModpacks(), p => p.Name == "CustomLookPack");
        Assert.Null(afterClear.AccentColor);
        Assert.Null(afterClear.BadgeText);
        Assert.Null(afterClear.BannerPath);
        Assert.Null(afterClear.Description);

        var manifest = new CustomModpackManifest
        {
            Name = "CustomLookPack",
            Minecraft = "1.21.1",
            Loader = "Fabric",
            LoaderVersion = "0.16.5",
            AccentColor = "#3B82F6",
            BadgeText = "Tech",
            BannerPath = "banner.png",
            Description = "Exported note"
        };

        var roundTripped = JsonConvert.DeserializeObject<CustomModpackManifest>(JsonConvert.SerializeObject(manifest));
        Assert.NotNull(roundTripped);
        Assert.Equal("#3B82F6", roundTripped!.AccentColor);
        Assert.Equal("Tech", roundTripped.BadgeText);
        Assert.Equal("banner.png", roundTripped.BannerPath);
        Assert.Equal("Exported note", roundTripped.Description);
    }

    [Fact]
    public void ModpackService_LegacyManifestsWithoutVisualCustomization_LoadWithNullDefaults()
    {
        using var scope = new IsolatedTestScope();

        string packDir = Path.Combine(scope.LauncherDir, "CLModpack", "LegacyVisualPack");
        Directory.CreateDirectory(packDir);

        string legacyInstalledJson = $$"""
        [
          {
            "Name": "LegacyVisualPack",
            "TypeSite": "Custom",
            "MinecraftVersion": "1.20.1",
            "LoaderType": "Forge",
            "LoaderVersion": "47.3.0",
            "Path": {{JsonConvert.SerializeObject(packDir)}},
            "PathJson": "",
            "UrlImage": "",
            "OPack": 4096,
            "JavaPath": "C:/Java/bin/javaw.exe"
          }
        ]
        """;
        File.WriteAllText(scope.InstalledJsonPath, legacyInstalledJson, new UTF8Encoding(false));

        var loaded = Assert.Single(CreateModpackService().LoadInstalledModpacks(), p => p.Name == "LegacyVisualPack");
        Assert.Equal("Forge", loaded.LoaderType);
        Assert.Equal("1.20.1", loaded.MinecraftVersion);
        Assert.Equal("C:/Java/bin/javaw.exe", loaded.JavaPath);
        Assert.Null(loaded.AccentColor);
        Assert.Null(loaded.BadgeText);
        Assert.Null(loaded.BannerPath);
        Assert.Null(loaded.Description);

        const string legacyManifestJson = """
        {
          "Name": "LegacyVisualPack",
          "Author": "Player",
          "Version": "1.0.0",
          "Minecraft": "1.20.1",
          "Loader": "Forge",
          "LoaderVersion": "47.3.0",
          "HasCustomIcon": false,
          "Files": []
        }
        """;
        var manifest = JsonConvert.DeserializeObject<CustomModpackManifest>(legacyManifestJson);
        Assert.NotNull(manifest);
        Assert.Equal("LegacyVisualPack", manifest!.Name);
        Assert.Null(manifest.AccentColor);
        Assert.Null(manifest.BadgeText);
        Assert.Null(manifest.BannerPath);
        Assert.Null(manifest.Description);
    }
}
