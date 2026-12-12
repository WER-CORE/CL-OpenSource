using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CL.Core.Models;
using CL.Core.Services;
using CL.Core.Interfaces;
using Avalonia.Threading;
using CL_CLegendary_Launcher_.Avalonia.Services;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Controls;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Pages;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CmlLib.Core.Installer.Forge.Versions;
using CmlLib.Core.Installer.NeoForge;
using CmlLib.Core.ModLoaders.FabricMC;
using CmlLib.Core.ModLoaders.LiteLoader;
using CmlLib.Core.ModLoaders.QuiltMC;
using Optifine.Installer;
using CmlLib.Core;

namespace CL_CLegendary_Launcher_.Avalonia.ViewModels.Dialogs;

public partial class EditModpackDialogViewModel : ObservableObject, IDisposable
{
    private readonly IDialogService _dialogService;
    private readonly ModpackService _modpackService;
    private ModpackInfo _modpack = null!;
    private bool _isInitializing;
    private bool _isPopulatingJavaList;
    private bool _isUpdatingLoaderVersions;
    private int _loaderFetchGeneration;

    public Action? CloseAction { get; set; }

    [RelayCommand]
    private void CloseWindow() => CloseAction?.Invoke();

    [ObservableProperty]
    private int _selectedTabIndex = 0;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    public ObservableCollection<EditModpackItemViewModel> ItemsList { get; } = new();

    [ObservableProperty]
    private bool _isVanilla;

    [ObservableProperty] private string _minecraftVersion = string.Empty;
    [ObservableProperty] private string _loaderType = string.Empty;
    [ObservableProperty] private string _loaderVersion = string.Empty;
    [ObservableProperty] private bool _isConsoleLogOpened;
    [ObservableProperty] private int _ram;
    [ObservableProperty] private int _maxRam = 8192;
    [ObservableProperty] private string _javaPath = string.Empty;
    [ObservableProperty] private int _windowWidth = 800;
    [ObservableProperty] private int _windowHeight = 600;
    [ObservableProperty] private bool _enterInServer;
    [ObservableProperty] private string _serverIp = string.Empty;
    [ObservableProperty] private Bitmap? _modpackIcon;

    public ObservableCollection<string> AvailableLoaders { get; } = new()
    { "Vanilla", "Forge", "Fabric", BabricService.Name, "Quilt", "NeoForge", "Optifine", "LiteLoader" };

    public ObservableCollection<string> AvailableMcVersions { get; } = new();
    public ObservableCollection<string> AvailableLoaderVersions { get; } = new();
    public ObservableCollection<string> AvailableJavaPaths { get; } = new();

    [ObservableProperty] private string _dialogTitle = string.Empty;
    [ObservableProperty] private string _tabMods = string.Empty;
    [ObservableProperty] private string _tabResourcePacks = string.Empty;
    [ObservableProperty] private string _tabShaders = string.Empty;
    [ObservableProperty] private string _tabMaps = string.Empty;
    [ObservableProperty] private string _tabOptions = string.Empty;
    [ObservableProperty] private string _searchPlaceholder = string.Empty;
    [ObservableProperty] private string _downloadBtnText = string.Empty;
    [ObservableProperty] private string _addFileBtnText = string.Empty;

    [ObservableProperty] private string _versionSectionTitle = string.Empty;
    [ObservableProperty] private string _mcVersionTitle = string.Empty;
    [ObservableProperty] private string _loaderTypeTitle = string.Empty;
    [ObservableProperty] private string _loaderVersionTitle = string.Empty;
    [ObservableProperty] private string _systemSectionTitle = string.Empty;
    [ObservableProperty] private string _logsTitle = string.Empty;
    [ObservableProperty] private string _ramTitle = string.Empty;
    [ObservableProperty] private string _javaPathTitle = string.Empty;
    [ObservableProperty] private string _javaPathDesc = string.Empty;
    [ObservableProperty] private string _gameSectionTitle = string.Empty;
    [ObservableProperty] private string _windowSizeTitle = string.Empty;
    [ObservableProperty] private string _autoJoinTitle = string.Empty;
    [ObservableProperty] private string _serverIpPlaceholder = string.Empty;
    [ObservableProperty] private string _resetOptionsTitle = string.Empty;
    [ObservableProperty] private string _resetOptionsDesc = string.Empty;
    [ObservableProperty] private string _resetBtnText = string.Empty;
    [ObservableProperty] private string _repairTitle = string.Empty;
    [ObservableProperty] private string _repairDesc = string.Empty;
    [ObservableProperty] private string _repairBtnText = string.Empty;
    [ObservableProperty] private string _customizationSectionTitle = string.Empty;
    [ObservableProperty] private string _modpackIconTitle = string.Empty;
    [ObservableProperty] private string _changeIconBtnText = string.Empty;
    [ObservableProperty] private string _browseBtnText = string.Empty;
    [ObservableProperty] private string _javaPlaceholderText = string.Empty;
    [ObservableProperty] private string _resetJavaTooltip = string.Empty;

