using Avalonia.VisualTree;
using Avalonia.Input;
﻿using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using CL.Core.Interfaces;
using CL.Core.Platform;
using CL.Core.Services;
using CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;
using CL_CLegendary_Launcher_.Avalonia.Services;
using CL_CLegendary_Launcher_.Avalonia.ViewModels;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Dialogs;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Pages;
using CL_CLegendary_Launcher_.Avalonia.Views.Controls;
using Microsoft.Extensions.DependencyInjection;

namespace CL_CLegendary_Launcher_.Avalonia;

public partial class App : Application
{
    public IServiceProvider? ServiceProvider { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        UIConfig.AssetScheme = "avares://CL.Avalonia";

        PlatformPaths.MigrateLegacyAppData();
        SettingsManager.Load();
        PreviewConsoleLogger.Info(
            $"Settings loaded | LauncherPath={SettingsManager.Default.PathLacunher} | Theme={SettingsManager.Default.Them} | Language={SettingsManager.Default.LanguageCode}");
        CrashReportManager.ApplySettings(SettingsManager.Default.IsCrashReportingEnabled);
        CheckAndCreateDefaultPath();

        string initialLang = string.IsNullOrWhiteSpace(SettingsManager.Default.LanguageCode) ? "uk_UA" : SettingsManager.Default.LanguageCode;
        LocalizationManager.LoadLanguage(initialLang);
        PreviewConsoleLogger.Info($"Localization loaded | Language={LocalizationManager.CurrentLanguage}");

        UrlOpener.ErrorHandler = (ex, target) =>
        {
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                AvaloniaDialogService.Show(
                    $"Не вдалося відкрити: {target}\n{ex.Message}",
                    "Помилка відкриття",
                    CL.Core.Models.MascotEmotion.Alert);
            });
        };

        ServiceProvider = ConfigureServices();
        PreviewConsoleLogger.Info($"Services initialized | Theme={SettingsManager.Default.Them}");

        ServiceLocator.Current.Initialize(ServiceProvider);

        RegisterGlobalSoundHandlers();

        MemoryCleaner.OnExtraCleanup = () =>
        {
            try
            {
                AvaloniaImageHelper.TrimCache(4);
                SkiaSharp.SKGraphics.PurgeFontCache();
                SkiaSharp.SKGraphics.PurgeResourceCache();
                SkiaSharp.SKGraphics.PurgeAllCaches();
            }
            catch { }
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            desktop.ShutdownRequested += (_, _) => ShutdownGamepadService();
            desktop.Exit += (_, _) => ShutdownGamepadService();
            RegisterGlobalVirtualizedListRefreshHandlers();

            desktop.MainWindow = new LoadScreenWindow
            {
                DataContext = ServiceProvider.GetRequiredService<LoadScreenViewModel>()
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    public void ShutdownGamepadService()
    {
        try
        {
            ServiceProvider?.GetService<GamepadInputService>()?.Dispose();
        }
        catch
        {
        }
    }

    private readonly System.Collections.Generic.HashSet<ItemsControl> _pendingListBoxRefreshes = new();

    private void RegisterGlobalVirtualizedListRefreshHandlers()
    {
        try
        {
            Control.SizeChangedEvent.AddClassHandler<ItemsControl>((itemsControl, _) =>
            {
                ScheduleVirtualizedListBoxRefresh(itemsControl);
            });

            Window.WindowStateProperty.Changed.AddClassHandler<Window>((window, _) =>
            {
                global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (!window.IsVisible) return;
                    foreach (Visual desc in window.GetVisualDescendants())
                    {
                        if (desc is ItemsControl ic)
                        {
                            ScheduleVirtualizedListBoxRefresh(ic);
                        }
                    }
                }, global::Avalonia.Threading.DispatcherPriority.Loaded);
            });
        }
        catch
        {
        }
    }

    private void ScheduleVirtualizedListBoxRefresh(ItemsControl itemsControl)
    {
        if (!_pendingListBoxRefreshes.Add(itemsControl))
        {
            return;
        }

        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _pendingListBoxRefreshes.Remove(itemsControl);
            if (!itemsControl.IsVisible || !itemsControl.IsAttachedToVisualTree()) return;
            if (itemsControl.ItemsPanelRoot is not VirtualizingStackPanel vsp) return;

            vsp.InvalidateMeasure();
            vsp.InvalidateArrange();
            itemsControl.InvalidateMeasure();
            itemsControl.InvalidateArrange();

            ScrollViewer? sv = itemsControl.FindDescendantOfType<ScrollViewer>()
                ?? itemsControl.FindAncestorOfType<ScrollViewer>();
            if (sv != null)
            {
                sv.InvalidateMeasure();
                sv.InvalidateArrange();
                sv.InvalidateVisual();
            }
        }, global::Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void RegisterGlobalSoundHandlers()
    {
        try
        {
            Button.ClickEvent.AddClassHandler<Button>((btn, e) => AvaloniaSoundService.Click(), handledEventsToo: true);
            ToggleSwitch.IsCheckedChangedEvent.AddClassHandler<ToggleSwitch>((ts, e) => AvaloniaSoundService.Click(), handledEventsToo: true);
            CheckBox.IsCheckedChangedEvent.AddClassHandler<CheckBox>((cb, e) => AvaloniaSoundService.Click(), handledEventsToo: true);
            MenuItem.ClickEvent.AddClassHandler<MenuItem>((mi, e) => AvaloniaSoundService.Click(), handledEventsToo: true);
            ListBoxItem.PointerPressedEvent.AddClassHandler<ListBoxItem>((lbi, e) =>
            {
                if (e.GetCurrentPoint(lbi).Properties.IsLeftButtonPressed)
                {
                    AvaloniaSoundService.Click();
                }
            }, handledEventsToo: true);
            ComboBoxItem.PointerPressedEvent.AddClassHandler<ComboBoxItem>((cbi, e) =>
            {
                if (e.GetCurrentPoint(cbi).Properties.IsLeftButtonPressed)
                {
                    AvaloniaSoundService.Click();
                }
            }, handledEventsToo: true);
            InputElement.PointerPressedEvent.AddClassHandler<Control>((ctrl, e) =>
            {
                if (e.GetCurrentPoint(ctrl).Properties.IsLeftButtonPressed &&
                    ctrl is not Button &&
                    ctrl is not ListBoxItem &&
                    ctrl is not ComboBoxItem &&
                    ctrl.Cursor != null &&
                    ctrl.FindAncestorOfType<Button>() == null &&
                    ctrl.FindAncestorOfType<ListBoxItem>() == null &&
                    ctrl.FindAncestorOfType<ComboBoxItem>() == null)
                {
                    AvaloniaSoundService.Click();
                }
            }, handledEventsToo: true);
        }
        catch
        {
        }
    }

    private static IServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        services.AddSingleton<IDispatcherService, AvaloniaDispatcherService>();
        services.AddSingleton<IAppFileDialogService, AppFileDialogService>();
        services.AddSingleton<IDialogService, AvaloniaDialogService>();
        services.AddSingleton<IMainWindowController, AvaloniaWindowController>();
        services.AddSingleton<ITaskProgressService, AvaloniaProgressService>();
        services.AddSingleton<ISoundService, AvaloniaSoundService>();
        services.AddSingleton<IGamepadBackend, Sdl3GamepadBackend>();
        services.AddSingleton<FocusScopeTrap>();
        services.AddSingleton<ControlActivator>();
        services.AddSingleton<GamepadNavigationRouter>();
        services.AddSingleton<GamepadInputService>();
        services.AddSingleton<AvaloniaThemeService>();
        services.AddSingleton<ScreenshotService>();

        services.AddSingleton<GameSessionManager>();
        services.AddSingleton<LastActionService>();
        services.AddSingleton<ProfileManagerService>();
        services.AddSingleton<AccountService>();
        services.AddSingleton<GameLaunchService>();
        services.AddSingleton<ModDownloadService>();
        services.AddSingleton<ModpackService>();
        services.AddSingleton<ServerListService>();
        services.AddSingleton<NewsService>();
        services.AddSingleton<CL.Core.Services.P2P.P2PManagerService>();
        services.AddSingleton(_ =>
        {
            string path = SettingsManager.Default.PathLacunher;
            if (string.IsNullOrWhiteSpace(path))
                path = PlatformPaths.DefaultLauncherPath();

            return new VersionService(path);
        });

        services.AddTransient<CL_MainViewModel>();
        services.AddTransient<LoadScreenViewModel>();

        services.AddTransient<HomePageViewModel>();
        services.AddTransient<ModpacksPageViewModel>();
        services.AddTransient<ModsPageViewModel>();
        services.AddSingleton<ServersPageViewModel>();
        services.AddTransient<GalleryPageViewModel>();
        services.AddTransient<AccountsPageViewModel>();
        services.AddTransient<SettingsPageViewModel>();
        services.AddTransient<NewsPageViewModel>();

        services.AddTransient<GameLogViewModel>();
        services.AddTransient<CreateModpackViewModel>();
        services.AddTransient<DownloadModpackDialogViewModel>();
        services.AddTransient<EditModpackDialogViewModel>();
        services.AddTransient<DownloadEditPackViewModel>();
        services.AddTransient<DownloadProgressViewModel>();
        services.AddTransient<WorldBackupViewModel>();
        services.AddTransient<ChangelogDialogViewModel>();
        services.AddTransient<ColorPickerDialogViewModel>();
        services.AddTransient<CreditsDialogViewModel>();

        return services.BuildServiceProvider();
    }

    private static void CheckAndCreateDefaultPath()
    {
        if (string.IsNullOrWhiteSpace(SettingsManager.Default.PathLacunher))
        {
            string defaultPath = PlatformPaths.DefaultLauncherPath();
            if (!Directory.Exists(defaultPath))
            {
                Directory.CreateDirectory(defaultPath);
            }
            SettingsManager.Default.PathLacunher = defaultPath;
            SettingsManager.Save();
        }
    }
}
