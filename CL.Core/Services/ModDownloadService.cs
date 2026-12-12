using CurseForge.APIClient;
using CL.Core.Platform;
using CL.Core.Models;
using CL.Core.Interfaces;
using CurseForge.APIClient.Models.Files;
using CurseForge.APIClient.Models.Mods;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace CL.Core.Services
{
    public class ModSearchResult
    {
        public string ModId { get; set; } = string.Empty;
        public string Slug { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string IconUrl { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;
        public string Downloads { get; set; } = string.Empty;
        public string UpdatedDate { get; set; } = string.Empty;
        public string CreatedDate { get; set; } = string.Empty;
        public string Site { get; set; } = string.Empty;
        public int CF_FileId { get; set; }
    }
    public class ModVersionInfo
    {
        [JsonProperty("project_id")] public string ModId { get; set; } = string.Empty;
        [JsonProperty("id")] public string VersionId { get; set; } = string.Empty;
        [JsonProperty("version_number")] public string VersionName { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string DownloadUrl { get; set; } = string.Empty;
        public string Site { get; set; } = string.Empty;
        [JsonProperty("game_versions")] public List<string> GameVersions { get; set; } = new List<string>();
        [JsonProperty("loaders")] public List<string> Loaders { get; set; } = new List<string>();
        [JsonProperty("version_type")] public string VersionType { get; set; } = string.Empty;
    }
    public record DownloadProgressInfo(string FileName, int Percent, int FilesCompleted, int TotalFiles);

    public class ModDownloadService
    {
        private static readonly SemaphoreSlim _downloadSemaphore = new SemaphoreSlim(3);
        private readonly JsonSerializerSettings _modrinthSettings;

        static ModDownloadService()
        {
            WebHelper.Client.DefaultRequestHeaders.UserAgent.ParseAdd("CL-Legendary-Launcher/1.0");
        }

        public ModDownloadService()
        {
            _modrinthSettings = new JsonSerializerSettings();
            _modrinthSettings.Converters.Add(new ModrinthVersionConverter());
        }

        public string GetTargetFolderPath(InstalledModpack pack, byte modType)
        {
            string folderName = modType switch
            {
                1 => "shaderpacks",
                2 => "resourcepacks",
                3 => "saves",
                4 => "datapacks",
                _ => "mods"
            };
            return Path.Combine(pack.Path, folderName);
        }
        private async Task<ApiClient?> GetCfClientAsync() => await CurseForgeClientProvider.GetClientAsync();
        public async Task<List<ModSearchResult>> SearchModsAsync(string query, string site, string loader, int modType, int offset = 0, string? gameVersion = null)
        {
            if (BabricService.IsLoader(loader))
            {
                if (!string.IsNullOrWhiteSpace(gameVersion) && !BabricService.SupportsMinecraft(gameVersion))
                    return new List<ModSearchResult>();
                gameVersion = BabricService.MinecraftVersion;
            }

            if (site == "Modrinth") return await SearchModrinthAsync(query, loader, modType, offset, gameVersion);
            else return await SearchCurseForgeAsync(query, loader, modType, offset, gameVersion);
        }

        public async Task<List<ModVersionInfo>> GetVersionsAsync(ModSearchResult mod, string? gameVersion = null, string? loader = null)
        {
            if (BabricService.IsLoader(loader))
            {
                if (!string.IsNullOrWhiteSpace(gameVersion) && !BabricService.SupportsMinecraft(gameVersion))
                    return new List<ModVersionInfo>();
                gameVersion = BabricService.MinecraftVersion;
            }

            if (mod.Site == "Modrinth") return await GetModrinthVersionsAsync(mod.ModId, gameVersion, loader);
            else return await GetCurseForgeVersionsAsync(int.Parse(mod.ModId), gameVersion, loader);
        }

        public static bool IsBabricModVersion(ModVersionInfo version) =>
            version.GameVersions.Any(BabricService.SupportsMinecraft) &&
            (version.Loaders.Any(BabricService.IsLoader) ||
             (version.Site == "CurseForge" && version.Loaders.Contains("fabric", StringComparer.OrdinalIgnoreCase)));

        public async Task DownloadModWithDependenciesAsync(
            ModVersionInfo version,
            int modType,
            string? customDestinationPath = null,
            string? targetLoader = null)
        {
            ITaskProgressService progressWindow = ServiceLocator.Current.GetService<ITaskProgressService>();
            var cts = new CancellationTokenSource();

            ServiceLocator.Current.GetService<IDispatcherService>().Invoke(() =>
            {

                progressWindow.CTS = cts;
                progressWindow.ShowProgressWindow();
                progressWindow.UpdateVersionProgress(0, version.VersionName);
                progressWindow.UpdateFileTaskProgress(0, 0, LocalizationManager.GetString("DownloadManager.AnalyzingDependencies", "Аналіз залежностей..."));
            });

            var progressReporter = new Progress<DownloadProgressInfo>(info =>
            {
                if (progressWindow == null) return;

                progressWindow.UpdateFileProgress(info.Percent);

                if (info.TotalFiles > 0)
                {
                    int totalPercent = (int)((double)info.FilesCompleted / info.TotalFiles * 100);
                    progressWindow.UpdateVersionProgress(totalPercent, version.VersionName);
                    progressWindow.UpdateFileTaskProgress(info.TotalFiles, info.FilesCompleted, info.FileName);
                }
            });

            try
            {
                string modsFolder = string.IsNullOrEmpty(customDestinationPath)
                    ? Path.Combine(SettingsManager.Default.PathLacunher, modType switch { 1 => "shaderpacks", 2 => "resourcepacks", _ => "mods" })
                    : customDestinationPath;

                Directory.CreateDirectory(modsFolder);

                var filesToDownload = new HashSet<string> { version.DownloadUrl };

                if (modType == 0 && SettingsManager.Default.ModDep)
                {
                    var deps = await GetDependencyUrlsAsync(version, targetLoader);
                    if (deps != null)
                    {
                        foreach (var dep in deps) filesToDownload.Add(dep);
                    }
                }

                int totalFiles = filesToDownload.Count;
                int downloadedCount = 0;

                ((IProgress<DownloadProgressInfo>)progressReporter).Report(new DownloadProgressInfo("Start", 0, 0, totalFiles));

                var tasks = filesToDownload
                    .Where(url => !string.IsNullOrEmpty(url))
                    .Select(async url =>
                {
                    await _downloadSemaphore.WaitAsync(cts.Token);
                    try
                    {
                        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? parsedUri))
                        {
                            System.Diagnostics.Debug.WriteLine($"[CL] Некоректний URL залежності: {url}");
                            return;
                        }

                        string fileName = Path.GetFileName(parsedUri.AbsolutePath);
                        if (string.IsNullOrWhiteSpace(fileName)) fileName = $"mod_{Guid.NewGuid():N}.jar";
                        string filePath = Path.Combine(modsFolder, fileName);

                        if (!System.IO.File.Exists(filePath))
                        {
                            await DownloadFileHelperAsync(url, filePath, cts.Token, percent =>
                            {
                                ((IProgress<DownloadProgressInfo>)progressReporter).Report(
                                    new DownloadProgressInfo(fileName, percent, downloadedCount, totalFiles));
                            });
                        }

                        Interlocked.Increment(ref downloadedCount);

                        ((IProgress<DownloadProgressInfo>)progressReporter).Report(
                            new DownloadProgressInfo(fileName, 100, downloadedCount, totalFiles));
                    }
                    finally
                    {
                        _downloadSemaphore.Release();
                    }
                });

                await Task.WhenAll(tasks);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                ServiceLocator.Current.GetService<IDialogService>().ShowMessage(
                    string.Format(LocalizationManager.GetString("DownloadManager.ErrorDesc", "Помилка: {0}"), ex.Message),
                    LocalizationManager.GetString("DownloadManager.ErrorTitle", "Помилка завантаження"),
                    MascotEmotion.Sad);
            }
            finally
            {
                ServiceLocator.Current.GetService<IDispatcherService>().Invoke(() => progressWindow?.CloseProgressWindow(cts));
                cts.Dispose();
            }
        }

        internal async Task DownloadFileHelperAsync(string url, string path, CancellationToken token, Action<int>? onProgress, HttpClient? httpClient = null)
        {
            int maxRetries = 3;
            byte[] buffer = ArrayPool<byte>.Shared.Rent(8192);
            var client = httpClient ?? WebHelper.Client;
            string tempPath = path + ".tmp";

            try
            {
                for (int i = 0; i < maxRetries; i++)
                {
                    try
                    {
                        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);

                        if (response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable ||
                            response.StatusCode == (System.Net.HttpStatusCode)429)
                        {
                            if (i == maxRetries - 1) response.EnsureSuccessStatusCode();
                            await Task.Delay(2000 * (i + 1), token);
                            continue;
                        }

                        response.EnsureSuccessStatusCode();

                        long? totalBytes = response.Content.Headers.ContentLength;
                        long totalRead = 0;
                        using (var contentStream = await response.Content.ReadAsStreamAsync(token))
                        using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true))
                        {
                            int bytesRead;
                            long lastReportedBytes = 0;

                            while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, token)) > 0)
                            {
                                await fileStream.WriteAsync(buffer, 0, bytesRead, token);
                                totalRead += bytesRead;

                                if (totalBytes.HasValue && totalBytes.Value > 0)
                                {
                                    if (totalRead - lastReportedBytes > 102400 || totalRead == totalBytes.Value)
                                    {
                                        lastReportedBytes = totalRead;
                                        int percent = (int)((double)totalRead / totalBytes.Value * 100);
                                        onProgress?.Invoke(percent);
                                    }
                                }
                            }
                        }

                        if (totalBytes.HasValue && totalBytes.Value > 0 && totalRead < totalBytes.Value)
                        {
                            throw new IOException($"Incomplete download: received {totalRead} of {totalBytes.Value} bytes.");
                        }

                        System.IO.File.Move(tempPath, path, overwrite: true);
                        return;
                    }
                    catch (Exception ex) when (ex is HttpRequestException || ex is IOException)
                    {
                        if (System.IO.File.Exists(tempPath))
                        {
                            try { System.IO.File.Delete(tempPath); } catch { }
                        }

                        if (i == maxRetries - 1) throw;
                        await Task.Delay(1000, token);
                    }
                    catch (Exception)
                    {
                        if (System.IO.File.Exists(tempPath))
                        {
                            try { System.IO.File.Delete(tempPath); } catch { }
                        }
                        throw;
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        #region Modrinth Logic
        private async Task<List<ModSearchResult>> SearchModrinthAsync(string query, string loader, int modType, int offset = 0, string? gameVersion = null)
        {
            string projectType = modType switch
            {
                1 => "shader",
                2 => "resourcepack",
                3 => "no",
                4 => "datapack",
                _ => "mod"
            };

            var facets = new List<string>();

            if (!string.IsNullOrEmpty(projectType) && projectType != "no")
            {
                facets.Add($"[\"project_type:{projectType}\"]");
            }

            if (projectType == "mod" && !string.IsNullOrEmpty(loader) && modType != 4 &&
                !loader.Equals("vanilla", StringComparison.OrdinalIgnoreCase) &&
                !loader.Equals("vanila", StringComparison.OrdinalIgnoreCase))
            {
                string loaderLower = loader.ToLower();
                if (loaderLower == "quilt") facets.Add("[\"categories:quilt\",\"categories:fabric\"]");
                else if (loaderLower == "neoforge") facets.Add("[\"categories:neoforge\",\"categories:forge\"]");
                else facets.Add($"[\"categories:{loaderLower}\"]");
            }

            if (!string.IsNullOrWhiteSpace(gameVersion))
            {
                facets.Add($"[\"versions:{gameVersion.Trim()}\"]");
            }

            string facetsJson = "[" + string.Join(",", facets) + "]";
            string index = string.IsNullOrWhiteSpace(query) ? "downloads" : "relevance";
            string url = $"https://api.modrinth.com/v2/search?query={Uri.EscapeDataString(query ?? string.Empty)}&index={index}&offset={offset}&facets={facetsJson}&limit=10";

            try
            {
                var response = await WebHelper.Client.GetStringAsync(url);
                var result = JObject.Parse(response);
                var hits = result["hits"] as JArray;

                var list = new List<ModSearchResult>();
                if (hits == null) return list;

                foreach (var mod in hits)
                {
                    list.Add(new ModSearchResult
                    {
                        ModId = mod["project_id"]?.ToString() ?? string.Empty,
                        Slug = mod["slug"]?.ToString() ?? string.Empty,
                        Title = mod["title"]?.ToString() ?? string.Empty,
                        Description = mod["description"]?.ToString() ?? string.Empty,
                        IconUrl = mod["icon_url"]?.ToString() ?? string.Empty,
                        Author = mod["author"]?.ToString() ?? string.Empty,
                        Downloads = mod["downloads"]?.ToString() ?? string.Empty,
                        UpdatedDate = mod["date_modified"]?.ToString() ?? string.Empty,
                        Site = "Modrinth"
                    });
                }
                return list;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Modrinth Search Error: {ex.Message}");
                return new List<ModSearchResult>();
            }
        }

        private async Task<List<ModVersionInfo>> GetModrinthVersionsAsync(string modId, string? gameVersion = null, string? loader = null)
        {
            var queryParams = new List<string>();

            if (!string.IsNullOrWhiteSpace(gameVersion))
            {
                queryParams.Add($"game_versions=[%22{Uri.EscapeDataString(gameVersion.Trim())}%22]");
            }

            if (!string.IsNullOrWhiteSpace(loader) &&
                !loader.Equals("vanilla", StringComparison.OrdinalIgnoreCase) &&
                !loader.Equals("vanila", StringComparison.OrdinalIgnoreCase))
            {
                string loaderLower = loader.Trim().ToLower();
                if (loaderLower == "quilt")
                {
                    queryParams.Add("loaders=[%22quilt%22,%22fabric%22]");
                }
                else if (loaderLower == "neoforge")
                {
                    queryParams.Add("loaders=[%22neoforge%22,%22forge%22]");
                }
                else
                {
                    queryParams.Add($"loaders=[%22{Uri.EscapeDataString(loaderLower)}%22]");
                }
            }

            string queryString = queryParams.Count > 0 ? "?" + string.Join("&", queryParams) : "";
            string url = $"https://api.modrinth.com/v2/project/{modId}/version{queryString}";
            try
            {
                var response = await WebHelper.Client.GetStringAsync(url);
                var versions = JsonConvert.DeserializeObject<List<ModVersionInfo>>(response, _modrinthSettings);

                if (versions == null) return new List<ModVersionInfo>();

                var filtered = versions
                    .Where(v => v.VersionType == "release" || v.VersionType == "beta")
                    .ToList();

                return filtered.Count > 0 ? filtered : versions;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Modrinth Versions Error: {ex.Message}");
                return new List<ModVersionInfo>();
            }
        }
        #endregion

        #region CurseForge Logic
        private async Task<List<ModSearchResult>> SearchCurseForgeAsync(string query, string loader, int modType, int offset = 0, string? gameVersion = null)
        {
            var cfApi = await GetCfClientAsync();
            if (cfApi == null) return new List<ModSearchResult>();
            ModLoaderType? targetLoaderType = null;
            if (modType == 0 && !string.IsNullOrEmpty(loader) &&
                !loader.Equals("vanilla", StringComparison.OrdinalIgnoreCase) &&
                !loader.Equals("vanila", StringComparison.OrdinalIgnoreCase))
            {
                targetLoaderType = loader.ToLower() switch
                {
                    "forge" => ModLoaderType.Forge,
                    "fabric" or "babric" => ModLoaderType.Fabric,
                    "quilt" => ModLoaderType.Quilt,
                    "neoforge" => ModLoaderType.NeoForge,
                    "liteloader" => ModLoaderType.LiteLoader,
                    "optifine" => ModLoaderType.Any,
                    _ => ModLoaderType.Any
                };
            }

            int classId = modType switch
            {
                1 => 6552,
                2 => 12,
                3 => 17,
                4 => 6945,
                _ => 6
            };

            var sortField = string.IsNullOrWhiteSpace(query) ? ModsSearchSortField.Popularity : ModsSearchSortField.Featured;
            string? cleanQuery = query?.Trim();

            try
            {
                var response = await cfApi.SearchModsAsync(
                    gameId: 432,
                    classId: classId,
                    searchFilter: cleanQuery,
                    modLoaderType: targetLoaderType,
                    gameVersion: string.IsNullOrWhiteSpace(gameVersion) ? null : gameVersion.Trim(),
                    pageSize: 10,
                    sortField: sortField,
                    index: offset
                );

                var list = new List<ModSearchResult>();
                if (response?.Data == null) return list;

                foreach (var mod in response.Data)
                {
                    list.Add(new ModSearchResult
                    {
                        ModId = mod.Id.ToString(),
                        Slug = mod.Slug,
                        Title = mod.Name,
                        Description = mod.Summary,
                        IconUrl = mod.Logo?.Url ?? string.Empty,
                        Author = mod.Authors?.FirstOrDefault()?.Name ?? string.Empty,
                        Downloads = mod.DownloadCount.ToString(),
                        UpdatedDate = mod.DateModified.ToString("g"),
                        Site = "CurseForge",
                        CF_FileId = mod.MainFileId
                    });
                }
                return list;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"CurseForge Search Error: {ex.Message}");
                return new List<ModSearchResult>();
            }
        }
        private async Task<List<ModVersionInfo>> GetCurseForgeVersionsAsync(int modId, string? gameVersion = null, string? loader = null)
        {
            try
            {
                var cfApi = await GetCfClientAsync();
                if (cfApi == null) return new List<ModVersionInfo>();

                ModLoaderType? cfLoaderType = null;
                if (!string.IsNullOrWhiteSpace(loader) &&
                    !loader.Equals("vanilla", StringComparison.OrdinalIgnoreCase) &&
                    !loader.Equals("vanila", StringComparison.OrdinalIgnoreCase))
                {
                    cfLoaderType = loader.ToLower() switch
                    {
                        "forge" => ModLoaderType.Forge,
                        "fabric" or "babric" => ModLoaderType.Fabric,
                        "quilt" => ModLoaderType.Quilt,
                        "neoforge" => ModLoaderType.NeoForge,
                        "liteloader" => ModLoaderType.LiteLoader,
                        _ => null
                    };
                }

                var response = await cfApi.GetModFilesAsync(
                    modId: modId,
                    gameVersion: string.IsNullOrWhiteSpace(gameVersion) ? null : gameVersion.Trim(),
                    modLoaderType: cfLoaderType
                );

                var list = new List<ModVersionInfo>();
                if (response?.Data == null) return list;

                var candidateFiles = response.Data
                    .Where(file => file.ReleaseType == FileReleaseType.Release ||
                                   file.ReleaseType == FileReleaseType.Beta)
                    .ToList();

                var filesToUse = candidateFiles.Count > 0 ? candidateFiles : response.Data;

                foreach (var file in filesToUse)
                {
                    string downloadUrl = file.DownloadUrl;
                    if (string.IsNullOrEmpty(downloadUrl) && file.Id > 0 && !string.IsNullOrEmpty(file.FileName))
                    {
                        string fId = file.Id.ToString();
                        if (fId.Length >= 7)
                        {
                            string part1 = fId.Substring(0, 4);
                            string part2 = fId.Substring(4);
                            downloadUrl = $"https://edge.forgecdn.net/files/{part1}/{part2}/{Uri.EscapeDataString(file.FileName)}";
                        }
                    }

                    list.Add(new ModVersionInfo
                    {
                        ModId = modId.ToString(),
                        VersionId = file.Id.ToString(),
                        VersionName = file.DisplayName,
                        FileName = file.FileName,
                        DownloadUrl = downloadUrl,
                        Site = "CurseForge",
                        GameVersions = file.GameVersions.ToList(),
                        Loaders = file.GameVersions
                                      .Where(gv => gv == "Forge" || gv == "Fabric" || gv == "Quilt" || gv == "NeoForge" || BabricService.IsLoader(gv))
                                      .Select(l => l.ToLower()).ToList(),
                        VersionType = file.ReleaseType.ToString()
                    });
                }
                return list;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"CurseForge Versions Error: {ex.Message}");
                return new List<ModVersionInfo>();
            }
        }
        #endregion

        #region Dependency Logic
        private async Task<List<string>> GetDependencyUrlsAsync(ModVersionInfo parentMod, string? targetLoader)
        {
            try
            {
                if (parentMod.Site == "Modrinth")
                    return await GetModrinthDependencyUrls(parentMod, targetLoader);
                else
                    return await GetCurseForgeDependencyUrls(parentMod, targetLoader);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Global Dependency Error: {ex.Message}");
                return new List<string>();
            }
        }

        private async Task<List<string>> GetModrinthDependencyUrls(ModVersionInfo parentMod, string? targetLoader)
        {
            var urls = new List<string>();
            bool babric = BabricService.IsLoader(targetLoader);
            string? gameVersion = babric ? BabricService.MinecraftVersion : parentMod.GameVersions.FirstOrDefault();
            string? loader = babric ? "babric" : parentMod.Loaders.FirstOrDefault();

            if (string.IsNullOrEmpty(loader) || string.IsNullOrEmpty(gameVersion)) return urls;

            string url = $"https://api.modrinth.com/v2/version/{parentMod.VersionId}";
            try
            {
                var response = await WebHelper.Client.GetStringAsync(url);
                var versionData = JObject.Parse(response);
                var dependencies = versionData["dependencies"] as JArray;

                if (dependencies != null)
                {
                    foreach (var dep in dependencies)
                    {
                        if (dep["dependency_type"]?.ToString() == "required")
                        {
                            string? depProjectId = dep["project_id"]?.ToString();
                            string? requiredVersion = babric ? dep["version_id"]?.ToString() : null;
                            if (!string.IsNullOrWhiteSpace(requiredVersion))
                            {
                                string releaseJson = await WebHelper.Client.GetStringAsync($"https://api.modrinth.com/v2/version/{Uri.EscapeDataString(requiredVersion)}");
                                var release = JObject.Parse(releaseJson);
                                string? pinnedUrl = GetPrimaryModrinthFile(release)?["url"]?.ToString();
                                if (pinnedUrl != null) urls.Add(pinnedUrl);
                                continue;
                            }

                            if (depProjectId == null) continue;

                            string depUrl = $"https://api.modrinth.com/v2/project/{depProjectId}/version?loaders=[%22{loader}%22]&game_versions=[%22{gameVersion}%22]";
                            var depResponse = await WebHelper.Client.GetStringAsync(depUrl);
                            var depVersions = JArray.Parse(depResponse);

                            if (depVersions.Count > 0)
                            {
                                var fileUrl = depVersions.OfType<JObject>()
                                    .SelectMany(v => v["files"] as JArray ?? new JArray())
                                    .FirstOrDefault(f => f["url"] != null)?["url"]?.ToString();

                                if (fileUrl != null) urls.Add(fileUrl);
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Modrinth Deps Error: {ex.Message}"); }
            return urls;
        }
        private async Task<List<string>> GetCurseForgeDependencyUrls(ModVersionInfo parentMod, string? targetLoader)
        {
            var urls = new List<string>();
            bool babric = BabricService.IsLoader(targetLoader);
            string? gameVersion = babric ? BabricService.MinecraftVersion : parentMod.GameVersions.FirstOrDefault(v => v.StartsWith("1."));
            if (string.IsNullOrEmpty(gameVersion)) return urls;

            try
            {
                var cfApi = await GetCfClientAsync();
                if (cfApi == null) return urls;

                var fileData = await cfApi.GetModFileAsync(int.Parse(parentMod.ModId), int.Parse(parentMod.VersionId));
                if (fileData?.Data?.Dependencies != null)
                {
                    foreach (var dep in fileData.Data.Dependencies)
                    {
                        if (dep.RelationType == FileRelationType.RequiredDependency)
                        {
                            string? loader = babric ? "Fabric" : parentMod.Loaders.FirstOrDefault();
                            var depFiles = (!string.IsNullOrEmpty(loader))
                                ? await cfApi.GetModFilesAsync(modId: dep.ModId, gameVersion: gameVersion, modLoaderType: (ModLoaderType)Enum.Parse(typeof(ModLoaderType), loader, true))
                                : await cfApi.GetModFilesAsync(modId: dep.ModId, gameVersion: gameVersion);

                            if (depFiles?.Data?.Count > 0)
                            {
                                var latestFile = depFiles.Data
                                    .Where(f => f.ReleaseType == FileReleaseType.Release || f.ReleaseType == FileReleaseType.Beta)
                                    .OrderByDescending(f => f.FileDate)
                                    .FirstOrDefault();

                                if (latestFile?.DownloadUrl != null) urls.Add(latestFile.DownloadUrl);
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"CurseForge Deps Error: {ex.Message}"); }
            return urls;
        }
        #endregion

        #region Logic ModPack (Dependencies Info)
        public async Task<List<ModInfo>> GetDependenciesModInfoAsync(ModVersionInfo parentMod, string loaderType, int modTypeInt)
        {
            var dependenciesList = new List<ModInfo>();
            if (modTypeInt != 0) return dependenciesList;
            string typeStr = "mod";

            if (parentMod.Site == "Modrinth") return await GetModrinthDependenciesInfo(parentMod, loaderType, typeStr);
            else return await GetCurseForgeDependenciesInfo(parentMod, loaderType, typeStr);
        }

        private static JToken? GetPrimaryModrinthFile(JToken release) =>
            (release["files"] as JArray)?.FirstOrDefault(file => file["primary"]?.Value<bool>() == true)
            ?? (release["files"] as JArray)?.FirstOrDefault();

        private async Task<List<ModInfo>> GetModrinthDependenciesInfo(ModVersionInfo parentMod, string loader, string typeStr)
        {
            var list = new List<ModInfo>();
            bool babric = BabricService.IsLoader(loader);
            string? gameVersion = babric ? BabricService.MinecraftVersion : parentMod.GameVersions.FirstOrDefault();
            if (string.IsNullOrEmpty(loader) || string.IsNullOrEmpty(gameVersion)) return list;

            try
            {
                string url = $"https://api.modrinth.com/v2/version/{parentMod.VersionId}";
                var response = await WebHelper.Client.GetStringAsync(url);
                var versionData = JObject.Parse(response);
                var dependencies = versionData["dependencies"] as JArray;

                if (dependencies != null)
                {
                    foreach (var dep in dependencies)
                    {
                        if (dep["dependency_type"]?.ToString() == "required")
                        {
                            string? depProjectId = dep["project_id"]?.ToString();
                            JObject? pinnedRelease = null;
                            string? requiredVersion = babric ? dep["version_id"]?.ToString() : null;
                            if (!string.IsNullOrWhiteSpace(requiredVersion))
                            {
                                string releaseJson = await WebHelper.Client.GetStringAsync($"https://api.modrinth.com/v2/version/{Uri.EscapeDataString(requiredVersion)}");
                                pinnedRelease = JObject.Parse(releaseJson);
                                depProjectId ??= pinnedRelease["project_id"]?.ToString();
                            }
                            if (string.IsNullOrEmpty(depProjectId)) continue;

                            string projectUrl = $"https://api.modrinth.com/v2/project/{depProjectId}";
                            var projResponse = await WebHelper.Client.GetStringAsync(projectUrl);
                            var projData = JObject.Parse(projResponse);
                            string depName = projData["title"]?.ToString() ?? string.Empty;
                            string depIcon = projData["icon_url"]?.ToString() ?? string.Empty;

                            string verUrl = $"https://api.modrinth.com/v2/project/{depProjectId}/version?loaders=[%22{loader.ToLower()}%22]&game_versions=[%22{gameVersion}%22]";
                            JToken? bestVer = pinnedRelease;
                            if (bestVer == null)
                            {
                                var verResponse = await WebHelper.Client.GetStringAsync(verUrl);
                                bestVer = JArray.Parse(verResponse).FirstOrDefault();
                            }

                            if (bestVer != null)
                            {
                                var fileObj = GetPrimaryModrinthFile(bestVer);

                                if (fileObj != null)
                                {
                                    list.Add(new ModInfo
                                    {
                                        Name = depName,
                                        ProjectId = depProjectId,
                                        FileId = bestVer["id"]?.ToString() ?? string.Empty,
                                        Loader = loader,
                                        Version = gameVersion,
                                        Url = fileObj["url"]?.ToString() ?? string.Empty,
                                        LoaderType = loader,
                                        Type = typeStr,
                                        ImageURL = depIcon
                                    });
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Modrinth ModPack Error: {ex.Message}"); }
            return list;
        }
        private async Task<List<ModInfo>> GetCurseForgeDependenciesInfo(ModVersionInfo parentMod, string loader, string typeStr)
        {
            var list = new List<ModInfo>();
            string? gameVersion = BabricService.IsLoader(loader)
                ? BabricService.MinecraftVersion
                : parentMod.GameVersions.FirstOrDefault(v => v.StartsWith("1.") || v.StartsWith("b") || v.StartsWith("a") || v.StartsWith("rd-") || v.StartsWith("inf") || v.StartsWith("in-"))
                    ?? parentMod.GameVersions.FirstOrDefault();
            if (string.IsNullOrEmpty(gameVersion)) return list;

            try
            {
                var cfApi = await GetCfClientAsync();
                if (cfApi == null) return list;

                var fileData = await cfApi.GetModFileAsync(int.Parse(parentMod.ModId), int.Parse(parentMod.VersionId));
                if (fileData?.Data?.Dependencies == null) return list;

                ModLoaderType cfLoaderType = ModLoaderType.Any;
                Enum.TryParse(BabricService.IsLoader(loader) ? "Fabric" : loader, true, out cfLoaderType);

                foreach (var dep in fileData.Data.Dependencies)
                {
                    if (dep.RelationType == FileRelationType.RequiredDependency)
                    {
                        var modInfo = await cfApi.GetModAsync(dep.ModId);
                        if (modInfo?.Data == null) continue;

                        string depName = modInfo.Data.Name;
                        string depIcon = modInfo.Data.Logo?.Url ?? string.Empty;
                        CurseForge.APIClient.Models.Files.File? latestFile = null;

                        var depFilesResponse = await cfApi.GetModFilesAsync(modId: dep.ModId, gameVersion: gameVersion, modLoaderType: cfLoaderType);

                        if ((depFilesResponse?.Data == null || depFilesResponse.Data.Count == 0) && gameVersion.Count(c => c == '.') == 2)
                        {
                            string majorVersion = gameVersion.Substring(0, gameVersion.LastIndexOf('.'));
                            depFilesResponse = await cfApi.GetModFilesAsync(modId: dep.ModId, gameVersion: majorVersion, modLoaderType: cfLoaderType);
                        }
                        if (depFilesResponse?.Data == null || depFilesResponse.Data.Count == 0)
                        {
                            depFilesResponse = await cfApi.GetModFilesAsync(modId: dep.ModId, modLoaderType: cfLoaderType);
                        }

                        if (depFilesResponse?.Data != null && depFilesResponse.Data.Count > 0)
                        {
                            latestFile = depFilesResponse.Data
                                .Where(f => f.ReleaseType == FileReleaseType.Release || f.ReleaseType == FileReleaseType.Beta)
                                .OrderByDescending(f => f.FileDate)
                                .FirstOrDefault();
                        }
                        if (latestFile != null)
                        {
                            list.Add(new ModInfo
                            {
                                Name = depName,
                                ProjectId = dep.ModId.ToString(),
                                FileId = latestFile.Id.ToString(),
                                Loader = loader,
                                Version = gameVersion,
                                Url = latestFile.DownloadUrl ?? string.Empty,
                                LoaderType = loader,
                                Type = typeStr,
                                ImageURL = depIcon
                            });
                        }
                    }
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"CurseForge ModPack Error: {ex.Message}"); }
            return list;
        }
        #endregion
    }

    public class ModrinthVersionConverter : JsonConverter<ModVersionInfo>
    {
        public override ModVersionInfo? ReadJson(JsonReader reader, Type objectType, ModVersionInfo? existingValue, bool hasExistingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return null;
            JObject item = JObject.Load(reader);
            var versionInfo = new ModVersionInfo();
            serializer.Populate(item.CreateReader(), versionInfo);

            var files = item["files"] as JArray;
            if (files != null && files.Count > 0)
            {
                string? foundUrl = null;
                string? foundFileName = null;
                foreach (JObject file in files)
                {
                    string? url = file["url"]?.ToString();
                    if (string.IsNullOrEmpty(url)) continue;
                    string? filename = file["filename"]?.ToString();
                    bool isPrimary = file["primary"]?.Value<bool>() ?? false;
                    if (isPrimary)
                    {
                        foundUrl = url; foundFileName = filename; break;
                    }
                    if (foundUrl == null)
                    {
                        foundUrl = url; foundFileName = filename;
                    }
                }
                versionInfo.DownloadUrl = foundUrl ?? string.Empty;
                versionInfo.FileName = foundFileName ?? string.Empty;
            }

            if (string.IsNullOrEmpty(versionInfo.FileName) && !string.IsNullOrEmpty(versionInfo.DownloadUrl))
            {
                if (Uri.TryCreate(versionInfo.DownloadUrl, UriKind.Absolute, out Uri? uri))
                {
                    versionInfo.FileName = Path.GetFileName(uri.AbsolutePath);
                }
            }
            versionInfo.Site = "Modrinth";
            return versionInfo;
        }
        public override bool CanWrite => false;
        public override void WriteJson(JsonWriter writer, ModVersionInfo? value, JsonSerializer serializer) => throw new NotImplementedException();
    }
}