    public EditModpackDialogViewModel(IDialogService dialogService, ModpackService modpackService)
    {
        _dialogService = dialogService;
        _modpackService = modpackService;
        ApplyLocalization();
        SettingsPageViewModel.LanguageConfigurationChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged() => Dispatcher.UIThread.Post(ApplyLocalization);

    public void ApplyLocalization()
    {
        DialogTitle = LocalizationManager.GetString("Modpacks.ModpackEditTitle", "Налаштування збірки");
        TabMods = LocalizationManager.GetString("Modpacks.ModpackEditMods", "Моди");
        TabResourcePacks = LocalizationManager.GetString("Modpacks.ModpackEditResourcePacks", "Ресурспаки");
        TabShaders = LocalizationManager.GetString("Modpacks.ModpackEditShaders", "Шейдери");
        TabMaps = LocalizationManager.GetString("Modpacks.ModpackEditMaps", "Світи");
        TabOptions = LocalizationManager.GetString("Modpacks.ModpackEditOptions", "Опції");
        SearchPlaceholder = LocalizationManager.GetString("Modpacks.ModSearchPlaceholder", "Пошук файлів...");
        DownloadBtnText = LocalizationManager.GetString("Modpacks.ModpackDownloadBtn", "Завантажити");
        AddFileBtnText = LocalizationManager.GetString("Modpacks.ModpackAddFileBtn", "Додати файл");

        VersionSectionTitle = LocalizationManager.GetString("Modpacks.ModpackVersionTitle", "Версія");
        McVersionTitle = LocalizationManager.GetString("Modpacks.ModpackMcVersion", "Версія Minecraft");
        LoaderTypeTitle = LocalizationManager.GetString("Modpacks.ModpackLoaderType", "Тип Ядра");
        LoaderVersionTitle = LocalizationManager.GetString("Modpacks.ModpackLoaderVersion", "Версія Ядра");
        SystemSectionTitle = LocalizationManager.GetString("Modpacks.ModpackSystemTitle", "Система");
        LogsTitle = LocalizationManager.GetString("Modpacks.ModpackLogs", "Консоль розробника (Logs)");
        RamTitle = LocalizationManager.GetString("Modpacks.ModpackRam", "Оперативна пам’ять");
        JavaPathTitle = LocalizationManager.GetString("Modpacks.ModpackJavaPath", "Кастомний шлях до Java");
        JavaPathDesc = LocalizationManager.GetString("Modpacks.ModpackJavaPathDesc", "Залиште пустим для авто-пошуку");
        GameSectionTitle = LocalizationManager.GetString("Modpacks.ModpackGameTitle", "Гра");
        WindowSizeTitle = LocalizationManager.GetString("Modpacks.ModpackWindowSize", "Розмір вікна");
        AutoJoinTitle = LocalizationManager.GetString("Modpacks.ModpackAutoJoin", "Авто-вхід на сервер");
        ServerIpPlaceholder = LocalizationManager.GetString("Modpacks.ModpackServerIp", "IP Сервера");
        ResetOptionsTitle = LocalizationManager.GetString("Modpacks.ModpackResetOptionsTitle", "Скинути налаштування гри");
        ResetOptionsDesc = LocalizationManager.GetString("Modpacks.ModpackResetOptionsDesc", "Видаляє options.txt (допомагає, якщо крашиться гра)");
        ResetBtnText = LocalizationManager.GetString("Modpacks.ModpackResetBtn", "Скинути");
        RepairTitle = LocalizationManager.GetString("Modpacks.RepairModpackTitle", "Відновити збірку");
        RepairDesc = LocalizationManager.GetString("Modpacks.RepairModpackDesc", "Завантажує відсутні моди з маніфесту");
        RepairBtnText = LocalizationManager.GetString("Modpacks.RepairModpackBtn", "Відновити");
        CustomizationSectionTitle = LocalizationManager.GetString("Modpacks.ModpackCustomizationTitle", "Кастомізація");
        ModpackIconTitle = LocalizationManager.GetString("Modpacks.ModpackIcon", "Іконка збірки");
        ChangeIconBtnText = LocalizationManager.GetString("Modpacks.ModpackChangeBtn", "Змінити...");
        BrowseBtnText = LocalizationManager.GetString("Modpacks.ModpackBrowseJavaBtn", LocalizationManager.GetString("Modpacks.ModpackBrowseBtn", "Огляд"));
        JavaPlaceholderText = LocalizationManager.GetString("Modpacks.JavaAutoPlaceholder", "Автоматичний пошук Java (за замовчуванням)");
        ResetJavaTooltip = LocalizationManager.GetString("Modpacks.ResetJavaTooltip", "Скинути до авто-пошуку");
    }

    public async Task InitializeAsync(ModpackInfo modpack)
    {
        string targetMcVersion;
        string targetLoaderVersion;
        string targetJavaPath;

        _isInitializing = true;
        try
        {
            _modpack = modpack;
            targetMcVersion = modpack.MinecraftVersion ?? "";
            var targetLoaderType = modpack.LoaderType ?? "Vanilla";
            targetLoaderVersion = modpack.LoaderVersion ?? "";
            targetJavaPath = modpack.JavaPath ?? "";

            AvailableMcVersions.Clear();
            if (!string.IsNullOrWhiteSpace(targetMcVersion))
            {
                AvailableMcVersions.Add(targetMcVersion);
            }
            MinecraftVersion = targetMcVersion;

            LoaderType = targetLoaderType;

            AvailableLoaderVersions.Clear();
            if (!string.IsNullOrWhiteSpace(targetLoaderVersion))
            {
                AvailableLoaderVersions.Add(targetLoaderVersion);
            }
            LoaderVersion = targetLoaderVersion;

            IsConsoleLogOpened = modpack.IsConsoleLogOpened;
            Ram = modpack.OPack > 0 ? modpack.OPack : 2048;
            MaxRam = 16384;

            AvailableJavaPaths.Clear();
            if (!string.IsNullOrWhiteSpace(targetJavaPath))
            {
                AvailableJavaPaths.Add(targetJavaPath);
            }
            JavaPath = targetJavaPath;

            WindowWidth = modpack.Wdith > 0 ? modpack.Wdith : 800;
            WindowHeight = modpack.Height > 0 ? modpack.Height : 600;
            EnterInServer = modpack.EnterInServer;
            ServerIp = modpack.ServerIP ?? "";

            CheckIsVanilla();
            LoadIcon();
        }
        finally
        {
            _isInitializing = false;
        }

        try
        {
            var path = new MinecraftPath(SettingsManager.Default.PathLacunher);
            var launcher = new MinecraftLauncher(path);
            if (!SettingsManager.Default.OfflineModLauncher)
            {
                try
                {
                    var allVersions = await launcher.GetAllVersionsAsync();
                    foreach (var v in allVersions.Where(v => v.Type == "release").Select(v => v.Name))
                    {
                        if (!AvailableMcVersions.Contains(v))
                            AvailableMcVersions.Add(v);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Minecraft catalog: {ex.Message}");
                }
            }
            if (BabricService.IsLoader(LoaderType))
                UpdateMinecraftVersionFilter();
        }
        catch { }

        try
        {
            var javas = await Task.Run(() => JavaLocator.FindInstalled(SettingsManager.Default.PathLacunher));
            StringComparison pathComparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            _isPopulatingJavaList = true;
            try
            {
                string currentSavedJava = _modpack?.JavaPath ?? targetJavaPath;
                foreach (var j in javas)
                {
                    if (!AvailableJavaPaths.Any(existing => string.Equals(existing, j, pathComparison)))
                    {
                        AvailableJavaPaths.Add(j);
                    }
                }

                if (!string.IsNullOrWhiteSpace(currentSavedJava))
                {
                    string? matched = AvailableJavaPaths.FirstOrDefault(p => string.Equals(p, currentSavedJava, pathComparison));
                    if (matched == null)
                    {
                        AvailableJavaPaths.Add(currentSavedJava);
                        matched = currentSavedJava;
                    }
                    JavaPath = matched;
                }
            }
            finally
            {
                _isPopulatingJavaList = false;
            }
        }
        catch { }

        if (!IsVanilla)
        {
            await LoadLoaderVersionsAsync(targetLoaderVersion, suppressSave: true, preserveCurrentIfMissing: true);
            await RefreshListAsync();
        }
    }

    private void CheckIsVanilla()
    {
        IsVanilla = string.Equals(LoaderType, "Vanilla", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(LoaderType, "Vanila", StringComparison.OrdinalIgnoreCase);
    }

    private void LoadIcon()
    {
        if (!string.IsNullOrEmpty(_modpack.UrlImage) && File.Exists(_modpack.UrlImage))
        {
            try
            {
                using var fs = File.OpenRead(_modpack.UrlImage);
                ModpackIcon = new Bitmap(fs);
            }
            catch { }
        }
    }

    [RelayCommand]
    private async Task DownloadModAsync()
    {
        AvaloniaSoundService.Click();
        if (global::Avalonia.Application.Current is not App app ||
            app.ApplicationLifetime is not global::Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop ||
            app.ServiceProvider == null)
        {
            return;
        }

        var dialog = new Views.Dialogs.DownloadEditPackDialog();
        var vm = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<DownloadEditPackViewModel>(app.ServiceProvider);

        vm.Initialize(_modpack, (byte)SelectedTabIndex);
        vm.CloseAction = () => dialog.Close();
        dialog.DataContext = vm;

        global::Avalonia.Controls.Window? owner = null;
        foreach (global::Avalonia.Controls.Window w in desktop.Windows)
        {
            if (w is Views.Dialogs.EditModpackDialog && w.IsVisible)
            {
                owner = w;
            }
        }
        owner ??= desktop.MainWindow;

        await dialog.ShowDialog(owner!);

        await RefreshListAsync();
    }

    [RelayCommand]
    private async Task SwitchTab(string indexStr)
    {
        int index = int.Parse(indexStr);

        if (IsVanilla && (index == 0 || index == 2))
        {
            _dialogService.ShowMessage(
                LocalizationManager.GetString("Modpacks.VanillaNoMods", "Ванільна версія не підтримує моди/шейдери."),
                "Увага");
            return;
        }

        SelectedTabIndex = index;
        if (index < 4)
            await RefreshListAsync();
    }

    partial void OnSearchQueryChanged(string value)
    {
        _ = RefreshListAsync();
    }

    private string GetModsBasePath() => ModpackService.GetModpackGameDirectory(_modpack.Path);

    private async Task RefreshListAsync()
    {
        ItemsList.Clear();
        string folder = SelectedTabIndex switch
        {
            0 => "mods",
            1 => ModpackService.GetResourcePacksFolder(LoaderType),
            2 => "shaderpacks",
            3 => "saves",
            _ => "mods"
        };

        string baseModsPath = GetModsBasePath();
        string dir = Path.Combine(baseModsPath, folder);
        if (!Directory.Exists(dir)) return;

        string[] patterns = SelectedTabIndex switch
        {
            0 => new[] { "*.jar", "*.jar.disabled", "*.litemod", "*.litemod.disabled" },
            1 => new[] { "*.zip", "*.zip.disabled" },
            2 => new[] { "*.zip", "*.rar", "*.zip.disabled", "*.rar.disabled" },
            3 => new[] { "*.zip" },
            _ => new[] { "*.*" }
        };

        int tabIndex = SelectedTabIndex;

        string[] files = await Task.Run(() =>
        {
            if (tabIndex == 3)
            {
                var dirs = Directory.GetDirectories(dir);
                var zips = Directory.GetFiles(dir, "*.zip");
                return dirs.Concat(zips).ToArray();
            }
            else
            {
                return patterns.SelectMany(p => Directory.GetFiles(dir, p)).ToArray();
            }
        });

        var q = SearchQuery.ToLower();
        foreach (var file in files)
        {
            string name = Path.GetFileName(file);
            if (!string.IsNullOrEmpty(q) && !name.ToLower().Contains(q)) continue;

            bool isEnabled = !name.EndsWith(".disabled");
            var item = new EditModpackItemViewModel(OnItemToggled, OnItemDeleted)
            {
                Name = name.Replace(".disabled", ""),
                Description = isEnabled ? LocalizationManager.GetString("Modpacks.ModStateActive", "Активний")
                                        : LocalizationManager.GetString("Modpacks.ModStateDisabled", "Вимкнено"),
                FilePath = file,
                IsEnabled = isEnabled
            };
            ItemsList.Add(item);

            _ = Task.Run(async () =>
            {
                var meta = await ModMetadataReader.ReadMetadataAsync(file);
                if (meta != null)
                {
                    global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (!string.IsNullOrEmpty(meta.Name)) item.Name = meta.Name;
                        if (!string.IsNullOrEmpty(meta.Description)) item.Description = meta.Description;
                        if (meta.IconBytes != null)
                        {
                            try
                            {
                                using var ms = new System.IO.MemoryStream(meta.IconBytes);
                                item.Icon = new Bitmap(ms);
                            }
                            catch { }
                        }
                    });
                }
            });
        }
    }

    private void OnItemToggled(EditModpackItemViewModel item)
    {
        try
        {
            string oldPath = item.FilePath;
            string newPath;
            if (item.IsEnabled)
            {
                newPath = oldPath.EndsWith(".disabled") ? oldPath.Substring(0, oldPath.Length - 9) : oldPath;
                item.Description = LocalizationManager.GetString("Modpacks.ModStateActive", "Активний");
            }
            else
            {
                newPath = oldPath.EndsWith(".disabled") ? oldPath : oldPath + ".disabled";
                item.Description = LocalizationManager.GetString("Modpacks.ModStateDisabled", "Вимкнено");
            }

            if (oldPath != newPath && File.Exists(oldPath))
            {
                File.Move(oldPath, newPath);
                item.FilePath = newPath;
            }
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage(ex.Message, "Помилка");
        }
    }

    private void OnItemDeleted(EditModpackItemViewModel item)
    {
        try
        {
            if (File.Exists(item.FilePath)) File.Delete(item.FilePath);
            else if (Directory.Exists(item.FilePath)) Directory.Delete(item.FilePath, true);
            ItemsList.Remove(item);
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage(ex.Message, "Помилка");
        }
    }

    private InstalledModpack BuildFallbackModpack() => new()
    {
        Name = _modpack.Name,
        TypeSite = _modpack.TypeSite,
        MinecraftVersion = _modpack.MinecraftVersion,
        LoaderVersion = _modpack.LoaderVersion,
        LoaderType = _modpack.LoaderType,
        Path = _modpack.Path,
        PathJson = _modpack.PathJson,
        UrlImage = _modpack.UrlImage,
        IsConsoleLogOpened = _modpack.IsConsoleLogOpened,
        OPack = _modpack.OPack,
        Wdith = _modpack.Wdith,
        Height = _modpack.Height,
        EnterInServer = _modpack.EnterInServer,
        ServerIP = _modpack.ServerIP,
        JavaPath = _modpack.JavaPath
    };

    private void SaveProperty(string propName, object value, bool bypassInitializing = false)
    {
        if ((!bypassInitializing && _isInitializing) || _modpack == null) return;
        try
        {
            if (!ModpackService.UpdateModpackProperty(_modpack.Name, propName, value, BuildFallbackModpack())) return;

            var localProp = typeof(ModpackInfo).GetProperty(propName);
            localProp?.SetValue(_modpack, Convert.ChangeType(value, localProp.PropertyType));
        }
        catch { }
    }

    private List<string>? _nonBabricMinecraftVersions;

    private void UpdateMinecraftVersionFilter()
    {
        if (BabricService.IsLoader(LoaderType))
        {
            _nonBabricMinecraftVersions ??= AvailableMcVersions.ToList();
            AvailableMcVersions.Clear();
            AvailableMcVersions.Add(BabricService.MinecraftVersion);
            MinecraftVersion = BabricService.MinecraftVersion;
        }
        else if (_nonBabricMinecraftVersions != null)
        {
            var versions = _nonBabricMinecraftVersions;
            _nonBabricMinecraftVersions = null;
            AvailableMcVersions.Clear();
            foreach (string version in versions)
                AvailableMcVersions.Add(version);
            MinecraftVersion = versions.FirstOrDefault(version => !BabricService.SupportsMinecraft(version))
                ?? versions.FirstOrDefault() ?? BabricService.MinecraftVersion;
            if (!AvailableMcVersions.Contains(MinecraftVersion))
                AvailableMcVersions.Add(MinecraftVersion);
        }
    }

    private void SaveLoader(string loaderType, string loaderVersion)
    {
        if (_isInitializing || _modpack == null) return;
        try
        {
            if (!ModpackService.UpdateModpackLoader(_modpack.Name, loaderType, loaderVersion, BuildFallbackModpack())) return;

            _modpack.LoaderType = loaderType;
            _modpack.LoaderVersion = IsVanilla ? string.Empty : (loaderVersion ?? string.Empty);
        }
        catch { }
    }

    partial void OnMinecraftVersionChanged(string value)
    {
        if (_isInitializing || string.IsNullOrEmpty(value)) return;
        SaveProperty(nameof(InstalledModpack.MinecraftVersion), value);
        if (!IsVanilla) _ = LoadLoaderVersionsAsync(preferredVersion: null, suppressSave: false, preserveCurrentIfMissing: false);
    }

    partial void OnLoaderTypeChanged(string? oldValue, string newValue)
    {
        if (_isInitializing || string.IsNullOrWhiteSpace(newValue)) return;

        CheckIsVanilla();

        bool involvesBabric = BabricService.IsLoader(oldValue) || BabricService.IsLoader(newValue);
        string previousMcVersion = MinecraftVersion;
        if (involvesBabric)
        {
            _isInitializing = true;
            try
            {
                UpdateMinecraftVersionFilter();
            }
            finally
            {
                _isInitializing = false;
            }

            if (previousMcVersion != MinecraftVersion)
            {
                SaveProperty(nameof(InstalledModpack.MinecraftVersion), MinecraftVersion);
            }
        }

        string initialLoaderVersion = BabricService.IsLoader(newValue) ? "Auto" : string.Empty;
        _isUpdatingLoaderVersions = true;
        try
        {
            AvailableLoaderVersions.Clear();
            LoaderVersion = initialLoaderVersion;
        }
        finally
        {
            _isUpdatingLoaderVersions = false;
        }

        SaveLoader(newValue, initialLoaderVersion);

        if (IsVanilla)
        {
            _loaderFetchGeneration++;
            return;
        }

        _ = LoadLoaderVersionsAsync(preferredVersion: null, suppressSave: false, preserveCurrentIfMissing: false);
    }

    partial void OnLoaderVersionChanged(string value)
    {
        if (_isInitializing || _isUpdatingLoaderVersions || string.IsNullOrEmpty(value)) return;
        SaveLoader(LoaderType, value);
    }

    partial void OnIsConsoleLogOpenedChanged(bool value)
    {
        if (_isInitializing) return;
        SaveProperty(nameof(InstalledModpack.IsConsoleLogOpened), value);
    }

    partial void OnRamChanged(int value)
    {
        if (_isInitializing) return;
        SaveProperty(nameof(InstalledModpack.OPack), value);
    }

    partial void OnJavaPathChanged(string value)
    {
        if (_isInitializing || _isPopulatingJavaList) return;
        SaveProperty(nameof(InstalledModpack.JavaPath), value ?? string.Empty);
    }

    partial void OnWindowWidthChanged(int value)
    {
        if (_isInitializing) return;
        SaveProperty(nameof(InstalledModpack.Wdith), value);
    }

    partial void OnWindowHeightChanged(int value)
    {
        if (_isInitializing) return;
        SaveProperty(nameof(InstalledModpack.Height), value);
    }

    partial void OnEnterInServerChanged(bool value)
    {
        if (_isInitializing) return;
        SaveProperty(nameof(InstalledModpack.EnterInServer), value);
    }

    partial void OnServerIpChanged(string value)
    {
        if (_isInitializing) return;
        SaveProperty(nameof(InstalledModpack.ServerIP), value ?? string.Empty);
    }

    private async Task LoadLoaderVersionsAsync(
        string? preferredVersion = null,
        bool suppressSave = false,
        bool preserveCurrentIfMissing = false)
    {
        int generation = ++_loaderFetchGeneration;
        string requestedLoader = LoaderType;
        string mcVersion = MinecraftVersion;
        if (string.IsNullOrEmpty(mcVersion) || IsVanilla) return;

        try
        {
            var versions = await Task.Run(async () =>
            {
                var list = new List<string>();
                try
                {
                    if (BabricService.IsLoader(requestedLoader))
                    {
                        list.Add("Auto");
                        if (!SettingsManager.Default.OfflineModLauncher)
                            list.AddRange(await new BabricService().GetLoaderVersionsAsync(mcVersion));
                    }
                    else if (requestedLoader == "Forge")
                    {
                        var fv = await new ForgeVersionLoader(WebHelper.Client).GetForgeVersions(mcVersion);
                        list = fv.Select(x => x.ForgeVersionName).ToList();
                    }
                    else if (requestedLoader == "Fabric")
                    {
                        var fv = await new FabricInstaller(WebHelper.Client).GetLoaders(mcVersion);
                        list = fv.Select(x => x.Version).OfType<string>().ToList();
                    }
                    else if (requestedLoader == "Quilt")
                    {
                        var qv = await new QuiltInstaller(WebHelper.Client).GetLoaders(mcVersion);
                        list = qv.Select(x => x.Version).OfType<string>().ToList();
                    }
                    else if (requestedLoader == "NeoForge")
                    {
                        var path = new MinecraftPath(SettingsManager.Default.PathLacunher);
                        var nf = await new NoAdNeoForgeInstaller(new MinecraftLauncher(path)).GetNeoForgeVersions(mcVersion);
                        list = nf.Select(x => x.VersionName).OfType<string>().ToList();
                    }
                    else if (requestedLoader == "LiteLoader")
                    {
                        var ll = await new LiteLoaderInstaller(WebHelper.Client).GetAllLiteLoaders();
                        list = ll.Where(l => l.BaseVersion == mcVersion).Select(l => l.Version).OfType<string>().ToList();
                    }
                    else if (requestedLoader == "Optifine")
                    {
                        var opt = await new OptifineInstaller(WebHelper.Client).GetOptifineVersionsAsync();
                        list = opt.Where(v => v.MinecraftVersion == mcVersion).Select(v => v.Version).ToList();
                    }
                }
                catch { }
                return list;
            });

            if (generation != _loaderFetchGeneration ||
                !string.Equals(LoaderType, requestedLoader, StringComparison.OrdinalIgnoreCase) ||
                IsVanilla)
            {
                return;
            }

            string selectedVersion = ModpackService.ResolveLoaderVersionSelection(
                requestedLoader,
                versions,
                preferredVersion,
                preserveCurrentIfMissing);

            _isUpdatingLoaderVersions = true;
            try
            {
                AvailableLoaderVersions.Clear();
                if (preserveCurrentIfMissing &&
                    !string.IsNullOrWhiteSpace(preferredVersion) &&
                    !versions.Contains(preferredVersion, StringComparer.OrdinalIgnoreCase))
                {
                    AvailableLoaderVersions.Add(preferredVersion);
                }

                foreach (var v in versions)
                {
                    if (!AvailableLoaderVersions.Contains(v))
                        AvailableLoaderVersions.Add(v);
                }

                LoaderVersion = selectedVersion;
            }
            finally
            {
                _isUpdatingLoaderVersions = false;
            }

            if (!suppressSave)
            {
                SaveLoader(requestedLoader, selectedVersion);
            }
        }
        catch { }
    }

    [RelayCommand]
    private void ResetOptions()
    {
        string optPath = Path.Combine(GetModsBasePath(), "options.txt");

        if (File.Exists(optPath))
        {
            File.Delete(optPath);
            _dialogService.ShowMessage("Налаштування успішно скинуто!", "Успіх");
        }
        else
        {
            _dialogService.ShowMessage("Файл options.txt не знайдено.", "Інформація");
        }
    }

    [RelayCommand]
    private void RepairModpack()
    {
        string gameDir = GetModsBasePath();
        string[] paths = {
            Path.Combine(_modpack.Path, ".mods_installed"),
            Path.Combine(gameDir, ".mods_installed"),
            Path.Combine(_modpack.Path, "override", ".mods_installed"),
            Path.Combine(_modpack.Path, "overrides", ".mods_installed")
        };
        foreach (var p in paths.Distinct()) { if (File.Exists(p)) File.Delete(p); }
        _dialogService.ShowMessage("Збірку буде перевірено та відновлено при наступному запуску!", "Успіх");
    }

    [RelayCommand]
    private async Task ChangeIcon()
    {
        var filters = new[]
        {
            new AppFileTypeFilter("Images", new[] { "*.png", "*.jpg", "*.jpeg" })
        };
        string? sourcePath = await AppFileDialogService.Current.PickFileAsync(null, "Оберіть іконку", filters);
        if (string.IsNullOrWhiteSpace(sourcePath)) return;

        if (!File.Exists(sourcePath))
        {
            _dialogService.ShowMessage(
                LocalizationManager.GetString("Dialogs.InvalidLocalPath", "Не вдалося отримати локальний шлях до вибраного файлу."),
                LocalizationManager.GetString("Dialogs.Error", "Помилка"),
                MascotEmotion.Sad);
            return;
        }

        string targetPath = Path.Combine(_modpack.Path, "icon.png");
        File.Copy(sourcePath, targetPath, true);
        SaveProperty("UrlImage", targetPath, bypassInitializing: true);

        AvaloniaImageHelper.ClearCache();

        LoadIcon();
    }

    [RelayCommand]
    private void ClearJava()
    {
        JavaPath = string.Empty;
    }

    [RelayCommand]
    private async Task BrowseJavaAsync()
    {
        string? path = await AppFileDialogService.Current.PickFileAsync(
            null,
            LocalizationManager.GetString("Modpacks.SelectJavaTitle", "Оберіть виконуваний файл Java (javaw.exe або java)"));

        if (!string.IsNullOrWhiteSpace(path))
        {
            if (!AvailableJavaPaths.Contains(path))
            {
                AvailableJavaPaths.Add(path);
            }
            JavaPath = path;
        }
    }

    [RelayCommand]
    private async Task AddFile()
    {
        var files = await AppFileDialogService.Current.PickFilesAsync(
            null,
            LocalizationManager.GetString("Modpacks.ModpackAddFileBtn", "Додати файли"),
            allowMultiple: true);

        if (files.Count > 0)
        {
            string folder = SelectedTabIndex switch { 0 => "mods", 1 => ModpackService.GetResourcePacksFolder(LoaderType), 2 => "shaderpacks", 3 => "saves", _ => "mods" };

            string baseModsPath = GetModsBasePath();
            string targetDir = Path.Combine(baseModsPath, folder);
            Directory.CreateDirectory(targetDir);

            foreach (string sourcePath in files)
            {
                if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                    continue;

                string fileName = Path.GetFileName(sourcePath);
                string targetFile = Path.Combine(targetDir, fileName);
                File.Copy(sourcePath, targetFile, true);
                if (SelectedTabIndex == 3 && fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    CL.Core.Helpers.ZipHelper.ExtractMap(targetFile, targetDir);
            }
            await RefreshListAsync();
        }
    }

    public void Dispose()
    {
        SettingsPageViewModel.LanguageConfigurationChanged -= OnLanguageChanged;
        CloseAction = null;
        ModpackIcon = null;
        ItemsList.Clear();
    }
}
