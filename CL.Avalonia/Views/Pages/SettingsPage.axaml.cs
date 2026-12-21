using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using CL.Core.Services;
using CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Pages;

namespace CL_CLegendary_Launcher_.Avalonia.Views.Pages;

public partial class SettingsPage : UserControl
{
    private static readonly UiNavAction[] CoreRemapActions =
    [
        UiNavAction.Confirm,
        UiNavAction.Back,
        UiNavAction.Secondary,
        UiNavAction.Tertiary,
        UiNavAction.TabPrev,
        UiNavAction.TabNext,
        UiNavAction.Submit
    ];

    private static readonly UiNavAction[] DirectionRemapActions =
    [
        UiNavAction.Up,
        UiNavAction.Down,
        UiNavAction.Left,
        UiNavAction.Right
    ];

    private GamepadInputService? _gamepadService;
    private bool _isGamepadExpanded;
    private bool _isUpdatingGamepadUi;
    private UiNavAction? _capturingAction;

    public SettingsPage()
    {
        InitializeComponent();
        AddHandler(GotFocusEvent, OnSettingControlGotFocus, RoutingStrategies.Bubble);
        Unloaded += OnSettingsPageUnloaded;
    }

    private static void OnSettingControlGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (e.NavigationMethod is NavigationMethod.Directional or NavigationMethod.Tab && e.Source is Control ctrl)
        {
            ctrl.BringIntoView();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SettingsPageViewModel.LanguageConfigurationChanged += OnLanguageChanged;
        AttachGamepadService();
        ApplyLocalization();
        RefreshGamepadSection();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        SettingsPageViewModel.LanguageConfigurationChanged -= OnLanguageChanged;
        DetachGamepadService();
    }

