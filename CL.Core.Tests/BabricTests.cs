using CL.Core.Services;
using CmlLib.Core;
using CmlLib.Core.ProcessBuilder;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace CL.Core.Tests;

public sealed class BabricTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"cl-babric-{Guid.NewGuid():N}");

    [Fact]
    public async Task MetadataPrefersStableLoadersAndSkipsUnsupportedMinecraft()
    {
        using var handler = new MetaHandler("""
            [
              { "loader": { "version": "0.20.0-beta.1", "stable": false } },
              { "loader": { "version": "0.19.2", "stable": true } },
              { "loader": { "version": "0.19.2", "stable": true } },
              { "loader": { "version": "../bad", "stable": true } }
            ]
            """);
        using var client = new HttpClient(handler);
        var service = new BabricService(client);

        Assert.Empty(await service.GetLoaderVersionsAsync("1.21"));
        Assert.Null(handler.LastRequest);
        Assert.Equal(new[] { "0.19.2", "0.20.0-beta.1" }, await service.GetLoaderVersionsAsync("b1.7.3"));
        Assert.Equal("https://meta.babric.glass-launcher.net/v2/versions/loader/b1.7.3", handler.LastRequest);
    }

    [Fact]
    public async Task ProfileUsesVanillaJarAndDoesNotOverwriteFabric()
    {
        using var handler = new MetaHandler(ProfileJson("fabric-loader-0.19.2-b1.7.3"));
        using var client = new HttpClient(handler);
        var service = new BabricService(client);
        var path = new MinecraftPath(_root);

        const string fabricId = "fabric-loader-0.19.2-b1.7.3";
        string fabricPath = WriteVersion(path, fabricId, "{}");
        string id = await service.WriteProfileAsync(path, "0.19.2");
        var profile = JObject.Parse(File.ReadAllText(Path.Combine(path.Versions, id, id + ".json")));

        Assert.Equal("babric-loader-0.19.2-b1.7.3", id);
        Assert.Equal(id, (string?)profile["id"]);
        Assert.Equal("b1.7.3", (string?)profile["jar"]);
        Assert.Equal("b1.7.3", (string?)profile["inheritsFrom"]);
        Assert.Equal(21, (int?)profile["javaVersion"]?["majorVersion"]);
        Assert.Contains(profile["libraries"]!, library =>
            (string?)library["name"] == "org.lwjgl.lwjgl:lwjgl-platform:2.9.4+legacyfabric.17");
        Assert.True(BabricService.IsBabricProfile(profile));
        Assert.Equal("{}", File.ReadAllText(fabricPath));
    }

    [Fact]
    public async Task RejectsMismatchedProfilesBeforeWritingMetadata()
    {
        using var handler = new MetaHandler(ProfileJson("fabric-loader-0.18.0-b1.7.3"));
        using var client = new HttpClient(handler);
        var service = new BabricService(client);
        var path = new MinecraftPath(_root);

        await Assert.ThrowsAsync<ArgumentException>(() => service.WriteProfileAsync(path, "../bad"));
        Assert.Null(handler.LastRequest);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.WriteProfileAsync(path, "0.19.2"));
        Assert.False(File.Exists(Path.Combine(path.Versions, "babric-loader-0.19.2-b1.7.3", "babric-loader-0.19.2-b1.7.3.json")));
    }

    [Fact]
    public void OfflineLookupRecognizesUpstreamProfilesAndChecksRequiredFiles()
    {
        var path = new MinecraftPath(_root);
        WriteVersion(path, "b1.7.3", "{}", withJar: true);
        string newest = "babric-loader-0.20.1-b1.7.3";
        string installed = "fabric-loader-0.19.2-b1.7.3";
        WriteVersion(path, newest, ProfileJson(newest).Replace("intermediary-upstream", "intermediary-missing"));
        WriteVersion(path, installed, ProfileJson(installed));
        WriteVersion(path, "fabric-loader-0.21.0-b1.7.3", """{ "inheritsFrom": "b1.7.3" }""");
        string library = Path.Combine(path.Library, "babric", "intermediary-upstream", "b1.7.3", "intermediary-upstream-b1.7.3.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(library)!);
        File.WriteAllBytes(library, new byte[] { 1 });

        Assert.Equal(installed, BabricService.FindInstalledProfile(path, "b1.7.3", "Auto"));
        Assert.Equal(installed, BabricService.FindInstalledProfile(path, "b1.7.3", "0.19.2"));
        Assert.Equal(new[] { "0.19.2" }, BabricService.GetInstalledLoaderVersions(path));
        Assert.Null(BabricService.FindInstalledProfile(path, "b1.7.3", "0.20.1"));
        Assert.Null(BabricService.FindInstalledProfile(path, "b1.7.3", "0.21.0"));
        Assert.Null(BabricService.FindInstalledProfile(path, "1.21", "0.19.2"));
    }

    [Theory]
    [InlineData("""{ "minecraft":"b1.7.3", "fabric-loader":"0.16.7" }""", "b1.7.3", "Babric", "0.16.7")]
    [InlineData("""{ "minecraft":"b1.7.3", "babric-loader":"0.20.1", "fabric-loader":"0.16.7" }""", "b1.7.3", "Babric", "0.20.1")]
    [InlineData("""{ "minecraft":"1.21", "fabric-loader":"0.16.7" }""", "1.21", "Fabric", "0.16.7")]
    [InlineData("""{ "minecraft":"b1.7.3", "quilt-loader":"0.25.0" }""", "b1.7.3", "Quilt", "0.25.0")]
    public void ImportsBabricFromModrinthDependencyMetadata(string dependencies, string game, string loader, string loaderVersion)
    {
        Assert.Equal((loader, loaderVersion), ModpackService.ReadModrinthLoader(JObject.Parse(dependencies), game));
    }

    [Theory]
    [InlineData("babric-loader-0.20.1", "b1.7.3", "Babric", "0.20.1")]
    [InlineData("fabric-0.16.7", "b1.7.3", "Babric", "0.16.7")]
    [InlineData("fabric-0.16.7", "1.21", "Fabric", "0.16.7")]
    public void ReadsPrimaryCurseForgeLoader(string id, string game, string loader, string loaderVersion)
    {
        var loaders = JArray.Parse($$"""
            [{ "id": "forge-1.0", "primary": false }, { "id": "{{id}}", "primary": true }]
            """);
        Assert.Equal((loader, loaderVersion), ModpackService.ReadCurseForgeLoader(loaders, game));
    }

    [Fact]
    public void DefaultServerPortIsExplicitForTheBetaApplet()
    {
        var options = new MLaunchOption();
        BabricService.ConfigureServer(options, "127.0.0.1", 0);
        BabricService.ConfigureServer(options, "127.0.0.1", 25565);

        Assert.Equal("127.0.0.1", options.ServerIp);
        Assert.Equal(25565, options.ServerPort);
        Assert.Equal(new[] { "--port", "25565" }, options.ExtraGameArguments.SelectMany(arg => arg.Values));
    }

    [Fact]
    public async Task DirectGameDirectoryReceivesLegacyResourcesWithoutOverwritingUserFiles()
    {
        var path = new MinecraftPath(_root);
        string index = Path.Combine(path.Assets, "indexes", "pre-1.6.json");
        const string hash = "69dfa6464c4b211024552e0a9425331342fba31a";
        string source = Path.Combine(path.Assets, "objects", hash[..2], hash);
        Directory.CreateDirectory(Path.GetDirectoryName(index)!);
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await File.WriteAllBytesAsync(source, new byte[] { 1, 2, 3 });
        await File.WriteAllTextAsync(index, $$"""
            { "objects": {
                "music/a.ogg": { "hash": "{{hash}}" },
                "music/b.ogg": { "hash": "{{hash}}" },
                "../escape": { "hash": "{{hash}}" }
            } }
            """);
        string directory = Path.Combine(_root, "Babric instance");
        string music = Path.Combine(directory, "resources", "music");
        Directory.CreateDirectory(music);
        await File.WriteAllBytesAsync(Path.Combine(music, "b.ogg"), new byte[] { 5 });

        var options = new MLaunchOption();
        await BabricService.PrepareGameDirectoryAsync(path, directory, options, CancellationToken.None);
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(Path.Combine(music, "a.ogg")));
        Assert.Equal(new byte[] { 5 }, await File.ReadAllBytesAsync(Path.Combine(music, "b.ogg")));
        Assert.False(File.Exists(Path.Combine(directory, "escape")));
        Assert.Equal(directory, options.ArgumentDictionary["game_directory"]);
        Assert.Equal(Path.Combine(directory, "resources"), options.ArgumentDictionary["game_assets"]);
    }

    [Fact]
    public async Task PrepareGameDirectoryHandlesMissingAssetIndexAndMissingObjects()
    {
        var path = new MinecraftPath(_root);
        string missingIndexDir = Path.Combine(_root, "MissingIndexInstance");
        var missingIndexOptions = new MLaunchOption();

        await BabricService.PrepareGameDirectoryAsync(path, missingIndexDir, missingIndexOptions, CancellationToken.None);

        Assert.Equal(missingIndexDir, missingIndexOptions.ArgumentDictionary["game_directory"]);
        Assert.Equal(Path.Combine(missingIndexDir, "resources"), missingIndexOptions.ArgumentDictionary["game_assets"]);

        string index = Path.Combine(path.Assets, "indexes", "pre-1.6.json");
        const string missingHash = "1111111111111111111111111111111111111111";
        const string presentHash = "2222222222222222222222222222222222222222";
        string presentSource = Path.Combine(path.Assets, "objects", presentHash[..2], presentHash);
        Directory.CreateDirectory(Path.GetDirectoryName(index)!);
        Directory.CreateDirectory(Path.GetDirectoryName(presentSource)!);
        await File.WriteAllBytesAsync(presentSource, new byte[] { 9, 8, 7 });
        await File.WriteAllTextAsync(index, $$"""
            { "objects": {
                "sound/missing.ogg": { "hash": "{{missingHash}}" },
                "sound/present.ogg": { "hash": "{{presentHash}}" }
            } }
            """);

        string partialDir = Path.Combine(_root, "PartialAssetsInstance");
        var partialOptions = new MLaunchOption();

        await BabricService.PrepareGameDirectoryAsync(path, partialDir, partialOptions, CancellationToken.None);

        Assert.False(File.Exists(Path.Combine(partialDir, "resources", "sound", "missing.ogg")));
        Assert.Equal(new byte[] { 9, 8, 7 }, await File.ReadAllBytesAsync(Path.Combine(partialDir, "resources", "sound", "present.ogg")));
        Assert.Equal(partialDir, partialOptions.ArgumentDictionary["game_directory"]);
        Assert.Equal(Path.Combine(partialDir, "resources"), partialOptions.ArgumentDictionary["game_assets"]);
    }

    [Fact]
    public void GetModpackGameDirectorySupportsOverrideDotMinecraftRootAndEmptyLayouts()
    {
        string emptyPack = Path.Combine(_root, "pack-empty");
        Directory.CreateDirectory(emptyPack);
        Assert.Equal(Path.Combine(emptyPack, "override"), ModpackService.GetModpackGameDirectory(emptyPack));

        string overridePack = Path.Combine(_root, "pack-override");
        Directory.CreateDirectory(Path.Combine(overridePack, "override"));
        Assert.Equal(Path.Combine(overridePack, "override"), ModpackService.GetModpackGameDirectory(overridePack));

        string overridesPack = Path.Combine(_root, "pack-overrides");
        Directory.CreateDirectory(Path.Combine(overridesPack, "overrides"));
        Assert.Equal(Path.Combine(overridesPack, "overrides"), ModpackService.GetModpackGameDirectory(overridesPack));

        string bothOverridesPack = Path.Combine(_root, "pack-both");
        Directory.CreateDirectory(Path.Combine(bothOverridesPack, "override"));
        Directory.CreateDirectory(Path.Combine(bothOverridesPack, "overrides"));
        Assert.Equal(Path.Combine(bothOverridesPack, "override"), ModpackService.GetModpackGameDirectory(bothOverridesPack));

        string dotMinecraftPack = Path.Combine(_root, "pack-dotmc");
        Directory.CreateDirectory(Path.Combine(dotMinecraftPack, ".minecraft"));
        Assert.Equal(Path.Combine(dotMinecraftPack, ".minecraft"), ModpackService.GetModpackGameDirectory(dotMinecraftPack));

        string rootModsPack = Path.Combine(_root, "pack-root-mods");
        Directory.CreateDirectory(Path.Combine(rootModsPack, "mods"));
        Assert.Equal(rootModsPack, ModpackService.GetModpackGameDirectory(rootModsPack));
    }

    [Fact]
    public void JavaRuntimeIntegrityRejectsCorruptedJvmAndCleansRuntimeDirectory()
    {
        string runtimeRoot = Path.Combine(_root, "runtime", "java-runtime-delta");
        string binDir = Path.Combine(runtimeRoot, "windows-x64", "bin");
        string serverDir = Path.Combine(binDir, "server");
        Directory.CreateDirectory(serverDir);

        string javaExe = Path.Combine(binDir, JavaLocator.ExecutableName);
        string jvmDll = Path.Combine(serverDir, "jvm.dll");
        File.WriteAllBytes(javaExe, new byte[4096]);
        File.WriteAllBytes(jvmDll, Array.Empty<byte>());

        Assert.False(BabricService.IsJavaRuntimeIntact(javaExe));
        Assert.True(BabricService.CleanupCorruptedRuntimeDirectory(runtimeRoot, javaExe));
        Assert.False(Directory.Exists(runtimeRoot));

        Directory.CreateDirectory(serverDir);
        File.WriteAllBytes(javaExe, new byte[4096]);
        File.WriteAllBytes(jvmDll, new byte[BabricService.MinJvmLibraryBytes + 1]);

        Assert.True(BabricService.IsJavaRuntimeIntact(javaExe));
        Assert.False(BabricService.CleanupCorruptedRuntimeDirectory(runtimeRoot, javaExe));
        Assert.True(Directory.Exists(runtimeRoot));
    }

    private static string ProfileJson(string id) => $$"""
        {
          "id": "{{id}}", "inheritsFrom": "b1.7.3", "mainClass": "net.fabricmc.loader.impl.launch.knot.KnotClient",
          "libraries": [{ "name": "babric:intermediary-upstream:b1.7.3" }]
        }
        """;

    private static string WriteVersion(MinecraftPath path, string id, string json, bool withJar = false)
    {
        string folder = Path.Combine(path.Versions, id);
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, id + ".json");
        File.WriteAllText(file, json);
        if (withJar) File.WriteAllBytes(Path.Combine(folder, id + ".jar"), new byte[] { 1 });
        return file;
    }

    private sealed class MetaHandler(string json) : HttpMessageHandler
    {
        public string? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request.RequestUri?.AbsoluteUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
