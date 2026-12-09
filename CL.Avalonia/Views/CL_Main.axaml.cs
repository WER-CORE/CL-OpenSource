using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CL.Core.Models;
using CL.Core.Services;
using CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;
using CL_CLegendary_Launcher_.Avalonia.Services;
using CL_CLegendary_Launcher_.Avalonia.ViewModels;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Pages;
using CL_CLegendary_Launcher_.Avalonia.Views.Pages;

namespace CL_CLegendary_Launcher_.Avalonia.Views;

public partial class CL_Main : Window
{
    public LauncherNavigationService NavigationService { get; }
    public TutorialTourManager TourManager => _tourManager;
    private CL_MainViewModel? _boundVm;
    private readonly AvaloniaThemeService? _themeService;
    private readonly TutorialOverlayService _tutorialService;
    private readonly TutorialTourManager _tourManager;
    private readonly FirstRunCoordinator _firstRunCoordinator = new();
    private Control? _activeTabBorder;
    private bool _isProfilesLoaded;
    private DateTime _lastAccountToggleTime = DateTime.MinValue;
    private bool _isAccountMenuAnimating;
    private GamepadNavigationRouter? _gamepadRouter;
    private FocusScopeTrap? _focusScopeTrap;

    public CL_Main()
    {
        InitializeComponent();

        var sp = (Application.Current as App)?.ServiceProvider;
        _themeService = sp?.GetService(typeof(AvaloniaThemeService)) as AvaloniaThemeService;
        _gamepadRouter = sp?.GetService(typeof(GamepadNavigationRouter)) as GamepadNavigationRouter;
        _focusScopeTrap = sp?.GetService(typeof(FocusScopeTrap)) as FocusScopeTrap;

        if (DataContext is not CL_MainViewModel)
        {
            DataContext = sp?.GetService(typeof(CL_MainViewModel)) as CL_MainViewModel ?? new CL_MainViewModel();
        }

        NavigationService = new LauncherNavigationService(this);
        _tutorialService = new TutorialOverlayService(
            TutorialOverlay,
            TutorialOverlayPath,
            TutorialMessageParams,
            TutorialTitleText,
            TutorialBodyText,
            TutorialStepCounter,
            TutorialTourButtonsPanel,
            TutorialBackBtn,
            TutorialNextBtn,
            TutorialFinishBtn,
            TutorialSkipBtn,
            Loc_BtnUnderstood,
            onShown: () =>
            {
                _focusScopeTrap?.PushScope(TutorialOverlay, onBack: () => CloseTutorial_Click(null, new RoutedEventArgs()));
                Dispatcher.UIThread.Post(() => _gamepadRouter?.FocusFirstInScope(TutorialOverlay, this), DispatcherPriority.Loaded);
            },
            onClosed: () => _focusScopeTrap?.PopScope(TutorialOverlay)
        );
        _tourManager = new TutorialTourManager(this, _tutorialService);

        if (_themeService != null)
        {
            _themeService.BackgroundBitmapChanged += OnBackgroundBitmapChanged;
            _themeService.InitializeSavedTheme();
            if (Bg != null)
            {
                Bg.Source = _themeService.CurrentBackgroundBitmap;
                Bg.IsVisible = _themeService.CurrentBackgroundBitmap != null;
            }
        }

        SettingsPageViewModel.ModulesConfigurationChanged += OnModulesConfigurationChanged;
        SettingsPageViewModel.UiScaleConfigurationChanged += OnUiScaleConfigurationChanged;
        SettingsPageViewModel.LanguageConfigurationChanged += OnLanguageChanged;
        ModpacksPageViewModel.ExportProgressChanged += OnExportProgressChanged;

        if (TopMenuStackPanel != null)
        {
            TopMenuStackPanel.SizeChanged += TopMenuStackPanel_SizeChanged;
        }

        Opened += (_, _) =>
        {
            _activeTabBorder = PlayBtnBorder;
            ApplyModulesVisibility();
            ApplyLocalization();
            ApplyCurrentUiScale();
            UpdateNativeTransparencyBackdrop();
            SizeChanged += (_, _) =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    RootLayoutTransform?.InvalidateMeasure();
                    MainRootBorder?.InvalidateArrange();
                    PageHost?.InvalidateMeasure();
                    PageHost?.InvalidateArrange();
                    InvalidateVisual();
                }, DispatcherPriority.Loaded);
            };

            if (_themeService != null)
            {
                _themeService.GlassEffectChanged += OnGlassEffectChanged;
                _themeService.ThemeChanged += OnThemeConfigChanged;
            }

            Dispatcher.UIThread.Post(() => MoveSlider(PlayBtnBorder, animate: false), DispatcherPriority.Loaded);
            NavigationService.NavigateToHome();
            if (!_isProfilesLoaded)
            {
                _ = RefreshProfilesUIAsync(selectSavedProfile: true);
            }

            _ = _firstRunCoordinator.RunAsync(this);
            if (_gamepadRouter != null)
            {
                _gamepadRouter.TabNavigationRequested -= OnGamepadTabNavigationRequested;
                _gamepadRouter.TabNavigationRequested += OnGamepadTabNavigationRequested;
                _gamepadRouter.UnscopedBackRequested -= OnGamepadUnscopedBackRequested;
                _gamepadRouter.UnscopedBackRequested += OnGamepadUnscopedBackRequested;
            }
            if ((Application.Current as App)?.ServiceProvider?.GetService(typeof(GamepadInputService)) is GamepadInputService gamepadService)
            {
                gamepadService.GamepadConnected -= OnGamepadConnected;
                gamepadService.GamepadConnected += OnGamepadConnected;
                gamepadService.GamepadEmulationHintRequested -= OnGamepadEmulationHintRequested;
                gamepadService.GamepadEmulationHintRequested += OnGamepadEmulationHintRequested;
                gamepadService.Start();
                if (gamepadService.ActiveDevice is { } initialDevice)
                {
                    Dispatcher.UIThread.Post(() => OnGamepadConnected(initialDevice), DispatcherPriority.Background);
                }
            }
        };

        Closed += (_, _) =>
        {
            if ((Application.Current as App)?.ServiceProvider?.GetService(typeof(GamepadInputService)) is GamepadInputService gamepadService)
            {
                gamepadService.GamepadConnected -= OnGamepadConnected;
                gamepadService.GamepadEmulationHintRequested -= OnGamepadEmulationHintRequested;
            }
            if (_gamepadRouter != null)
            {
                _gamepadRouter.TabNavigationRequested -= OnGamepadTabNavigationRequested;
                _gamepadRouter.UnscopedBackRequested -= OnGamepadUnscopedBackRequested;
            }
            _focusScopeTrap?.Clear();
            (Application.Current as App)?.ShutdownGamepadService();
            if (TopMenuStackPanel != null)
                TopMenuStackPanel.SizeChanged -= TopMenuStackPanel_SizeChanged;

            if (_themeService != null)
            {
                _themeService.BackgroundBitmapChanged -= OnBackgroundBitmapChanged;
                _themeService.GlassEffectChanged -= OnGlassEffectChanged;
                _themeService.ThemeChanged -= OnThemeConfigChanged;
            }

            SettingsPageViewModel.ModulesConfigurationChanged -= OnModulesConfigurationChanged;
            SettingsPageViewModel.UiScaleConfigurationChanged -= OnUiScaleConfigurationChanged;
            SettingsPageViewModel.LanguageConfigurationChanged -= OnLanguageChanged;
            ModpacksPageViewModel.ExportProgressChanged -= OnExportProgressChanged;
            DiscordController.Deinitialize();
        };
    }

    public void CancelExportBtn_Click(object? sender, RoutedEventArgs e)
    {
        AvaloniaSoundService.Click();
        ModpacksPageViewModel.CancelActiveExport();
    }

    private void OnExportProgressChanged(bool isVisible, string text, double pct)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (ExportProgressOverlay != null)
            {
                ExportProgressOverlay.IsVisible = isVisible;
            }
            if (ExportProgressText != null && !string.IsNullOrEmpty(text))
            {
                ExportProgressText.Text = text;
            }
            if (ExportProgressBar != null)
            {
                ExportProgressBar.Value = pct;
            }
        });
    }

    private void OnBackgroundBitmapChanged(Bitmap? newBitmap)
    {
        if (Bg != null)
        {
            Bg.Source = newBitmap;
            Bg.IsVisible = newBitmap != null;
        }
        UpdateNativeTransparencyBackdrop();
    }

    private void OnModulesConfigurationChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            ApplyModulesVisibility();
            NavigationService.UnloadDisabledModules();
        });
    }

    private void OnUiScaleConfigurationChanged(double newScale)
    {
        Dispatcher.UIThread.Post(ApplyCurrentUiScale);
    }

    private void OnLanguageChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            ApplyLocalization();
            Dispatcher.UIThread.Post(() => MoveSlider(_activeTabBorder ?? PlayBtnBorder, animate: false), DispatcherPriority.Loaded);
        });
    }

    public void ApplyModulesVisibility()
    {
        var s = SettingsManager.Default;

        if (ModpacksBtnBorder != null) ModpacksBtnBorder.IsVisible = s.EnableModpacks;
        if (ModsBtnBorder != null) ModsBtnBorder.IsVisible = s.EnableMods;
        if (ServersBtnBorder != null) ServersBtnBorder.IsVisible = s.EnableServers;
        if (GalleryBtnBorder != null) GalleryBtnBorder.IsVisible = s.EnableGallery;
        if (StatsTextOpen != null) StatsTextOpen.IsVisible = s.EnableMod_Statistics;

        if (_activeTabBorder is { IsVisible: false })
        {
            _activeTabBorder = PlayBtnBorder;
        }

        Dispatcher.UIThread.Post(() => MoveSlider(_activeTabBorder ?? PlayBtnBorder, animate: false), DispatcherPriority.Loaded);
    }

    public void ApplyCurrentUiScale()
    {
        if (_boundVm == null) return;
        double savedScale = SettingsManager.Default.UIScale > 0.1 ? SettingsManager.Default.UIScale : 1.0;
        bool isExpanded = WindowState == WindowState.Maximized || WindowState == WindowState.FullScreen;
        _boundVm.UiScale = isExpanded ? savedScale : 1.0;
    }

    public void ApplyLocalization()
    {
        if (Loc_MenuBtnMain != null) Loc_MenuBtnMain.Text = LocalizationManager.GetString("Sidebar.Main", "Головна");
        if (Loc_MenuBtnModpacks != null) Loc_MenuBtnModpacks.Text = LocalizationManager.GetString("Sidebar.Modpacks", "Збірки");
        if (Loc_MenuBtnMods != null) Loc_MenuBtnMods.Text = LocalizationManager.GetString("Sidebar.Mods", "Моди");
        if (Loc_MenuBtnServers != null) Loc_MenuBtnServers.Text = LocalizationManager.GetString("Sidebar.Servers", "Сервери");
        if (Loc_MenuBtnGallery != null) Loc_MenuBtnGallery.Text = LocalizationManager.GetString("Sidebar.Gallery", "Галерея");

        if (PlayBtnBorder != null) ToolTip.SetTip(PlayBtnBorder, LocalizationManager.GetString("Sidebar.ToolTipMain", "Головна сторінка"));
        if (ModpacksBtnBorder != null) ToolTip.SetTip(ModpacksBtnBorder, LocalizationManager.GetString("Sidebar.ToolTipModpacks", "Створити або імпортувати збірку"));
        if (ModsBtnBorder != null) ToolTip.SetTip(ModsBtnBorder, LocalizationManager.GetString("Sidebar.ToolTipMods", "Завантаження модів"));
        if (ServersBtnBorder != null) ToolTip.SetTip(ServersBtnBorder, LocalizationManager.GetString("Sidebar.ToolTipServers", "Список серверів"));
        if (GalleryBtnBorder != null) ToolTip.SetTip(GalleryBtnBorder, LocalizationManager.GetString("Sidebar.ToolTipGallery", "Скріншоти"));

        if (BackIconServerList != null) ToolTip.SetTip(BackIconServerList, LocalizationManager.GetString("Generic.Back", "Повернутись"));

        if (AddProfile != null) AddProfile.Text = LocalizationManager.GetString("Accounts.AddProfile", "Додати профіль +");
        if (StatsTextOpen != null) StatsTextOpen.Text = LocalizationManager.GetString("Accounts.Stats", "Статистика");
        if (Loc_StatsPanelTitle != null) Loc_StatsPanelTitle.Text = LocalizationManager.GetString("Accounts.Stats", "Статистика");
        if (TextStatsGameMinecraft != null && _boundVm != null) TextStatsGameMinecraft.Text = _boundVm.GetFormattedStats();
        if (Loc_TxtOfflineAccountTitle != null) Loc_TxtOfflineAccountTitle.Text = LocalizationManager.GetString("Accounts.OfflineTitle", "Офлайн акаунт");
        if (NameNikManeger != null) NameNikManeger.PlaceholderText = LocalizationManager.GetString("Accounts.PlaceholderNickname", "Нікнейм...");
        if (CreateAccount_Offline != null) CreateAccount_Offline.Content = LocalizationManager.GetString("Accounts.CreateBtn", "Створити");
        if (Loc_TxtLittleSkinTitle != null) Loc_TxtLittleSkinTitle.Text = LocalizationManager.GetString("Accounts.LittleSkinTitle", "LittleSkin акаунт");
        if (Login_LittleSkin != null) Login_LittleSkin.PlaceholderText = LocalizationManager.GetString("Accounts.PlaceholderEmail", "Пошта...");
        if (PasswordLittleSkin != null) PasswordLittleSkin.PlaceholderText = LocalizationManager.GetString("Accounts.PlaceholderPassword", "Пароль...");
        if (NoAccount_ != null) NoAccount_.Content = LocalizationManager.GetString("Accounts.NoLittleSkinAccount", "Немає акаунту?");
        if (LoginAccountLittleSkin != null) LoginAccountLittleSkin.Content = LocalizationManager.GetString("Accounts.LoginBtn", "Увійти");
        if (Loc_TxtMicrosoftTitle != null) Loc_TxtMicrosoftTitle.Text = LocalizationManager.GetString("Accounts.MicrosoftTitle", "Microsoft-онлайн акаунт");
        if (CreateAccount_Online != null) CreateAccount_Online.Content = LocalizationManager.GetString("Accounts.LoginMicrosoftBtn", "Увійти через Microsoft");

        if (Loc_TxtFundTitle != null) Loc_TxtFundTitle.Text = LocalizationManager.GetString("Fundraisers.Title", "АКТУАЛЬНІ ЗБОРИ");
        if (NoActiveFundsTXT != null) NoActiveFundsTXT.Text = LocalizationManager.GetString("Fundraisers.NoActive", "Наразі немає активних зборів.");

        if (TutorialHelloText != null) TutorialHelloText.Text = LocalizationManager.GetString("Tutorial.Hello", "Привіт, я Сіель");
        if (QuestionTXT != null) QuestionTXT.Text = LocalizationManager.GetString("Tutorial.Question", "Я підготувала короткий посібник по лаунчеру. Пройдемося разом?");
        if (NoQuestionTutorialButton != null) NoQuestionTutorialButton.Content = LocalizationManager.GetString("Tutorial.NoThanks", "Ні, дякую");
        if (YesQuestionTutorialButton != null) YesQuestionTutorialButton.Content = LocalizationManager.GetString("Tutorial.YesPlease", "Давай");
        if (TutorialTitleText != null) TutorialTitleText.Text = LocalizationManager.GetString("Tutorial.OverlayTitle", "Довідка тут");
        if (TutorialBodyText != null) TutorialBodyText.Text = LocalizationManager.GetString("Tutorial.OverlayBody", "Документація завжди під рукою. Знайти її можна у будь-який момент через меню «Інформація» > «Документація».");
        if (Loc_BtnUnderstood != null) Loc_BtnUnderstood.Content = LocalizationManager.GetString("Tutorial.UnderstoodBtn", "Зрозуміло");
        if (TutorialBackBtn != null) TutorialBackBtn.Content = LocalizationManager.GetString("TutorialTour.BtnBack", "Назад");
        if (TutorialNextBtn != null) TutorialNextBtn.Content = LocalizationManager.GetString("TutorialTour.BtnNext", "Далі");
        if (TutorialFinishBtn != null) TutorialFinishBtn.Content = LocalizationManager.GetString("TutorialTour.BtnFinish", "Завершити");
        if (TutorialSkipBtn != null) TutorialSkipBtn.Content = LocalizationManager.GetString("TutorialTour.BtnSkip", "Пропустити");
        if (CancelExportBtn != null) CancelExportBtn.Content = LocalizationManager.GetString("Generic.Cancel", "Скасувати");
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty)
        {
            if (WindowState == WindowState.Normal)
            {
                Width = 960;
                Height = 542;
            }
            ApplyCurrentUiScale();
            Dispatcher.UIThread.Post(() =>
            {
                UpdateNativeTransparencyBackdrop();
                RootLayoutTransform?.InvalidateMeasure();
                MainRootBorder?.InvalidateArrange();
                PageHost?.InvalidateMeasure();
                PageHost?.InvalidateArrange();
                MoveSlider(_activeTabBorder ?? PlayBtnBorder, animate: false);
                InvalidateVisual();
            }, DispatcherPriority.Loaded);
        }
        else if (change.Property == ActualTransparencyLevelProperty)
        {
            Dispatcher.UIThread.Post(UpdateNativeTransparencyBackdrop, DispatcherPriority.Loaded);
        }
    }

    private void OnGlassEffectChanged(bool _) => Dispatcher.UIThread.Post(() =>
    {
        UpdateNativeTransparencyBackdrop();
        if (GridFormAccountAdd is { IsVisible: true })
        {
            ApplyAccountBackdropBlur(enable: true);
        }
    });
    private void OnThemeConfigChanged(Models.MainThemeConfig _) => Dispatcher.UIThread.Post(UpdateNativeTransparencyBackdrop);

    private void UpdateNativeTransparencyBackdrop()
    {
        if (MainRootBorder == null || MainBackgroundContainer == null) return;

        bool glassEnabled = !SettingsManager.Default.DisableGlassEffect;
        var level = ActualTransparencyLevel;
        bool isFullScreen = WindowState == WindowState.FullScreen;
        bool hasCustomNoBg = Bg?.Source == null;

        bool useTranslucentRoot = glassEnabled && !isFullScreen && hasCustomNoBg && (
            level == WindowTransparencyLevel.Mica ||
            level == WindowTransparencyLevel.AcrylicBlur ||
            level == WindowTransparencyLevel.Blur);

        if (useTranslucentRoot)
        {
            MainRootBorder.Background = global::Avalonia.Media.Brushes.Transparent;
            var baseColor = global::Avalonia.Media.Color.Parse("#FF202020");
            if (Application.Current?.Resources.TryGetResource("MainBackgroundBrush", null, out var res) == true
                && res is global::Avalonia.Media.SolidColorBrush scb)
            {
                baseColor = scb.Color;
            }
            MainBackgroundContainer.Background = new global::Avalonia.Media.SolidColorBrush(baseColor, 0.78);
            if (Bg != null) Bg.Opacity = 1.0;
        }
        else
        {
            var solidBrush = Application.Current?.Resources.TryGetResource("MainBackgroundBrush", null, out var res) == true
                && res is global::Avalonia.Media.IBrush b
                ? b
                : new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.Parse("#FF202020"));
            MainRootBorder.Background = solidBrush;
            MainBackgroundContainer.Background = solidBrush;
            if (Bg != null) Bg.Opacity = 1.0;
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_boundVm != null)
        {
            _boundVm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _boundVm = DataContext as CL_MainViewModel;

        if (_boundVm != null)
        {
            _boundVm.PropertyChanged += OnViewModelPropertyChanged;

            if (!string.IsNullOrEmpty(_boundVm.CurrentAccountName))
                NameNik.Text = _boundVm.CurrentAccountName;

            IconAccount.Source = _boundVm.CurrentAccountAvatar;

            _ = RefreshProfilesUIAsync(selectSavedProfile: true);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_boundVm == null) return;

        switch (e.PropertyName)
        {
            case nameof(CL_MainViewModel.CurrentAccountName):
                Dispatcher.UIThread.Post(() =>
                {
                    if (NameNik != null)
                        NameNik.Text = _boundVm.CurrentAccountName;
                });
                break;

            case nameof(CL_MainViewModel.CurrentAccountAvatar):
                Dispatcher.UIThread.Post(() =>
                {
                    if (IconAccount != null)
                        IconAccount.Source = _boundVm.CurrentAccountAvatar;
                });
                break;

            case nameof(CL_MainViewModel.WindowState):
                Dispatcher.UIThread.Post(() =>
                {
                    WindowState = _boundVm.WindowState;
                    ApplyCurrentUiScale();
                    UpdateNativeTransparencyBackdrop();
                });
                break;
        }
    }

    #region Навігація та Верхній Слайдер

    public void SetActiveTab(Control? target, bool animate = true)
    {
        if (_activeTabBorder == target && PanelSelectNow != null && PanelSelectNow.Width > 0) return;
        _activeTabBorder = target;
        MoveSlider(target, animate);
    }

    private void TopMenuStackPanel_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() => MoveSlider(_activeTabBorder ?? PlayBtnBorder, animate: false), DispatcherPriority.Loaded);
    }

    private void MoveSlider(Control? target, bool animate = true)
    {
        if (target == null || SelectPanelGrid == null || PanelSelectNow == null) return;

        var pt = target.TranslatePoint(new Point(0, 0), SelectPanelGrid);
        if (pt == null || target.Bounds.Width <= 0)
        {
            Dispatcher.UIThread.Post(() => MoveSlider(target, animate), DispatcherPriority.Loaded);
            return;
        }

        double targetX = pt.Value.X;
        double newWidth = target.Bounds.Width;

        if (PanelSelectNow.RenderTransform is not TranslateTransform transform)
        {
            transform = new TranslateTransform();
            PanelSelectNow.RenderTransform = transform;
        }

        AvaloniaAnimationService.AnimateTabIndicator(PanelSelectNow, transform, targetX, newWidth, animate);
    }

    private void NavigateWithSlider(object? sender, Action navigateAction)
    {
        AvaloniaSoundService.Click();
        if (sender is Control target)
        {
            SetActiveTab(target, animate: true);
        }
        navigateAction();
    }

    private void PlayTXTPanelSelect_MouseDown(object? sender, PointerPressedEventArgs e) =>
        NavigateWithSlider(sender, NavigationService.NavigateToHome);

    private void modbuilds_MouseDown(object? sender, PointerPressedEventArgs e) =>
        NavigateWithSlider(sender, NavigationService.NavigateToModPacks);

    private void ModsTXTPanelSelect_MouseDown(object? sender, PointerPressedEventArgs e) =>
        NavigateWithSlider(sender, NavigationService.NavigateToMods);

    private void ServerTXTPanelSelect_MouseDown(object? sender, PointerPressedEventArgs e) =>
        NavigateWithSlider(sender, NavigationService.NavigateToServers);

    private void PhotoMinecraftTXT_MouseDown(object? sender, PointerPressedEventArgs e) =>
        NavigateWithSlider(sender, NavigationService.NavigateToGallery);

    #endregion

    #region Керування Вікном

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            if (e.ClickCount == 2 && CanResize)
                WindowState = (WindowState == WindowState.Maximized || WindowState == WindowState.FullScreen) ? WindowState.Normal : WindowState.Maximized;
            else
                BeginMoveDrag(e);
        }
    }

    private void CloseWindow_Click(object? sender, RoutedEventArgs e) => Close();

    private void MaximizeWindow_Click(object? sender, RoutedEventArgs e)
    {
        WindowState = (WindowState == WindowState.Maximized || WindowState == WindowState.FullScreen)
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private async void MinimizeWindow_Click(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
        if (_boundVm != null)
            await _boundVm.OnWindowMinimizedAsync();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if ((e.Key == Key.F11 || e.Key == Key.F12) && _boundVm != null)
        {
            _boundVm.ToggleFullScreenCommand.Execute(null);
        }
    }

    private void MenuButton_MouseEnter(object? sender, PointerEventArgs e) { }
    private void MenuButton_MouseLeave(object? sender, PointerEventArgs e) { }
    private void BackIconServerList_MouseDown(object? sender, PointerPressedEventArgs e) { }

    private void NavMenuItem_KeyDown(object? sender, global::Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key is not (global::Avalonia.Input.Key.Enter or global::Avalonia.Input.Key.Space)) return;
        if (sender is not Control { Tag: string tag }) return;

        e.Handled = true;
        switch (tag)
        {
            case "0": PlayTXTPanelSelect_MouseDown(sender, null!); break;
            case "1": modbuilds_MouseDown(sender, null!); break;
            case "2": ModsTXTPanelSelect_MouseDown(sender, null!); break;
            case "3": ServerTXTPanelSelect_MouseDown(sender, null!); break;
            case "4": PhotoMinecraftTXT_MouseDown(sender, null!); break;
        }
    }

    private void OnGamepadTabNavigationRequested(UiNavAction action)
    {
        Control?[] allTabs = [PlayBtnBorder, ModpacksBtnBorder, ModsBtnBorder, ServersBtnBorder, GalleryBtnBorder];
        var visibleTabs = new System.Collections.Generic.List<Control>(5);
        foreach (Control? tab in allTabs)
        {
            if (tab is { IsVisible: true })
            {
                visibleTabs.Add(tab);
            }
        }
        if (visibleTabs.Count == 0) return;

        int currentIndex = _activeTabBorder != null ? visibleTabs.IndexOf(_activeTabBorder) : 0;
        if (currentIndex < 0) currentIndex = 0;

        int nextIndex = action == UiNavAction.TabPrev
            ? (currentIndex - 1 + visibleTabs.Count) % visibleTabs.Count
            : (currentIndex + 1) % visibleTabs.Count;

        Control targetTab = visibleTabs[nextIndex];
        if (ReferenceEquals(targetTab, PlayBtnBorder)) PlayTXTPanelSelect_MouseDown(targetTab, null!);
        else if (ReferenceEquals(targetTab, ModpacksBtnBorder)) modbuilds_MouseDown(targetTab, null!);
        else if (ReferenceEquals(targetTab, ModsBtnBorder)) ModsTXTPanelSelect_MouseDown(targetTab, null!);
        else if (ReferenceEquals(targetTab, ServersBtnBorder)) ServerTXTPanelSelect_MouseDown(targetTab, null!);
        else if (ReferenceEquals(targetTab, GalleryBtnBorder)) PhotoMinecraftTXT_MouseDown(targetTab, null!);

        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(targetTab, NavigationMethod.Directional, KeyModifiers.None);
        Dispatcher.UIThread.Post(
            () => TopLevel.GetTopLevel(this)?.FocusManager?.Focus(targetTab, NavigationMethod.Directional, KeyModifiers.None),
            DispatcherPriority.Loaded);
    }

    private readonly System.Collections.Generic.HashSet<uint> _notifiedGamepadIds = new();

    private void OnGamepadConnected(GamepadDeviceInfo device)
    {
        if (!_notifiedGamepadIds.Add(device.InstanceId))
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            var gamepadService = (Application.Current as App)?.ServiceProvider?.GetService(typeof(GamepadInputService)) as GamepadInputService;
            bool hasSavedProfile = gamepadService?.MappingConfig.FindProfile(device.Guid, device.Name) != null;

            if (device.IsUnknownGamepad && !hasSavedProfile)
            {
                string title = LocalizationManager.GetString("Gamepad.UnknownConnectedTitle", "Невідомий геймпад");
                string msgTemplate = LocalizationManager.GetString(
                    "Gamepad.UnknownConnectedMessage",
                    "Підключено невідомий пристрій: {0}. Відкрийте «Налаштування → Геймпад» для кастомізації кнопок.");
                AvaloniaNotificationService.ShowNotification(title, string.Format(msgTemplate, device.Name), sec: 6);
            }
            else
            {
                string title = LocalizationManager.GetString("Gamepad.ConnectedTitle", "Геймпад підключено");
                string msgTemplate = LocalizationManager.GetString("Gamepad.ConnectedMessage", "Підключено геймпад: {0}");
                AvaloniaNotificationService.ShowNotification(title, string.Format(msgTemplate, device.Name), sec: 4);
            }
        });
    }

    private void OnGamepadEmulationHintRequested(GamepadGlyphStyle style)
    {
        if (SettingsManager.Default.HideGamepadEmulationHint) return;

        Dispatcher.UIThread.Post(() =>
        {
            if (GamepadEmulationHintBanner == null || SettingsManager.Default.HideGamepadEmulationHint) return;

            (string jumpBtn, string invBtn, string attackBtn, string useBtn, string pauseBtn) = style switch
            {
                GamepadGlyphStyle.PlayStation => ("Cross", "Square", "R2", "L2", "Options"),
                GamepadGlyphStyle.Nintendo => ("B", "Y", "ZR", "ZL", "+"),
                _ => ("A", "X", "RT", "LT", "Start")
            };

            if (GamepadEmulationHintTitle != null)
            {
                GamepadEmulationHintTitle.Text = LocalizationManager.GetString("Gamepad.EmulationHintTitle", "Керування геймпадом у Minecraft");
            }
            if (GamepadEmulationHintText != null)
            {
                string template = LocalizationManager.GetString(
                    "Gamepad.EmulationHintBody",
                    "{0} — стрибок, {1} — інвентар, {2}/{3} — дія, {4} — пауза");
                GamepadEmulationHintText.Text = string.Format(template, jumpBtn, invBtn, attackBtn, useBtn, pauseBtn);
            }
            if (GamepadEmulationHintDontShowBtn != null)
            {
                GamepadEmulationHintDontShowBtn.Content = LocalizationManager.GetString("Gamepad.EmulationHintDontShow", "Більше не показувати");
            }

            GamepadEmulationHintBanner.IsVisible = true;
        });
    }

    private void GamepadEmulationHintDontShow_Click(object? sender, RoutedEventArgs e)
    {
        SettingsManager.Default.HideGamepadEmulationHint = true;
        SettingsManager.Save();
        if (GamepadEmulationHintBanner != null)
        {
            GamepadEmulationHintBanner.IsVisible = false;
        }
    }

    private void GamepadEmulationHintDismiss_Click(object? sender, RoutedEventArgs e)
    {
        if (GamepadEmulationHintBanner != null)
        {
            GamepadEmulationHintBanner.IsVisible = false;
        }
    }

    private bool OnGamepadUnscopedBackRequested(Window? window)
    {
        if (!ReferenceEquals(window, this)) return false;

        if (PageHost?.Content is NewsPage newsPage)
        {
            if (newsPage.TryHandleBack())
            {
                return true;
            }

            PlayTXTPanelSelect_MouseDown(PlayBtnBorder, null!);
            TopLevel.GetTopLevel(this)?.FocusManager?.Focus(PlayBtnBorder, NavigationMethod.Directional, KeyModifiers.None);
            return true;
        }

        if (PageHost?.Content is SettingsPage)
        {
            PlayTXTPanelSelect_MouseDown(PlayBtnBorder, null!);
            TopLevel.GetTopLevel(this)?.FocusManager?.Focus(PlayBtnBorder, NavigationMethod.Directional, KeyModifiers.None);
            return true;
        }

        return false;
    }

    #endregion

    #region Менеджер Акаунтів та Статистика

    private async Task RefreshProfilesUIAsync(bool selectSavedProfile = false)
    {
        if (_boundVm == null) return;
        _isProfilesLoaded = true;

        var profiles = await _boundVm.LoadProfilesAsync();

        if (profiles.Count > 0 && (selectSavedProfile || _boundVm.CurrentProfile == null))
        {
            int savedIndex = SettingsManager.Default.SelectIndexAccount;
            var targetProfile = (savedIndex >= 0 && savedIndex < profiles.Count)
                ? profiles[savedIndex]
                : profiles[0];

            await _boundVm.SelectProfileAsync(targetProfile);
        }
    }

    private void AccountTriggerBtn_Click(object? sender, RoutedEventArgs e) =>
        IconAccount_MouseDown(sender, null!);

    private async void IconAccount_MouseDown(object? sender, PointerPressedEventArgs e)
    {
        var now = DateTime.UtcNow;
        if ((now - _lastAccountToggleTime).TotalMilliseconds < 300 || _isAccountMenuAnimating)
        {
            return;
        }
        _lastAccountToggleTime = now;
        _isAccountMenuAnimating = true;

        try
        {
            AvaloniaSoundService.Click();

            if (PanelManegerAccount.IsVisible)
            {
                _focusScopeTrap?.PopScope(PanelManegerAccount);
                AvaloniaAnimationService.AnimateRotation(CheckMarkAccount, 0);
                AvaloniaAnimationService.AnimatePageTransitionExit(PanelManegerAccount, -20);
            }
            else
            {
                _focusScopeTrap?.PushScope(PanelManegerAccount, returnFocusTo: AccountTriggerBtn, onBack: CloseAccountMenuFromGamepad);
                AvaloniaAnimationService.AnimateRotation(CheckMarkAccount, 180);
                AvaloniaAnimationService.AnimatePageTransition(PanelManegerAccount, -20);

                var panelListStats = this.FindControl<Control>("PanelListStats");
                if (panelListStats is { IsVisible: true })
                {
                    _focusScopeTrap?.PopScope(panelListStats);
                    AvaloniaAnimationService.AnimatePageTransitionExit(panelListStats, 20, 0.2);
                }

                await RefreshProfilesUIAsync(selectSavedProfile: false);
                Dispatcher.UIThread.Post(() => _gamepadRouter?.FocusFirstInScope(PanelManegerAccount, this), DispatcherPriority.Loaded);
            }
        }
        catch (Exception ex)
        {
            if (_boundVm?.DialogService != null)
            {
                await _boundVm.DialogService.ShowMessageAsync(
                    string.Format(LocalizationManager.GetString("Accounts.MenuError", "Помилка меню акаунтів: {0}"), ex.Message),
                    LocalizationManager.GetString("Dialogs.Error", "Помилка"),
                    MascotEmotion.Sad);
            }
        }
        finally
        {
            await Task.Delay(250);
            _isAccountMenuAnimating = false;
        }
    }

    private void CloseAccountMenuFromGamepad()
    {
        if (!PanelManegerAccount.IsVisible) return;
        AvaloniaSoundService.Click();
        _focusScopeTrap?.PopScope(PanelManegerAccount);
        AvaloniaAnimationService.AnimateRotation(CheckMarkAccount, 0);
        AvaloniaAnimationService.AnimatePageTransitionExit(PanelManegerAccount, -20);
    }

    private void AddProfileBtn_Click(object? sender, RoutedEventArgs e) =>
        AddProfile_MouseDown(sender, null!);

    private void ApplyAccountBackdropBlur(bool enable)
    {
        if (BackdropContentLayer == null) return;

        BackdropContentLayer.Effect = null;
        BackdropContentLayer.IsHitTestVisible = !enable;
    }

    private int _isCreatingProfile;

    public void AddProfile_MouseDown(object? sender, PointerPressedEventArgs e)
    {
        AvaloniaSoundService.Click();
        _focusScopeTrap?.PopScope(PanelManegerAccount);
        AvaloniaAnimationService.AnimatePageTransitionExit(PanelManegerAccount, -20, 0.2);
        AvaloniaAnimationService.AnimateRotation(CheckMarkAccount, 0);

        ApplyAccountBackdropBlur(enable: true);
        GridFormAccountAdd.IsHitTestVisible = true;
        GridOfflineMode.IsHitTestVisible = true;
        GridSelectAccountType.IsHitTestVisible = true;
        AvaloniaAnimationService.AnimatePageTransition(GridFormAccountAdd);
        AvaloniaAnimationService.AnimatePageTransition(GridOfflineMode);
        AvaloniaAnimationService.AnimatePageTransition(GridSelectAccountType);
        _focusScopeTrap?.PushScope(AccountAddOverlayPanel, onBack: CloseAccountSelectionUI);
        Dispatcher.UIThread.Post(() => _gamepadRouter?.FocusFirstInScope(AccountAddOverlayPanel, this), DispatcherPriority.Loaded);
    }

    public void GirdFormAccountAdd_MouseDown(object? sender, PointerPressedEventArgs e)
    {
        AvaloniaSoundService.Click();
        CloseAccountSelectionUI();
    }

    private void CloseAccountSelectionUI()
    {
        _focusScopeTrap?.PopScope(AccountAddOverlayPanel);
        GridFormAccountAdd.IsHitTestVisible = false;
        GridOfflineMode.IsHitTestVisible = false;
        GridOnlineMode.IsHitTestVisible = false;
        GridSelectAccountType.IsHitTestVisible = false;
        GridLittleSkinMode.IsHitTestVisible = false;
        ApplyAccountBackdropBlur(enable: false);

        GridOfflineMode.IsVisible = false;
        GridOnlineMode.IsVisible = false;
        GridFormAccountAdd.IsVisible = false;
        GridSelectAccountType.IsVisible = false;
        GridLittleSkinMode.IsVisible = false;
    }

    private void MicrosoftAccountBtn_Click(object? sender, RoutedEventArgs e) =>
        MicrosoftAccount_MouseDown(sender, null!);

    private void OfflineAccountBtn_Click(object? sender, RoutedEventArgs e) =>
        OfflineAccount_MouseDown(sender, null!);

    private void LittleSkinAccountBtn_Click(object? sender, RoutedEventArgs e) =>
        LittleSkinAccount_MouseDown(sender, null!);

    public void MicrosoftAccount_MouseDown(object? sender, PointerPressedEventArgs e)
    {
        AvaloniaSoundService.Click();
        SwitchAccountAddTab(GridOnlineMode);
    }

    public void OfflineAccount_MouseDown(object? sender, PointerPressedEventArgs e)
    {
        AvaloniaSoundService.Click();
        SwitchAccountAddTab(GridOfflineMode);
    }

    public void LittleSkinAccount_MouseDown(object? sender, PointerPressedEventArgs e)
    {
        AvaloniaSoundService.Click();
        SwitchAccountAddTab(GridLittleSkinMode);
    }

    private async void SwitchAccountAddTab(Control targetGrid)
    {
        AvaloniaAnimationService.AnimatePageTransitionExit(GridLittleSkinMode, default, 0.2);
        AvaloniaAnimationService.AnimatePageTransitionExit(GridOfflineMode, default, 0.2);
        AvaloniaAnimationService.AnimatePageTransitionExit(GridOnlineMode, default, 0.2);

        await Task.Delay(250);
        targetGrid.IsHitTestVisible = true;
        AvaloniaAnimationService.AnimatePageTransition(targetGrid);
    }

    public async void CreateAccount_Offline_Click(object? sender, RoutedEventArgs e)
    {
        AvaloniaSoundService.Click();
        if (_boundVm == null || string.IsNullOrWhiteSpace(NameNikManeger.Text)) return;
        if (System.Threading.Interlocked.CompareExchange(ref _isCreatingProfile, 1, 0) != 0) return;

        try
        {
            var newProfile = await _boundVm.AddOfflineAccountAsync(NameNikManeger.Text);
            if (newProfile != null)
            {
                NameNikManeger.Text = null;
                CloseAccountSelectionUI();
                await RefreshProfilesUIAsync(selectSavedProfile: false);
                await _boundVm.SelectProfileAsync(newProfile);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ProfileCreate] Offline error: {ex.Message}");
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _isCreatingProfile, 0);
        }
    }

    public async void LoginAccountLittleSkin_Click(object? sender, RoutedEventArgs e)
    {
        AvaloniaSoundService.Click();
        if (_boundVm == null) return;

        var loginSkin = this.FindControl<TextBox>("Login_LittleSkin");
        var passwordSkin = this.FindControl<TextBox>("PasswordLittleSkin");
        if (loginSkin == null || passwordSkin == null) return;
        if (System.Threading.Interlocked.CompareExchange(ref _isCreatingProfile, 1, 0) != 0) return;

        var sw = Stopwatch.StartNew();
        try
        {
            var newProfile = await _boundVm.AddLittleSkinAccountAsync(loginSkin.Text, passwordSkin.Text);
            if (newProfile != null)
            {
                loginSkin.Text = null;
                passwordSkin.Text = null;
                CloseAccountSelectionUI();
                await RefreshProfilesUIAsync(selectSavedProfile: false);
                await _boundVm.SelectProfileAsync(newProfile);
            }
            Trace.WriteLine($"[ProfileCreate] LittleSkin total elapsedMs={sw.ElapsedMilliseconds}");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LoginAccountLittleSkin_Click] Error: {ex.Message}");
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _isCreatingProfile, 0);
        }
    }

    public async void MicrosoftLoginButton_Click(object? sender, RoutedEventArgs e)
    {
        AvaloniaSoundService.Click();
        if (_boundVm == null) return;
        if (System.Threading.Interlocked.CompareExchange(ref _isCreatingProfile, 1, 0) != 0) return;

        if (CreateAccount_Online != null) CreateAccount_Online.IsEnabled = false;
        try
        {
            var loginTask = _boundVm.AddMicrosoftAccountAsync();
            var completed = await Task.WhenAny(loginTask, Task.Delay(TimeSpan.FromMinutes(2)));
            if (completed != loginTask)
            {
                CloseAccountSelectionUI();
                AvaloniaDialogService.Show(
                    "Не вдалося дочекатися входу через Microsoft. Перевірте, чи відкрився браузер (у Flatpak/WSL2 без порталу відкриття браузера може бути недоступним).",
                    "Час очікування вичерпано",
                    CL.Core.Models.MascotEmotion.Alert);
                return;
            }

            var newProfile = await loginTask;
            if (newProfile != null)
            {
                CloseAccountSelectionUI();
                await RefreshProfilesUIAsync(selectSavedProfile: false);
                await _boundVm.SelectProfileAsync(newProfile);
            }
        }
        catch (Exception ex)
        {
            CloseAccountSelectionUI();
            AvaloniaDialogService.Show(
                $"Не вдалося увійти через Microsoft:\n{ex.Message}",
                "Помилка авторизації",
                CL.Core.Models.MascotEmotion.Alert);
        }
        finally
        {
            if (CreateAccount_Online != null) CreateAccount_Online.IsEnabled = true;
            System.Threading.Interlocked.Exchange(ref _isCreatingProfile, 0);
        }
    }

    private void CloseStatsBtn_Click(object? sender, RoutedEventArgs e)
    {
        AvaloniaSoundService.Click();
        var panelListStats = this.FindControl<Control>("PanelListStats");
        if (panelListStats is { IsVisible: true })
        {
            _focusScopeTrap?.PopScope(panelListStats);
            AvaloniaAnimationService.AnimatePageTransitionExit(panelListStats, 20);
        }
    }

    private void StatsBtn_Click(object? sender, RoutedEventArgs e) =>
        StatsTextOpen_MouseDown(sender, null!);

    private void StatsTextOpen_MouseDown(object? sender, PointerPressedEventArgs e)
    {
        AvaloniaSoundService.Click();

        if (_boundVm != null)
        {
            var textStats = this.FindControl<TextBlock>("TextStatsGameMinecraft");
            if (textStats != null)
                textStats.Text = _boundVm.GetFormattedStats();
        }

        _focusScopeTrap?.PopScope(PanelManegerAccount);
        AvaloniaAnimationService.AnimatePageTransitionExit(PanelManegerAccount, -20, 0.2);
        AvaloniaAnimationService.AnimateRotation(CheckMarkAccount, 0);

        var panelListStats = this.FindControl<Control>("PanelListStats");
        if (panelListStats != null)
        {
            AvaloniaAnimationService.AnimatePageTransition(panelListStats, 20);
            _focusScopeTrap?.PushScope(panelListStats, returnFocusTo: AccountTriggerBtn, onBack: () => CloseStatsBtn_Click(null, new RoutedEventArgs()));
            Dispatcher.UIThread.Post(() => _gamepadRouter?.FocusFirstInScope(panelListStats, this), DispatcherPriority.Loaded);
        }
    }

    #endregion

    #region Оверлеї Зборів та Туторіалу

    public void OpenFundraiserOverlay(IInputElement? returnFocusTo = null)
    {
        FundraiserOverlay.IsVisible = true;
        _focusScopeTrap?.PushScope(FundraiserOverlay, returnFocusTo: returnFocusTo, onBack: CloseFundraiserFromGamepad);
        Dispatcher.UIThread.Post(() =>
        {
            if (CloseFundraiserBtn is { IsVisible: true, IsEffectivelyEnabled: true })
            {
                TopLevel.GetTopLevel(this)?.FocusManager?.Focus(CloseFundraiserBtn, NavigationMethod.Directional, KeyModifiers.None);
            }
            else
            {
                _gamepadRouter?.FocusFirstInScope(FundraiserOverlay, this);
            }
        }, DispatcherPriority.Background);
    }

    private void CloseFundraiserFromGamepad()
    {
        if (!FundraiserOverlay.IsVisible) return;
        FundraiserOverlay.IsVisible = false;
        _focusScopeTrap?.PopScope(FundraiserOverlay);
    }

    public void FundraiserOverlay_MouseDown(object? sender, PointerPressedEventArgs e)
    {
        CloseFundraiserFromGamepad();
    }

    public void FundraiserCard_MouseDown(object? sender, PointerPressedEventArgs e) =>
        e.Handled = true;

    public void CloseFundraiser_Click(object? sender, RoutedEventArgs e)
    {
        AvaloniaSoundService.Click();
        CloseFundraiserFromGamepad();
    }

    public void BtnFund_Click(object? sender, RoutedEventArgs e) => OpenButtonTagUrl(sender);
    public void BtnDetails_Click(object? sender, RoutedEventArgs e) => OpenButtonTagUrl(sender);

    private static void OpenButtonTagUrl(object? sender)
    {
        if (sender is Button { Tag: string url } && !string.IsNullOrEmpty(url))
        {
            WebHelper.OpenUrl(url);
        }
    }

    public void NoQuestionTutorialButton_MouseDown(object? sender, RoutedEventArgs e)
    {
        SettingsManager.Default.TutorialComplete = true;
        SettingsManager.Default.OnboardingTourCompleted = true;
        SettingsManager.Save();
        TutorialGrid.IsVisible = false;
        ShowDocsTutorial();
    }

    public void YesQuestionTutorialButton_MouseDown(object? sender, RoutedEventArgs e)
    {
        SettingsManager.Default.TutorialComplete = true;
        SettingsManager.Default.IsDocsTutorialShown = true;
        SettingsManager.Save();
        TutorialGrid.IsVisible = false;
        _tourManager.StartTour();
    }

    public void CloseTutorial_Click(object? sender, RoutedEventArgs e)
    {
        _tutorialService.CloseTutorial(() =>
        {
            SettingsManager.Default.IsDocsTutorialShown = true;
            SettingsManager.Save();
        });
    }

    public void TutorialOverlay_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_tourManager.IsTourActive)
        {
            return;
        }
        CloseTutorial_Click(sender, e);
    }

    public void TutorialBackBtn_Click(object? sender, RoutedEventArgs e) =>
        _tourManager.PreviousStep();

    public void TutorialNextBtn_Click(object? sender, RoutedEventArgs e) =>
        _tourManager.NextStep();

    public void TutorialFinishBtn_Click(object? sender, RoutedEventArgs e) =>
        _tourManager.FinishTour();

    public void TutorialSkipBtn_Click(object? sender, RoutedEventArgs e) =>
        _tourManager.SkipTour();

    public void StartOnboardingTour() =>
        _tourManager.StartTour();

    public void ShowDocsTutorial()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (PageHost.Content is HomePage homePage)
            {
                var target = homePage.FindControl<Control>("InfoLauncherPanel") ?? homePage.FindControl<Control>("Loc_InfoMenu");
                if (target != null)
                {
                    _tutorialService.ShowTutorial(
                        target,
                        LocalizationManager.GetString("Tutorial.OverlayTitle", "Довідка тут"),
                        LocalizationManager.GetString("Tutorial.OverlayBody", "Документація завжди під рукою. Знайти її можна у будь-який момент через меню «Інформація» > «Документація»."),
                        -120
                    );
                }
            }
        }, DispatcherPriority.Loaded);
    }

    public void ShowForgeTutorial()
    {
        Dispatcher.UIThread.Post(async () =>
        {
            await Task.Delay(450);
            if (PageHost.Content is ModPacksPage modPacksPage)
            {
                var target = modPacksPage.FindControl<Control>("DowloadModPacks") ?? modPacksPage.FindControl<Control>("CreateModPacksTXT");
                if (target != null)
                {
                    _tutorialService.ShowTutorial(
                        target,
                        LocalizationManager.GetString("Mods.WhereIsForgeTitle", "Де знайти Forge та інші ядра"),
                        LocalizationManager.GetString("Mods.WhereIsForgeDesc", "Модифіковані версії (Forge, Fabric, Babric та інші) створюються як окремі збірки. Це захищає клієнт від збоїв і конфліктів між модами.\n\nНатисни кнопку «Створити», щоб додати потрібну збірку."),
                        12,
                        stepCounter: null,
                        isTourMode: false,
                        isFirstStep: false,
                        isLastStep: false,
                        placement: CardPlacement.Below
                    );
                }
            }
        }, DispatcherPriority.Loaded);
    }

    public void CloseTutorial()
    {
        _tutorialService.CloseTutorial();
    }

    public async Task RefreshAfterLegacyImportAsync()
    {
        SettingsManager.Load();
        ApplyModulesVisibility();
        ApplyLocalization();
        ApplyCurrentUiScale();
        _themeService?.InitializeSavedTheme();
        await RefreshProfilesUIAsync(selectSavedProfile: true);
        if (PageHost.Content is HomePage { DataContext: HomePageViewModel homeVm })
        {
            homeVm.RestoreSavedVersionState();
        }
    }

    #endregion
}