    private void OnSettingsPageUnloaded(object? sender, RoutedEventArgs e)
    {
        DetachGamepadService();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_capturingAction.HasValue && e.Key == Key.Escape)
        {
            CancelCapture();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    private void OnLanguageChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            ApplyLocalization();
            RefreshGamepadSection();
        });
    }

    public void ApplyLocalization()
    {
        Loc_Settings_TitleMinecraft.Text = LocalizationManager.GetString("Settings.Minecraft", "Майнкрафт");
        Loc_Settings_DevConsoleTitle.Text = LocalizationManager.GetString("Settings.DevConsoleTitle", "Логи (Консоль розробника)");
        Loc_Settings_DevConsoleDesc.Text = LocalizationManager.GetString("Settings.DevConsoleDesc", "Відкриває вікно з технічною інформацією під час гри");
        Loc_Settings_FullScreenTitle.Text = LocalizationManager.GetString("Settings.FullScreenTitle", "Повноекранний режим");
        Loc_Settings_FullScreenDesc.Text = LocalizationManager.GetString("Settings.FullScreenDesc", "Запускає гру на весь монітор без рамок вікна");
        Loc_Settings_ResolutionTitle.Text = LocalizationManager.GetString("Settings.ResolutionTitle", "Роздільна здатність екрану");
        Loc_Settings_ResolutionDesc.Text = LocalizationManager.GetString("Settings.ResolutionDesc", "Розмір вікна гри.");
        Loc_Settings_RamTitle.Text = LocalizationManager.GetString("Settings.RamTitle", "Оперативна пам’ять (RAM)");
        Loc_Settings_RamDesc.Text = LocalizationManager.GetString("Settings.RamDesc", "Пам'ять для Java. Рекомендовано 4096 MB. Не ставте максимум!");
        Loc_Settings_PathTitle.Text = LocalizationManager.GetString("Settings.PathTitle", "Шлях папки для лаунчера");
        Loc_Settings_PathDesc.Text = LocalizationManager.GetString("Settings.PathDesc", "Місце зберігання світів, модів та налаштувань");
        Loc_Settings_BackupTitle.Text = LocalizationManager.GetString("Settings.BackupTitle", "Автоматичні бекапи світів");
        Loc_Settings_BackupDesc.Text = LocalizationManager.GetString("Settings.BackupDesc", "Створює копію світу перед кожним запуском гри");
        Loc_Settings_BackupCountTitle.Text = LocalizationManager.GetString("Settings.BackupCountTitle", "Кількість копій");
        Loc_Settings_BackupCountDesc.Text = LocalizationManager.GetString("Settings.BackupCountDesc", "Максимальна кількість архівів. Старі будуть видалятися");

        if (Loc_Settings_GroupStorage != null) Loc_Settings_GroupStorage.Text = LocalizationManager.GetString("Settings.GroupStorage", "Папки та бекапи");
        if (Loc_Settings_GroupAppearance != null) Loc_Settings_GroupAppearance.Text = LocalizationManager.GetString("Settings.GroupAppearance", "Інтерфейс і мова");
        if (Loc_Settings_GroupGamepad != null) Loc_Settings_GroupGamepad.Text = LocalizationManager.GetString("Settings.GroupGamepad", "Геймпад");
        if (Loc_Settings_GroupCustomization != null) Loc_Settings_GroupCustomization.Text = LocalizationManager.GetString("Settings.GroupCustomization", "Персоналізація та модулі");

        Loc_Settings_TitleLauncher.Text = LocalizationManager.GetString("Settings.Launcher", "Запускач");
        LanguageTitleTXT.Text = LocalizationManager.GetString("Settings.LanguageTitle", "Мова інтерфейсу (Language)");
        LanguageDescTXT.Text = LocalizationManager.GetString("Settings.LanguageDesc", "Оберіть мову для лаунчера. Оновлюється миттєво.");
        HelpTranslateTXT.Content = LocalizationManager.GetString("Settings.HelpTranslate", "Як допомогти з перекладом?");
        if (Loc_Settings_UpdateChannelTitle != null) Loc_Settings_UpdateChannelTitle.Text = LocalizationManager.GetString("Settings.UpdateChannelTitle", "Канал оновлень");
        if (Loc_Settings_UpdateChannelDesc != null) Loc_Settings_UpdateChannelDesc.Text = LocalizationManager.GetString("Settings.UpdateChannelDesc", "Вибір стабільної версії або тестової (Beta) з раннім доступом до нових функцій");
        if (Loc_Settings_UpdateCheckTitle != null) Loc_Settings_UpdateCheckTitle.Text = LocalizationManager.GetString("Settings.UpdateCheckTitle", "Оновлення лаунчера");
        if (Loc_Settings_UpdateCheckDesc != null) Loc_Settings_UpdateCheckDesc.Text = string.Format(LocalizationManager.GetString("Settings.UpdateCheckDesc", "Поточна версія: {0}"), System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.1.0");
        if (Loc_Settings_BtnCheckUpdates != null) Loc_Settings_BtnCheckUpdates.Content = LocalizationManager.GetString("Settings.BtnCheckUpdates", "Перевірити оновлення");
        Loc_Settings_SoundTitle.Text = LocalizationManager.GetString("Settings.SoundTitle", "Звуки інтерфейсу");
        Loc_Settings_SoundDesc.Text = LocalizationManager.GetString("Settings.SoundDesc", "Озвучка кліків та натискань кнопок");
        Loc_Settings_ScaleTitle.Text = LocalizationManager.GetString("Settings.ScaleTitle", "Масштаб інтерфейсу");
        Loc_Settings_ScaleDesc.Text = LocalizationManager.GetString("Settings.ScaleDesc", "Збільшує або зменшує розмір всіх елементів у лаунчері");
        if (Loc_Settings_FontTitle != null) Loc_Settings_FontTitle.Text = LocalizationManager.GetString("Settings.FontTitle", "Шрифт інтерфейсу");
        if (Loc_Settings_FontDesc != null) Loc_Settings_FontDesc.Text = LocalizationManager.GetString("Settings.FontDesc", "Виберіть стиль шрифту для відображення тексту в лаунчері");
        Loc_Settings_CrashReportTitle.Text = LocalizationManager.GetString("Settings.CrashReportTitle", "Звіти про помилки");
        Loc_Settings_CrashReportDesc.Text = LocalizationManager.GetString("Settings.CrashReportDesc", "Анонімне відправлення даних про критичні збої розробнику для їх виправлення");
        Loc_Settings_CloseLaunchTitle.Text = LocalizationManager.GetString("Settings.CloseLaunchTitle", "Закриття лаунчера під час гри");
        Loc_Settings_CloseLaunchDesc.Text = LocalizationManager.GetString("Settings.CloseLaunchDesc", "Економить ресурси ПК, закриваючи меню після старту");
        Loc_Settings_AutoDepTitle.Text = LocalizationManager.GetString("Settings.AutoDepTitle", "Автозавантаження залежностей");
        Loc_Settings_AutoDepDesc.Text = LocalizationManager.GetString("Settings.AutoDepDesc", "Автоматично додає потрібні бібліотеки (API) до модів");
        Loc_Settings_GlassTitle.Text = LocalizationManager.GetString("Settings.GlassTitle", "Ефект прозорості (Скло)");
        Loc_Settings_GlassDesc.Text = LocalizationManager.GetString("Settings.GlassDesc", "Напівпрозорий фон вікна (Mica). Вимкніть, якщо лагає");
        if (Loc_Settings_TourTitle != null) Loc_Settings_TourTitle.Text = LocalizationManager.GetString("Settings.TourTitle", "Ознайомчий тур");
        if (Loc_Settings_TourDesc != null) Loc_Settings_TourDesc.Text = LocalizationManager.GetString("Settings.TourDesc", "Швидкий гід основними можливостями та розділами лаунчера");
        if (StartTourButton != null) StartTourButton.Content = LocalizationManager.GetString("Settings.StartTourBtn", "Пройти тур");

        Loc_Settings_ModulesTitle.Text = LocalizationManager.GetString("Settings.ModulesTitle", "Модульність (Кастомізація)");
        Loc_Settings_ModulesDesc.Text = LocalizationManager.GetString("Settings.ModulesDesc", "Оберіть готовий шаблон або вимкніть непотрібні функції власноруч:");
        Loc_Settings_PresetLiteBtn.Content = LocalizationManager.GetString("Settings.PresetLiteBtn", "Мінімалізм");
        Loc_Settings_PresetBalanceBtn.Content = LocalizationManager.GetString("Settings.PresetBalanceBtn", "Баланс");
        Loc_Settings_PresetUltraBtn.Content = LocalizationManager.GetString("Settings.PresetUltraBtn", "Ультра");
        ToolTip.SetTip(Loc_Settings_PresetLiteBtn, LocalizationManager.GetString("Settings.PresetLiteTooltip", "Вимкнути все зайве"));
        ToolTip.SetTip(Loc_Settings_PresetBalanceBtn, LocalizationManager.GetString("Settings.PresetBalanceTooltip", "Оптимальний набір функцій"));
        ToolTip.SetTip(Loc_Settings_PresetUltraBtn, LocalizationManager.GetString("Settings.PresetUltraTooltip", "Увімкнути всі фічі (Комбайн)"));

        Loc_Settings_ModModpacksTitle.Text = LocalizationManager.GetString("Settings.ModModpacksTitle", "Вкладка «Збірки»");
        Loc_Settings_ModModpacksDesc.Text = LocalizationManager.GetString("Settings.ModModpacksDesc", "Відображає розділ створення та гри з модовими збірками");
        Loc_Settings_ModModsTitle.Text = LocalizationManager.GetString("Settings.ModModsTitle", "Вкладка «Моди»");
        Loc_Settings_ModModsDesc.Text = LocalizationManager.GetString("Settings.ModModsDesc", "Вбудований завантажувач модифікацій, ресурспаків та шейдерів");
        Loc_Settings_ModServersTitle.Text = LocalizationManager.GetString("Settings.ModServersTitle", "Вкладка «Сервери»");
        Loc_Settings_ModServersDesc.Text = LocalizationManager.GetString("Settings.ModServersDesc", "Загальний моніторинг серверів (Плашка партнерів не вимикається)");
        Loc_Settings_ModGalleryTitle.Text = LocalizationManager.GetString("Settings.ModGalleryTitle", "Вкладка «Галерея»");
        Loc_Settings_ModGalleryDesc.Text = LocalizationManager.GetString("Settings.ModGalleryDesc", "Перегляд та управління скріншотами з гри");
        Loc_Settings_ModAITitle.Text = LocalizationManager.GetString("Settings.ModAITitle", "ШІ-Асистент (Agent C.L.)");
        Loc_Settings_ModAIDesc.Text = LocalizationManager.GetString("Settings.ModAIDesc", "Розумний аналіз помилок у вікні логів гри");
        Loc_Settings_ModFilesTitle.Text = LocalizationManager.GetString("Settings.ModFilesTitle", "Кнопка «Файли та Бекапи»");
        Loc_Settings_ModFilesDesc.Text = LocalizationManager.GetString("Settings.ModFilesDesc", "Швидкий доступ до папок та управління архівами світів");
        Loc_Settings_SubFilesMods.Text = LocalizationManager.GetString("Settings.SubFilesMods", "↳ Показувати функцію «Відкрити папку...»");
        Loc_Settings_SubFilesBackups.Text = LocalizationManager.GetString("Settings.SubFilesBackups", "↳ Показувати функцію «Менеджер світів (Backups)»");
        Loc_Settings_ModInfoTitle.Text = LocalizationManager.GetString("Settings.ModInfoTitle", "Кнопка «Інформація»");
        Loc_Settings_ModInfoDesc.Text = LocalizationManager.GetString("Settings.ModInfoDesc", "Меню з посиланнями на новини, Wiki, GitHub та подяки");
        Loc_Settings_SubInfoBug.Text = LocalizationManager.GetString("Settings.SubInfoBug", "↳ Показувати «Повідомити про баг»");
        Loc_Settings_SubInfoNews.Text = LocalizationManager.GetString("Settings.SubInfoNews", "↳ Показувати «Новини запускача»");
        Loc_Settings_SubInfoWiki.Text = LocalizationManager.GetString("Settings.SubInfoWiki", "↳ Показувати «Документація (Wiki)»");
        Loc_Settings_SubInfoGithub.Text = LocalizationManager.GetString("Settings.SubInfoGithub", "↳ Показувати «GitHub (Код)»");
        Loc_Settings_SubInfoCredits.Text = LocalizationManager.GetString("Settings.SubInfoCredits", "↳ Показувати «Подяки (Автори та Перекладачі)»");
        Loc_Settings_SubInfoSupport.Text = LocalizationManager.GetString("Settings.SubInfoSupport", "↳ Показувати кнопки підтримки та донатів");
        Loc_Settings_ModChangelogTitle.Text = LocalizationManager.GetString("Settings.ModChangelogTitle", "Блок «Що нового? (Changelog)»");
        Loc_Settings_ModChangelogDesc.Text = LocalizationManager.GetString("Settings.ModChangelogDesc", "Відображає список змін оновлень гри на головному екрані");
        Loc_Settings_ModActionsTitle.Text = LocalizationManager.GetString("Settings.ModActionsTitle", "Блок «Останні дії»");
        Loc_Settings_ModActionsDesc.Text = LocalizationManager.GetString("Settings.ModActionsDesc", "Відображає історію запусків та дій на головному екрані");
        Loc_Settings_ModDiscordTitle.Text = LocalizationManager.GetString("Settings.ModDiscordTitle", "Discord RPC (Ігрова активність)");
        Loc_Settings_ModDiscordDesc.Text = LocalizationManager.GetString("Settings.ModDiscordDesc", "Відображає ваш статус та ігрову активність у профілі Discord");
        Loc_Settings_ModStatsTitle.Text = LocalizationManager.GetString("Settings.ModStatsTitle", "Функція Статистики");

        Loc_Settings_ThemeTitle.Text = LocalizationManager.GetString("Settings.ThemeTitle", "Тема інтерфейсу");
        Loc_Settings_ThemeDesc.Text = LocalizationManager.GetString("Settings.ThemeDesc", "Оберіть готовий стиль або створіть власний та поділіться ним");
        Loc_Settings_ThemeSection.Text = LocalizationManager.GetString("Settings.ThemeSection", "Колір секції");
        Loc_Settings_ThemeBg.Text = LocalizationManager.GetString("Settings.ThemeBg", "Колір фону");
        Loc_Settings_ThemeAccent.Text = LocalizationManager.GetString("Settings.ThemeAccent", "Додатковий колір");
        Loc_Settings_ThemeText.Text = LocalizationManager.GetString("Settings.ThemeText", "Колір тексту");
        Loc_Settings_ThemeBtn.Text = LocalizationManager.GetString("Settings.ThemeBtn", "Колір кнопки");
        Loc_Settings_ThemeImage.Text = LocalizationManager.GetString("Settings.ThemeImage", "Зображення фону");
        if (Background_imageButton != null) Background_imageButton.Content = LocalizationManager.GetString("Settings.FileBtn", "Файл...");
        if (Loc_TxtResetTheme != null) Loc_TxtResetTheme.Text = LocalizationManager.GetString("Settings.ResetBtn", "Скинути");
        if (Loc_Settings_ThemeCodeTitle != null) Loc_Settings_ThemeCodeTitle.Text = LocalizationManager.GetString("Settings.ThemeCodeTitle", "Код теми (Для головного вікна)");
        if (Loc_BtnCopyTheme != null) Loc_BtnCopyTheme.Content = LocalizationManager.GetString("Settings.CopyBtn", "Копіювати");
        if (Loc_BtnPasteTheme != null) Loc_BtnPasteTheme.Content = LocalizationManager.GetString("Settings.PasteBtn", "Вставити");

        Loc_Settings_LoadScreenTitle.Text = LocalizationManager.GetString("Settings.LoadScreenTitle", "Завантажувальний екран");
        Loc_Settings_LoadScreenDesc.Text = LocalizationManager.GetString("Settings.LoadScreenDesc", "Налаштуйте вигляд вікна запуску (Splash Screen) та поділіться своїм стилем");
        if (Loc_Settings_LoadScreenBg != null) Loc_Settings_LoadScreenBg.Text = LocalizationManager.GetString("Settings.LoadScreenBg", "Зображення фону");
        if (Loc_Settings_LoadScreenColor != null) Loc_Settings_LoadScreenColor.Text = LocalizationManager.GetString("Settings.LoadScreenColor", "Колір смужки завантаження");
        if (Loc_Settings_LoadScreenPhrases != null) Loc_Settings_LoadScreenPhrases.Text = LocalizationManager.GetString("Settings.LoadScreenPhrases", "Кастомні фрази");
        if (LoadScreenBgButton != null) LoadScreenBgButton.Content = LocalizationManager.GetString("Settings.FileBtn", "Файл...");
        if (EditPhrasesButton != null) EditPhrasesButton.Content = LocalizationManager.GetString("Settings.TextBtn", "Текст...");
        if (Loc_TxtResetLoadScreen != null) Loc_TxtResetLoadScreen.Text = LocalizationManager.GetString("Settings.ResetBtn", "Скинути");
        if (Loc_Settings_LoadScreenCodeTitle != null) Loc_Settings_LoadScreenCodeTitle.Text = LocalizationManager.GetString("Settings.LoadScreenCodeTitle", "Код теми (Завантажувального екрану)");
        if (Loc_BtnCopyLoadScreen != null) Loc_BtnCopyLoadScreen.Content = LocalizationManager.GetString("Settings.CopyBtn", "Копіювати");
        if (Loc_BtnPasteLoadScreen != null) Loc_BtnPasteLoadScreen.Content = LocalizationManager.GetString("Settings.PasteBtn", "Вставити");

        if (Loc_Settings_GamepadTitle != null) Loc_Settings_GamepadTitle.Text = LocalizationManager.GetString("Gamepad.SettingsTitle", "Геймпад");
        if (Loc_Settings_GamepadDesc != null) Loc_Settings_GamepadDesc.Text = LocalizationManager.GetString("Gamepad.SettingsDesc", "Налаштування контролера, стилю іконок кнопок та перепризначення клавіш");
        if (Loc_Settings_GamepadUnknownBadge != null) Loc_Settings_GamepadUnknownBadge.Text = LocalizationManager.GetString("Gamepad.UnknownBadge", "Потрібне налаштування кнопок");
        if (Loc_Settings_GamepadGlyphTitle != null) Loc_Settings_GamepadGlyphTitle.Text = LocalizationManager.GetString("Gamepad.GlyphStyleTitle", "Стиль іконок кнопок");
        if (Loc_Settings_GamepadGlyphDesc != null) Loc_Settings_GamepadGlyphDesc.Text = LocalizationManager.GetString("Gamepad.GlyphStyleDesc", "Автоматично за типом контролера або примусовий вибір");
        if (Loc_Settings_GamepadDeadzoneTitle != null) Loc_Settings_GamepadDeadzoneTitle.Text = LocalizationManager.GetString("Gamepad.DeadzoneTitle", "Мертва зона стіка");
        if (Loc_Settings_GamepadDeadzoneDesc != null) Loc_Settings_GamepadDeadzoneDesc.Text = LocalizationManager.GetString("Gamepad.DeadzoneDesc", "Поріг відхилення лівого стіка для навігації (0.10–0.50)");
        if (Loc_Settings_GamepadScrollSpeedTitle != null) Loc_Settings_GamepadScrollSpeedTitle.Text = LocalizationManager.GetString("Gamepad.ScrollSpeedTitle", "Швидкість скролу правим стіком");
        if (Loc_Settings_GamepadScrollSpeedDesc != null) Loc_Settings_GamepadScrollSpeedDesc.Text = LocalizationManager.GetString("Gamepad.ScrollSpeedDesc", "Множник швидкості прокрутки списків і сторінок (0.5x–2.0x)");
        if (Loc_Settings_GamepadEmulationModeTitle != null) Loc_Settings_GamepadEmulationModeTitle.Text = LocalizationManager.GetString("Gamepad.EmulationModeTitle", "Емуляція клавіатури та миші у грі");
        if (Loc_Settings_GamepadEmulationModeDesc != null) Loc_Settings_GamepadEmulationModeDesc.Text = LocalizationManager.GetString("Gamepad.EmulationModeDesc", "Керування Minecraft із геймпада без встановлення модів (працює на Vanilla та історичних версіях)");
        if (Loc_Settings_GamepadLookSensitivityTitle != null) Loc_Settings_GamepadLookSensitivityTitle.Text = LocalizationManager.GetString("Gamepad.LookSensitivityTitle", "Чутливість камери (правий стік)");
        if (Loc_Settings_GamepadLookSensitivityDesc != null) Loc_Settings_GamepadLookSensitivityDesc.Text = LocalizationManager.GetString("Gamepad.LookSensitivityDesc", "Швидкість обертання камери в грі під час емуляції (0.2x–3.0x)");
        if (Loc_Settings_GamepadInvertYTitle != null) Loc_Settings_GamepadInvertYTitle.Text = LocalizationManager.GetString("Gamepad.InvertLookYTitle", "Інверсія осі Y камери");
        if (Loc_Settings_GamepadInvertYDesc != null) Loc_Settings_GamepadInvertYDesc.Text = LocalizationManager.GetString("Gamepad.InvertLookYDesc", "Інвертувати вертикальний напрямок огляду правим стіком");
        if (Loc_Settings_GamepadWaylandHint != null) Loc_Settings_GamepadWaylandHint.Text = LocalizationManager.GetString("Settings.GamepadWaylandHint", "На Linux із Wayland при запуску гри з емуляцією геймпада система може один раз показати вікно «Оприлюднення / Віддалене керування» — це стандартний запит xdg-desktop-portal для передачі віртуального вводу клавіатури та миші у гру.");
        if (Loc_Settings_GamepadCheatSheetTitle != null) Loc_Settings_GamepadCheatSheetTitle.Text = LocalizationManager.GetString("Gamepad.CheatSheetTitle", "Схема керування в Minecraft (емуляція)");
        if (Loc_Settings_GamepadBindingsTitle != null) Loc_Settings_GamepadBindingsTitle.Text = LocalizationManager.GetString("Gamepad.BindingsTitle", "Перепризначення кнопок");
        if (Loc_Settings_GamepadShowDirections != null) Loc_Settings_GamepadShowDirections.Text = LocalizationManager.GetString("Gamepad.ShowDirections", "Напрямки D-Pad");
        if (Loc_Settings_GamepadResetBtn != null) Loc_Settings_GamepadResetBtn.Text = LocalizationManager.GetString("Gamepad.ResetBtn", "Скинути за замовчуванням");
    }

    private void AttachGamepadService()
    {
        DetachGamepadService();
        _gamepadService = (Application.Current as App)?.ServiceProvider?.GetService(typeof(GamepadInputService)) as GamepadInputService;
        if (_gamepadService == null) return;

        _gamepadService.GamepadConnected += OnGamepadDeviceChanged;
        _gamepadService.GamepadDisconnected += OnGamepadDeviceChanged;
        _gamepadService.GlyphStyleChanged += OnGamepadGlyphStyleChanged;
        _gamepadService.RawInputCaptured += OnGamepadRawInputCaptured;
    }

    private void DetachGamepadService()
    {
        CancelCapture();
        if (_gamepadService == null) return;

        _gamepadService.GamepadConnected -= OnGamepadDeviceChanged;
        _gamepadService.GamepadDisconnected -= OnGamepadDeviceChanged;
        _gamepadService.GlyphStyleChanged -= OnGamepadGlyphStyleChanged;
        _gamepadService.RawInputCaptured -= OnGamepadRawInputCaptured;
        _gamepadService = null;
    }

    private void OnGamepadDeviceChanged(GamepadDeviceInfo _)
    {
        Dispatcher.UIThread.Post(RefreshGamepadSection);
    }

    private void OnGamepadGlyphStyleChanged(GamepadGlyphStyle _)
    {
        Dispatcher.UIThread.Post(RebuildGamepadBindingsRows);
    }

    private void OnGamepadRawInputCaptured(GamepadInputBinding binding)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_capturingAction.HasValue || _gamepadService == null) return;

            UiNavAction action = _capturingAction.Value;
            _capturingAction = null;

            GamepadDeviceInfo? device = _gamepadService.ActiveDevice;
            if (device != null)
            {
                _gamepadService.MappingConfig.SetBindingWithSwap(
                    device.ProfileKey,
                    action,
                    binding,
                    device.IsUnknownGamepad,
                    device.Name);
                _gamepadService.SaveMappingConfig();
            }

            RefreshGamepadSection();
        });
    }

    private void CancelCapture()
    {
        if (_capturingAction.HasValue)
        {
            _capturingAction = null;
        }
        _gamepadService?.CancelInputCapture();
    }

    private void GamepadExpandButton_Click(object? sender, RoutedEventArgs e)
    {
        _isGamepadExpanded = !_isGamepadExpanded;
        if (GamepadContentPanel != null) GamepadContentPanel.IsVisible = _isGamepadExpanded;
        if (GamepadChevronDown != null) GamepadChevronDown.IsVisible = !_isGamepadExpanded;
        if (GamepadChevronUp != null) GamepadChevronUp.IsVisible = _isGamepadExpanded;
        if (_isGamepadExpanded)
        {
            RefreshGamepadSection();
        }
        else
        {
            CancelCapture();
        }
    }

    private void RefreshGamepadSection()
    {
        if (GamepadWaylandHintBorder != null)
        {
            GamepadWaylandHintBorder.IsVisible = OperatingSystem.IsLinux();
        }
        if (GamepadGlyphComboBox == null || GamepadDeadzoneSlider == null || GamepadScrollSpeedSlider == null) return;

        _isUpdatingGamepadUi = true;
        try
        {
            GamepadMappingConfig config = _gamepadService?.MappingConfig ?? new GamepadMappingConfig();
            GamepadDeviceInfo? device = _gamepadService?.ActiveDevice;

            if (device != null)
            {
                GamepadDeviceNameText.Text = device.Name;
                GamepadDeviceTypeText.Text = device.GlyphStyle.ToString();
                GamepadUnknownBadge.IsVisible = device.IsUnknownGamepad;
                if (device.IsUnknownGamepad && GamepadShowDirectionsToggle.IsChecked != true)
                {
                    GamepadShowDirectionsToggle.IsChecked = true;
                }
            }
            else
            {
                GamepadDeviceNameText.Text = LocalizationManager.GetString("Gamepad.NotConnected", "Геймпад не підключено");
                GamepadDeviceTypeText.Text = LocalizationManager.GetString("Gamepad.NotConnectedHint", "Підключіть контролер, щоб налаштувати кнопки. Глобальні параметри доступні завжди.");
                GamepadUnknownBadge.IsVisible = false;
            }

            GamepadGlyphComboBox.ItemsSource = new[]
            {
                LocalizationManager.GetString("Gamepad.GlyphAuto", "Авто"),
                "Xbox",
                "PlayStation",
                "Nintendo"
            };
            GamepadGlyphComboBox.SelectedIndex = (int)config.GlyphOverride;

            GamepadDeadzoneSlider.Value = Math.Clamp(config.StickDeadzone, 0.10, 0.50);
            GamepadDeadzoneValueText.Text = GamepadDeadzoneSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);

            GamepadScrollSpeedSlider.Value = Math.Clamp(config.RightStickScrollSpeed, 0.5, 2.0);
            GamepadScrollSpeedValueText.Text = $"{GamepadScrollSpeedSlider.Value.ToString("0.0", CultureInfo.InvariantCulture)}x";

            if (GamepadEmulationModeComboBox != null)
            {
                GamepadEmulationModeComboBox.ItemsSource = new[]
                {
                    LocalizationManager.GetString("Gamepad.EmulationModeDisabled", "Вимкнено"),
                    LocalizationManager.GetString("Gamepad.EmulationModeVanillaHistorical", "Тільки для Vanilla та історичних версій"),
                    LocalizationManager.GetString("Gamepad.EmulationModeAll", "Для всіх версій")
                };
                GamepadEmulationModeComboBox.SelectedIndex = (int)SettingsManager.Default.GamepadEmulationMode;
            }

            if (GamepadLookSensitivitySlider != null && GamepadLookSensitivityValueText != null)
            {
                GamepadLookSensitivitySlider.Value = Math.Clamp(SettingsManager.Default.GamepadLookSensitivity, 0.2, 3.0);
                GamepadLookSensitivityValueText.Text = $"{GamepadLookSensitivitySlider.Value.ToString("0.0", CultureInfo.InvariantCulture)}x";
            }

            if (GamepadInvertLookYToggle != null)
            {
                GamepadInvertLookYToggle.IsChecked = SettingsManager.Default.GamepadInvertLookY;
            }
        }
        finally
        {
            _isUpdatingGamepadUi = false;
        }

        RebuildGamepadBindingsRows();
        RebuildGamepadCheatSheetRows();
    }

    private void RebuildGamepadBindingsRows()
    {
        if (GamepadBindingsHost == null) return;

        GamepadBindingsHost.Children.Clear();

        GamepadDeviceInfo? device = _gamepadService?.ActiveDevice;
        GamepadMappingConfig config = _gamepadService?.MappingConfig ?? new GamepadMappingConfig();
        GamepadProfile? profile = device != null ? config.FindProfile(device.Guid, device.Name) : null;
        GamepadGlyphStyle activeGlyphStyle = _gamepadService?.CurrentGlyphStyle
            ?? config.ResolveGlyphStyle(device?.GlyphStyle ?? GamepadGlyphStyle.Xbox);

        var actions = new List<UiNavAction>(CoreRemapActions);
        if ((device?.IsUnknownGamepad ?? false) || GamepadShowDirectionsToggle?.IsChecked == true)
        {
            actions.AddRange(DirectionRemapActions);
        }

        for (int i = 0; i < actions.Count; i++)
        {
            UiNavAction action = actions[i];
            GamepadInputBinding? customBinding = null;
            profile?.Bindings.TryGetValue(action, out customBinding);

            bool isCapturingThis = _capturingAction == action;

            var rowBorder = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 7)
            };
            rowBorder.Bind(Border.BackgroundProperty, this.GetResourceObservable("MainBackgroundBrush"));
            rowBorder.Bind(Border.BorderBrushProperty, this.GetResourceObservable("SubtleBorderBrush"));

            var rowGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto")
            };

            string badgeGlyph = ResolveActionBadgeGlyph(action, customBinding, activeGlyphStyle);
            var glyphBorder = new Border
            {
                MinWidth = 52,
                Height = 28,
                Padding = new Thickness(8, 0),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center
            };
            glyphBorder.Bind(Border.BackgroundProperty, this.GetResourceObservable("MainBackgroundButton"));
            glyphBorder.Bind(Border.BorderBrushProperty, this.GetResourceObservable("SubtleBorderBrush"));

            var glyphText = new TextBlock
            {
                Text = badgeGlyph,
                FontSize = 12,
                FontWeight = FontWeight.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            glyphText.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("MainForegroundBrush"));
            glyphBorder.Child = glyphText;
            Grid.SetColumn(glyphBorder, 0);
            rowGrid.Children.Add(glyphBorder);

            var actionLabel = new TextBlock
            {
                Text = GetActionDisplayName(action),
                FontSize = 13,
                FontWeight = FontWeight.Medium,
                Margin = new Thickness(12, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            actionLabel.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("MainForegroundBrush"));
            Grid.SetColumn(actionLabel, 1);
            rowGrid.Children.Add(actionLabel);

            var bindingText = new TextBlock
            {
                Text = customBinding != null
                    ? customBinding.ToDisplayString()
                    : LocalizationManager.GetString("Gamepad.DefaultBinding", "За замовчуванням"),
                FontSize = 12,
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            bindingText.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("MutedForegroundBrush"));
            Grid.SetColumn(bindingText, 2);
            rowGrid.Children.Add(bindingText);

            var assignBtn = new Button
            {
                Content = isCapturingThis
                    ? LocalizationManager.GetString("Gamepad.PressButton", "Натисніть кнопку...")
                    : LocalizationManager.GetString("Gamepad.AssignBtn", "Призначити"),
                Height = 30,
                MinWidth = 135,
                Padding = new Thickness(12, 0),
                CornerRadius = new CornerRadius(6),
                IsEnabled = device != null,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            assignBtn.Bind(
                Button.BackgroundProperty,
                this.GetResourceObservable(isCapturingThis ? "MainBackgroundProgressBar" : "MainBackgroundButton"));
            assignBtn.Bind(Button.ForegroundProperty, this.GetResourceObservable("MainForegroundBrush"));

            UiNavAction capturedAction = action;
            assignBtn.Click += (_, _) =>
            {
                if (_gamepadService == null) return;

                if (_capturingAction == capturedAction)
                {
                    CancelCapture();
                    RebuildGamepadBindingsRows();
                    return;
                }

                _capturingAction = capturedAction;
                _gamepadService.BeginInputCapture();
                RebuildGamepadBindingsRows();
            };

            Grid.SetColumn(assignBtn, 3);
            rowGrid.Children.Add(assignBtn);

            rowBorder.Child = rowGrid;
            GamepadBindingsHost.Children.Add(rowBorder);
        }
    }

    private static string ResolveActionBadgeGlyph(
        UiNavAction action,
        GamepadInputBinding? customBinding,
        GamepadGlyphStyle activeGlyphStyle)
    {
        if (customBinding != null)
        {
            if (customBinding.Kind == GamepadInputBindingKind.GamepadButton)
            {
                UiNavAction mappedAction = ButtonMaskToAction((GamepadButtonMask)customBinding.Code);
                if (mappedAction != UiNavAction.None)
                {
                    return FormatActionGlyph(mappedAction, activeGlyphStyle);
                }
            }
            return customBinding.ToDisplayString();
        }

        return FormatActionGlyph(action, activeGlyphStyle);
    }

    private static string FormatActionGlyph(UiNavAction action, GamepadGlyphStyle style) => action switch
    {
        UiNavAction.Up => "↑",
        UiNavAction.Down => "↓",
        UiNavAction.Left => "←",
        UiNavAction.Right => "→",
        _ => GamepadGlyphMapper.GetGlyph(style, action)
    };

    private static UiNavAction ButtonMaskToAction(GamepadButtonMask mask) => mask switch
    {
        GamepadButtonMask.DpadUp => UiNavAction.Up,
        GamepadButtonMask.DpadDown => UiNavAction.Down,
        GamepadButtonMask.DpadLeft => UiNavAction.Left,
        GamepadButtonMask.DpadRight => UiNavAction.Right,
        GamepadButtonMask.South => UiNavAction.Confirm,
        GamepadButtonMask.East => UiNavAction.Back,
        GamepadButtonMask.West => UiNavAction.Secondary,
        GamepadButtonMask.North => UiNavAction.Tertiary,
        GamepadButtonMask.LeftShoulder => UiNavAction.TabPrev,
        GamepadButtonMask.RightShoulder => UiNavAction.TabNext,
        GamepadButtonMask.Start => UiNavAction.Submit,
        _ => UiNavAction.None
    };

    private static string GetActionDisplayName(UiNavAction action) => action switch
    {
        UiNavAction.Confirm => LocalizationManager.GetString("Gamepad.ActionConfirm", "Підтвердити"),
        UiNavAction.Back => LocalizationManager.GetString("Gamepad.ActionBack", "Назад / Закрити"),
        UiNavAction.Secondary => LocalizationManager.GetString("Gamepad.ActionSecondary", "Стерти"),
        UiNavAction.Tertiary => LocalizationManager.GetString("Gamepad.ActionTertiary", "Пробіл"),
        UiNavAction.TabPrev => LocalizationManager.GetString("Gamepad.ActionTabPrev", "Попередня вкладка / Розкладка"),
        UiNavAction.TabNext => LocalizationManager.GetString("Gamepad.ActionTabNext", "Наступна вкладка / Розкладка"),
        UiNavAction.Submit => LocalizationManager.GetString("Gamepad.ActionSubmit", "Готово / Меню"),
        UiNavAction.Up => LocalizationManager.GetString("Gamepad.ActionUp", "Вгору"),
        UiNavAction.Down => LocalizationManager.GetString("Gamepad.ActionDown", "Вниз"),
        UiNavAction.Left => LocalizationManager.GetString("Gamepad.ActionLeft", "Вліво"),
        UiNavAction.Right => LocalizationManager.GetString("Gamepad.ActionRight", "Вправо"),
        _ => action.ToString()
    };

    private void GamepadGlyphComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingGamepadUi || _gamepadService == null || GamepadGlyphComboBox == null) return;
        int idx = GamepadGlyphComboBox.SelectedIndex;
        if (idx < 0 || idx > 3) return;

        _gamepadService.MappingConfig.GlyphOverride = (GamepadGlyphOverride)idx;
        _gamepadService.SaveMappingConfig();
        RebuildGamepadBindingsRows();
        RebuildGamepadCheatSheetRows();
    }

    private void GamepadDeadzoneSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (GamepadDeadzoneValueText != null)
        {
            GamepadDeadzoneValueText.Text = e.NewValue.ToString("0.00", CultureInfo.InvariantCulture);
        }
        if (_isUpdatingGamepadUi || _gamepadService == null) return;

        _gamepadService.MappingConfig.StickDeadzone = (float)Math.Round(e.NewValue, 2);
        _gamepadService.SaveMappingConfig();
    }

    private void GamepadScrollSpeedSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (GamepadScrollSpeedValueText != null)
        {
            GamepadScrollSpeedValueText.Text = $"{e.NewValue.ToString("0.0", CultureInfo.InvariantCulture)}x";
        }
        if (_isUpdatingGamepadUi || _gamepadService == null) return;

        _gamepadService.MappingConfig.RightStickScrollSpeed = Math.Round(e.NewValue, 1);
        _gamepadService.SaveMappingConfig();
    }

    private void GamepadEmulationModeComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingGamepadUi || GamepadEmulationModeComboBox == null) return;
        int idx = GamepadEmulationModeComboBox.SelectedIndex;
        if (idx < 0 || idx > 2) return;

        SettingsManager.Default.GamepadEmulationMode = (CL.Core.Models.GamepadEmulationMode)idx;
        SettingsManager.Save();
    }

    private void GamepadLookSensitivitySlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (GamepadLookSensitivityValueText != null)
        {
            GamepadLookSensitivityValueText.Text = $"{e.NewValue.ToString("0.0", CultureInfo.InvariantCulture)}x";
        }
        if (_isUpdatingGamepadUi) return;

        SettingsManager.Default.GamepadLookSensitivity = Math.Round(e.NewValue, 1);
        SettingsManager.Save();
    }

    private void GamepadInvertLookYToggle_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (_isUpdatingGamepadUi || GamepadInvertLookYToggle == null) return;

        SettingsManager.Default.GamepadInvertLookY = GamepadInvertLookYToggle.IsChecked == true;
        SettingsManager.Save();
    }

    private void GamepadCheatSheetExpandButton_Click(object? sender, RoutedEventArgs e)
    {
        if (GamepadCheatSheetHost == null) return;
        bool next = !GamepadCheatSheetHost.IsVisible;
        GamepadCheatSheetHost.IsVisible = next;
        if (GamepadCheatSheetChevronDown != null) GamepadCheatSheetChevronDown.IsVisible = !next;
        if (GamepadCheatSheetChevronUp != null) GamepadCheatSheetChevronUp.IsVisible = next;
    }

    private void RebuildGamepadCheatSheetRows()
    {
        if (GamepadCheatSheetHost == null) return;
        GamepadCheatSheetHost.Children.Clear();

        GamepadDeviceInfo? device = _gamepadService?.ActiveDevice;
        GamepadMappingConfig config = _gamepadService?.MappingConfig ?? new GamepadMappingConfig();
        GamepadGlyphStyle style = _gamepadService?.CurrentGlyphStyle
            ?? config.ResolveGlyphStyle(device?.GlyphStyle ?? GamepadGlyphStyle.Xbox);

        (string btnA, string btnB, string btnX, string btnY, string lb, string rb, string lt, string rt, string start, string back) = style switch
        {
            GamepadGlyphStyle.PlayStation => ("Cross", "Circle", "Square", "Triangle", "L1", "R1", "L2", "R2", "Options", "Share"),
            GamepadGlyphStyle.Nintendo => ("B", "A", "Y", "X", "L", "R", "ZL", "ZR", "+", "-"),
            _ => ("A", "B", "X", "Y", "LB", "RB", "LT", "RT", "Start", "Back")
        };

        var entries = new (string Control, string Action)[]
        {
            (LocalizationManager.GetString("Gamepad.ControlLeftStick", "Лівий стік"), LocalizationManager.GetString("Gamepad.McMove", "Рух (WASD)")),
            (LocalizationManager.GetString("Gamepad.ControlRightStick", "Правий стік"), LocalizationManager.GetString("Gamepad.McLook", "Камера / Курсор")),
            ($"{rt} / {lt}", LocalizationManager.GetString("Gamepad.McAttackUse", "Ламати / Ставити блок")),
            ($"{rb} / {lb}", LocalizationManager.GetString("Gamepad.McHotbar", "Перемикання слотів хотбару")),
            (btnA, LocalizationManager.GetString("Gamepad.McJump", "Стрибок (Space)")),
            (btnB, LocalizationManager.GetString("Gamepad.McSneak", "Присідання (Shift)")),
            (btnX, LocalizationManager.GetString("Gamepad.McInventory", "Інвентар (E)")),
            (btnY, LocalizationManager.GetString("Gamepad.McDrop", "Викинути предмет (Q)")),
            (start, LocalizationManager.GetString("Gamepad.McPause", "Пауза (Esc)")),
            (back, LocalizationManager.GetString("Gamepad.McPlayerList", "Список гравців (Tab)")),
            ("R3", LocalizationManager.GetString("Gamepad.McCamera", "Зміна камери (F5)")),
            (LocalizationManager.GetString("Gamepad.ControlDpad", "Хрестовина"), LocalizationManager.GetString("Gamepad.McArrows", "Стрілки клавіатури"))
        };

        foreach ((string control, string action) in entries)
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("140,*")
            };

            var badge = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 4),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            badge.Bind(Border.BackgroundProperty, badge.GetResourceObservable("MainBackgroundButton"));

            var controlText = new TextBlock
            {
                Text = control,
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            controlText.Bind(TextBlock.ForegroundProperty, controlText.GetResourceObservable("MainForegroundBrush"));
            badge.Child = controlText;

            var actionText = new TextBlock
            {
                Text = action,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(10, 0, 0, 0)
            };
            actionText.Bind(TextBlock.ForegroundProperty, actionText.GetResourceObservable("MutedForegroundBrush"));

            Grid.SetColumn(badge, 0);
            Grid.SetColumn(actionText, 1);
            grid.Children.Add(badge);
            grid.Children.Add(actionText);
            GamepadCheatSheetHost.Children.Add(grid);
        }
    }

    private void GamepadShowDirectionsToggle_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (_isUpdatingGamepadUi) return;
        RebuildGamepadBindingsRows();
    }

    private void GamepadResetButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_gamepadService == null) return;

        CancelCapture();
        if (_gamepadService.ActiveDevice is { } device)
        {
            _gamepadService.MappingConfig.RemoveProfile(device.ProfileKey);
        }

        _gamepadService.MappingConfig.GlyphOverride = GamepadGlyphOverride.Auto;
        _gamepadService.MappingConfig.StickDeadzone = 0.25f;
        _gamepadService.MappingConfig.RightStickScrollSpeed = 1.0;
        _gamepadService.SaveMappingConfig();
        RefreshGamepadSection();
    }

    public void StartTourButton_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is CL_Main mainWin)
        {
            mainWin.StartOnboardingTour();
        }
    }
}
