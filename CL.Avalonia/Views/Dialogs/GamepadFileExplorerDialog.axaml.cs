using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CL.Core.Input;
using CL.Core.Platform;
using CL.Core.Services;
using CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;
using CL_CLegendary_Launcher_.Avalonia.Services;

namespace CL_CLegendary_Launcher_.Avalonia.Views.Dialogs;

public partial class GamepadFileExplorerDialog : Window, IGamepadActionInterceptor
{
    private readonly string _startFolder;
    private readonly GamepadInputService? _gamepadService;
    private string _currentDirectory = string.Empty;
    private string? _clipboardPath;
    private bool _suppressQuickPlaceSelection;
    private bool _isRenameMode;
    private string? _pendingTargetPath;

    public GamepadFileExplorerDialog()
        : this(PlatformPaths.DefaultLauncherPath())
    {
    }

    public GamepadFileExplorerDialog(string startFolder)
    {
        InitializeComponent();
        this.EnableAutoMemoryCleanup();

        _startFolder = ResolveStartFolder(startFolder);
        _gamepadService = (Application.Current as App)?.ServiceProvider?.GetService(typeof(GamepadInputService)) as GamepadInputService;
        if (_gamepadService != null)
        {
            _gamepadService.GlyphStyleChanged += OnGlyphStyleChanged;
        }

        ApplyLocalization();
        LoadQuickPlaces();
        LoadDirectory(_startFolder, focusFirstEntry: false);

        EntriesListBox.AddHandler(KeyDownEvent, OnEntriesListKeyDown, RoutingStrategies.Tunnel);

        Opened += OnDialogOpened;
        Closed += OnDialogClosed;
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        EntriesListBox.RemoveHandler(KeyDownEvent, OnEntriesListKeyDown);
        if (_gamepadService != null)
        {
            _gamepadService.GlyphStyleChanged -= OnGlyphStyleChanged;
        }
    }

    private void OnGlyphStyleChanged(GamepadGlyphStyle _)
    {
        Dispatcher.UIThread.Post(UpdateGamepadHints);
    }

    private void OnDialogOpened(object? sender, EventArgs e)
    {
        FocusEntriesList();
    }

    private static string ResolveStartFolder(string? folder)
    {
        if (!string.IsNullOrWhiteSpace(folder))
        {
            try
            {
                Directory.CreateDirectory(folder);
                return Path.GetFullPath(folder);
            }
            catch
            {
            }
        }

        string launcherPath = SettingsManager.Default.PathLacunher;
        if (string.IsNullOrWhiteSpace(launcherPath))
        {
            launcherPath = PlatformPaths.DefaultLauncherPath();
        }
        return launcherPath;
    }

    private void ApplyLocalization()
    {
        string title = LocalizationManager.GetString("FileExplorer.Title", "Провідник файлів");
        Title = title;
        TitleTextBlock.Text = title;
        PlacesHeaderTextBlock.Text = LocalizationManager.GetString("FilePicker.Places", "Швидкий доступ");
        SearchTextBox.PlaceholderText = LocalizationManager.GetString("FilePicker.SearchPlaceholder", "Пошук за назвою...");
        ToolTip.SetTip(ClearSearchButton, LocalizationManager.GetString("FilePicker.ClearSearch", "Очистити фільтр"));
        UpButtonTextBlock.Text = LocalizationManager.GetString("FilePicker.Up", "Вгору");
        ActionsButtonTextBlock.Text = LocalizationManager.GetString("FileExplorer.Actions", "Дії");
        EmptyFolderTextBlock.Text = LocalizationManager.GetString("FilePicker.EmptyFolder", "Папка порожня");
        OpenInOsButtonText.Text = LocalizationManager.GetString("FileExplorer.OpenInOs", "Відкрити в ОС");
        CloseFooterButtonText.Text = LocalizationManager.GetString("FileExplorer.Close", "Закрити");

        ActionMenuTitleTextBlock.Text = LocalizationManager.GetString("FileExplorer.Actions", "Дії");
        MenuNewFolderButton.Content = LocalizationManager.GetString("FileExplorer.NewFolder", "Нова папка");
        MenuRenameButton.Content = LocalizationManager.GetString("FileExplorer.Rename", "Перейменувати");
        MenuCopyButton.Content = LocalizationManager.GetString("FileExplorer.Copy", "Копіювати");
        MenuPasteButton.Content = LocalizationManager.GetString("FileExplorer.Paste", "Вставити");
        MenuDeleteButton.Content = LocalizationManager.GetString("FileExplorer.Delete", "Видалити");
        MenuCancelButton.Content = LocalizationManager.GetString("FilePicker.Cancel", "Скасувати");

        NameCancelButton.Content = LocalizationManager.GetString("FilePicker.Cancel", "Скасувати");
        NameConfirmButton.Content = LocalizationManager.GetString("FileExplorer.Confirm", "Підтвердити");
        ConfirmDeleteTitleTextBlock.Text = LocalizationManager.GetString("FileExplorer.ConfirmDeleteTitle", "Підтвердження видалення");
        DeleteCancelButton.Content = LocalizationManager.GetString("FilePicker.Cancel", "Скасувати");
        DeleteConfirmButton.Content = LocalizationManager.GetString("FileExplorer.Delete", "Видалити");
        PreviewCloseButton.Content = LocalizationManager.GetString("FileExplorer.Close", "Закрити");

        UpdateGamepadHints();
    }

    private void UpdateGamepadHints()
    {
        GamepadGlyphStyle style = _gamepadService?.CurrentGlyphStyle ?? GamepadGlyphStyle.Xbox;
        GamepadDeviceInfo? device = _gamepadService?.ActiveDevice;
        bool isUnknown = device?.IsUnknownGamepad ?? false;
        GamepadProfile? profile = device != null
            ? _gamepadService?.MappingConfig.FindProfile(device.Guid, device.Name)
            : null;

        string Glyph(UiNavAction action) =>
            GamepadGlyphMapper.ResolveActionGlyph(action, profile, isUnknown, style);

        string openLabel = LocalizationManager.GetString("FileExplorer.HintOpen", "Відкрити");
        string upLabel = LocalizationManager.GetString("FileExplorer.HintUp", "Вгору");
        string actionsLabel = LocalizationManager.GetString("FileExplorer.HintActions", "Дії");
        string searchLabel = LocalizationManager.GetString("FileExplorer.HintSearch", "Пошук");
        string switchLabel = LocalizationManager.GetString("FileExplorer.HintSwitchPane", "Панель");

        HintsTextBlock.Text =
            $"{Glyph(UiNavAction.Confirm)} {openLabel}  •  " +
            $"{Glyph(UiNavAction.Back)} {upLabel}  •  " +
            $"{Glyph(UiNavAction.Secondary)} {actionsLabel}  •  " +
            $"{Glyph(UiNavAction.Tertiary)} {searchLabel}  •  " +
            $"{Glyph(UiNavAction.TabPrev)}/{Glyph(UiNavAction.TabNext)} {switchLabel}";
    }

    private void LoadQuickPlaces()
    {
        string launcherPath = SettingsManager.Default.PathLacunher;
        if (string.IsNullOrWhiteSpace(launcherPath))
        {
            launcherPath = PlatformPaths.DefaultLauncherPath();
        }

        string startLabel = Path.GetFileName(_startFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(startLabel))
        {
            startLabel = LocalizationManager.GetString("FileExplorer.StartFolder", "Стартова папка");
        }

        IReadOnlyList<QuickPlaceItem> items = GamepadFileBrowserLogic.BuildQuickPlaces(
            launcherPath,
            key => LocalizationManager.GetString(key, string.Empty),
            _startFolder,
            startLabel);

        QuickPlacesListBox.ItemsSource = items
            .Select(i => new QuickPlaceRow(i.Label, i.Path, i.Kind))
            .ToList();
    }

    private void LoadDirectory(string path, bool focusFirstEntry, string? selectEntryPath = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;

        _currentDirectory = path;
        CurrentPathTextBlock.Text = path;
        UpButton.IsEnabled = GamepadFileBrowserLogic.GetParentDirectory(path) != null;

        IReadOnlyList<FileBrowserEntry> entries = GamepadFileBrowserLogic.ListEntries(
            path,
            foldersOnly: false,
            allowedExtensions: null,
            SearchTextBox.Text);

        List<FileEntryRow> rows = entries.Select(e => new FileEntryRow(e)).ToList();
        EntriesListBox.ItemsSource = rows;
        EmptyFolderTextBlock.IsVisible = rows.Count == 0;

        if (rows.Count > 0)
        {
            int targetIdx = 0;
            if (!string.IsNullOrWhiteSpace(selectEntryPath))
            {
                StringComparison cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                int found = rows.FindIndex(r => string.Equals(r.FullPath, selectEntryPath, cmp));
                if (found >= 0) targetIdx = found;
            }
            EntriesListBox.SelectedIndex = targetIdx;
        }

        SyncQuickPlaceHighlight(path);

        if (focusFirstEntry)
        {
            FocusEntriesList();
        }
    }

    private void FocusEntriesList()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (EntriesListBox.ItemCount > 0)
            {
                int idx = EntriesListBox.SelectedIndex >= 0 && EntriesListBox.SelectedIndex < EntriesListBox.ItemCount
                    ? EntriesListBox.SelectedIndex
                    : 0;
                EntriesListBox.SelectedIndex = idx;
                EntriesListBox.ScrollIntoView(idx);
                Control? container = EntriesListBox.ContainerFromIndex(idx);
                if (container != null)
                {
                    TopLevel.GetTopLevel(this)?.FocusManager?.Focus(container, NavigationMethod.Directional, KeyModifiers.None);
                    return;
                }
            }

            TopLevel.GetTopLevel(this)?.FocusManager?.Focus(
                UpButton.IsEnabled ? UpButton : ActionsButton,
                NavigationMethod.Directional,
                KeyModifiers.None);
        }, DispatcherPriority.Loaded);
    }

    private void FocusQuickPlacesList()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (QuickPlacesListBox.ItemCount > 0)
            {
                int idx = QuickPlacesListBox.SelectedIndex >= 0 && QuickPlacesListBox.SelectedIndex < QuickPlacesListBox.ItemCount
                    ? QuickPlacesListBox.SelectedIndex
                    : 0;
                QuickPlacesListBox.SelectedIndex = idx;
                QuickPlacesListBox.ScrollIntoView(idx);
                Control? container = QuickPlacesListBox.ContainerFromIndex(idx);
                if (container != null)
                {
                    TopLevel.GetTopLevel(this)?.FocusManager?.Focus(container, NavigationMethod.Directional, KeyModifiers.None);
                }
            }
        }, DispatcherPriority.Loaded);
    }

    private void FocusControl(Control control)
    {
        Dispatcher.UIThread.Post(() =>
        {
            TopLevel.GetTopLevel(this)?.FocusManager?.Focus(control, NavigationMethod.Directional, KeyModifiers.None);
        }, DispatcherPriority.Loaded);
    }

    private void SyncQuickPlaceHighlight(string path)
    {
        if (QuickPlacesListBox.ItemsSource is not IEnumerable<QuickPlaceRow> rows) return;

        _suppressQuickPlaceSelection = true;
        try
        {
            StringComparison cmp = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            QuickPlaceRow? match = rows.FirstOrDefault(r => string.Equals(r.Path, path, cmp));
            QuickPlacesListBox.SelectedItem = match;
        }
        finally
        {
            _suppressQuickPlaceSelection = false;
        }
    }

    private void NavigateUp(bool focusFirstEntry = false)
    {
        string? parent = GamepadFileBrowserLogic.GetParentDirectory(_currentDirectory);
        if (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent))
        {
            LoadDirectory(parent, focusFirstEntry);
        }
    }

    private void ShowStatus(string? message)
    {
        StatusTextBlock.Text = message ?? string.Empty;
        StatusTextBlock.IsVisible = !string.IsNullOrWhiteSpace(message);
    }

    private bool HasOpenOverlay() =>
        ActionMenuOverlay.IsVisible ||
        NameInputOverlay.IsVisible ||
        ConfirmDeleteOverlay.IsVisible ||
        TextPreviewOverlay.IsVisible;

    private void OpenOverlay(Border overlay, Control initialFocus)
    {
        ActionMenuOverlay.IsVisible = false;
        NameInputOverlay.IsVisible = false;
        ConfirmDeleteOverlay.IsVisible = false;
        TextPreviewOverlay.IsVisible = false;

        MainContentGrid.IsEnabled = false;
        overlay.IsVisible = true;
        FocusControl(initialFocus);
    }

    private void CloseAllOverlays(bool restoreListFocus = true)
    {
        ActionMenuOverlay.IsVisible = false;
        NameInputOverlay.IsVisible = false;
        ConfirmDeleteOverlay.IsVisible = false;
        TextPreviewOverlay.IsVisible = false;
        MainContentGrid.IsEnabled = true;

        if (restoreListFocus)
        {
            FocusEntriesList();
        }
    }

    public bool HandleGamepadAction(UiNavAction action)
    {
        if (TextPreviewOverlay.IsVisible || ConfirmDeleteOverlay.IsVisible || NameInputOverlay.IsVisible)
        {
            if (action == UiNavAction.Back)
            {
                _pendingTargetPath = null;
                CloseAllOverlays();
                return true;
            }
            return false;
        }

        if (ActionMenuOverlay.IsVisible)
        {
            if (action == UiNavAction.Back || action == UiNavAction.Secondary)
            {
                CloseAllOverlays();
                return true;
            }
            return false;
        }

        switch (action)
        {
            case UiNavAction.Secondary:
                OpenActionMenu();
                return true;

            case UiNavAction.Tertiary:
                GamepadKeyboardDialog.OpenForTextBox(SearchTextBox);
                return true;

            case UiNavAction.TabPrev:
                FocusQuickPlacesList();
                return true;

            case UiNavAction.TabNext:
                FocusEntriesList();
                return true;

            case UiNavAction.Back:
                if (GamepadFileBrowserLogic.GetParentDirectory(_currentDirectory) != null)
                {
                    NavigateUp(focusFirstEntry: true);
                    return true;
                }
                return false;

            default:
                return false;
        }
    }

    private void ActivateEntry(FileEntryRow row, bool fromKeyboardOrGamepad)
    {
        if (row.IsDirectory)
        {
            LoadDirectory(row.FullPath, focusFirstEntry: fromKeyboardOrGamepad);
            return;
        }

        if (GamepadFileBrowserLogic.IsPreviewableTextFile(row.FullPath))
        {
            string? text = GamepadFileBrowserLogic.ReadTextPreview(row.FullPath);
            if (text != null)
            {
                PreviewTitleTextBlock.Text = row.Name;
                PreviewContentTextBlock.Text = text;
                PreviewScrollViewer.Offset = Vector.Zero;
                OpenOverlay(TextPreviewOverlay, PreviewCloseButton);
                return;
            }
        }

        try
        {
            UrlOpener.Open(row.FullPath);
            ShowStatus(null);
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message);
        }
    }

    private void OpenActionMenu()
    {
        if (HasOpenOverlay()) return;

        bool hasSelection = EntriesListBox.SelectedItem is FileEntryRow;
        MenuRenameButton.IsEnabled = hasSelection;
        MenuCopyButton.IsEnabled = hasSelection;
        MenuDeleteButton.IsEnabled = hasSelection;
        MenuPasteButton.IsEnabled = !string.IsNullOrWhiteSpace(_clipboardPath) &&
            (File.Exists(_clipboardPath) || Directory.Exists(_clipboardPath));

        OpenOverlay(ActionMenuOverlay, MenuNewFolderButton);
    }

    private void OpenNamePrompt(bool isRename, FileEntryRow? target)
    {
        _isRenameMode = isRename;
        _pendingTargetPath = target?.FullPath;
        NameInputTitleTextBlock.Text = isRename
            ? LocalizationManager.GetString("FileExplorer.NamePromptRename", "Нове ім'я:")
            : LocalizationManager.GetString("FileExplorer.NamePromptNewFolder", "Назва нової папки:");
        NameInputTextBox.Text = isRename && target != null ? target.Name : string.Empty;
        OpenOverlay(NameInputOverlay, NameInputTextBox);
    }

    private void SubmitNamePrompt()
    {
        string entered = NameInputTextBox.Text ?? string.Empty;
        FileOperationResult result = _isRenameMode && !string.IsNullOrWhiteSpace(_pendingTargetPath)
            ? GamepadFileBrowserLogic.RenameEntry(_pendingTargetPath, entered)
            : GamepadFileBrowserLogic.CreateDirectory(_currentDirectory, entered);

        _pendingTargetPath = null;
        CloseAllOverlays(restoreListFocus: false);
        if (!result.Success)
        {
            ShowStatus(result.ErrorMessage);
            FocusEntriesList();
            return;
        }

        ShowStatus(null);
        LoadDirectory(_currentDirectory, focusFirstEntry: true, selectEntryPath: result.ResultPath);
    }

    private void Header_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void QuickPlacesListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressQuickPlaceSelection) return;
        if (QuickPlacesListBox.SelectedItem is QuickPlaceRow row)
        {
            LoadDirectory(row.Path, focusFirstEntry: false);
        }
    }

    private void QuickPlacesListBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if ((e.Key == Key.Enter || e.Key == Key.Space) && QuickPlacesListBox.SelectedItem is QuickPlaceRow row)
        {
            e.Handled = true;
            LoadDirectory(row.Path, focusFirstEntry: true);
        }
    }

    private void QuickPlacesListBox_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (QuickPlacesListBox.SelectedItem is QuickPlaceRow row)
        {
            LoadDirectory(row.Path, focusFirstEntry: true);
        }
    }

    private void OnEntriesListKeyDown(object? sender, KeyEventArgs e)
    {
        if (HasOpenOverlay()) return;

        if ((e.Key == Key.Enter || e.Key == Key.Space) && EntriesListBox.SelectedItem is FileEntryRow row)
        {
            e.Handled = true;
            ActivateEntry(row, fromKeyboardOrGamepad: true);
        }
        else if (e.Key == Key.Back)
        {
            e.Handled = true;
            NavigateUp(focusFirstEntry: true);
        }
    }

    private void EntriesListBox_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (HasOpenOverlay()) return;

        if (EntriesListBox.SelectedItem is FileEntryRow row)
        {
            ActivateEntry(row, fromKeyboardOrGamepad: false);
        }
    }

    private void SearchTextBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        ClearSearchButton.IsVisible = !string.IsNullOrEmpty(SearchTextBox.Text);
        if (!string.IsNullOrEmpty(_currentDirectory))
        {
            LoadDirectory(_currentDirectory, focusFirstEntry: false);
        }
    }

    private void ClearSearchButton_Click(object? sender, RoutedEventArgs e)
    {
        SearchTextBox.Text = string.Empty;
    }

    private void UpButton_Click(object? sender, RoutedEventArgs e) => NavigateUp(focusFirstEntry: false);

    private void ActionsButton_Click(object? sender, RoutedEventArgs e) => OpenActionMenu();

    private void MenuNewFolderButton_Click(object? sender, RoutedEventArgs e) => OpenNamePrompt(isRename: false, target: null);

    private void MenuRenameButton_Click(object? sender, RoutedEventArgs e)
    {
        if (EntriesListBox.SelectedItem is FileEntryRow row)
        {
            OpenNamePrompt(isRename: true, target: row);
        }
    }

    private void MenuCopyButton_Click(object? sender, RoutedEventArgs e)
    {
        if (EntriesListBox.SelectedItem is FileEntryRow row)
        {
            _clipboardPath = row.FullPath;
            string template = LocalizationManager.GetString("FileExplorer.ClipboardCopied", "Скопійовано: {0}");
            ShowStatus(string.Format(template, row.Name));
        }
        CloseAllOverlays();
    }

    private void MenuPasteButton_Click(object? sender, RoutedEventArgs e)
    {
        CloseAllOverlays(restoreListFocus: false);
        if (!string.IsNullOrWhiteSpace(_clipboardPath))
        {
            FileOperationResult res = GamepadFileBrowserLogic.CopyEntry(_clipboardPath, _currentDirectory);
            if (!res.Success)
            {
                ShowStatus(res.ErrorMessage);
                FocusEntriesList();
                return;
            }
            ShowStatus(null);
            LoadDirectory(_currentDirectory, focusFirstEntry: true, selectEntryPath: res.ResultPath);
            return;
        }
        FocusEntriesList();
    }

    private void MenuDeleteButton_Click(object? sender, RoutedEventArgs e)
    {
        if (EntriesListBox.SelectedItem is FileEntryRow row)
        {
            _pendingTargetPath = row.FullPath;
            string template = LocalizationManager.GetString("FileExplorer.ConfirmDeleteMessage", "Видалити «{0}» назавжди?");
            ConfirmDeleteMessageTextBlock.Text = string.Format(template, row.Name);
            OpenOverlay(ConfirmDeleteOverlay, DeleteCancelButton);
            return;
        }
        CloseAllOverlays();
    }

    private void MenuCancelButton_Click(object? sender, RoutedEventArgs e) => CloseAllOverlays();

    private void NameInputTextBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SubmitNamePrompt();
        }
    }

    private void NameConfirmButton_Click(object? sender, RoutedEventArgs e) => SubmitNamePrompt();

    private void NameCancelButton_Click(object? sender, RoutedEventArgs e)
    {
        _pendingTargetPath = null;
        CloseAllOverlays();
    }

    private void DeleteConfirmButton_Click(object? sender, RoutedEventArgs e)
    {
        string? target = _pendingTargetPath;
        _pendingTargetPath = null;
        CloseAllOverlays(restoreListFocus: false);

        if (!string.IsNullOrWhiteSpace(target))
        {
            FileOperationResult res = GamepadFileBrowserLogic.DeleteEntry(target);
            if (!res.Success)
            {
                ShowStatus(res.ErrorMessage);
                FocusEntriesList();
                return;
            }
            ShowStatus(null);
            LoadDirectory(_currentDirectory, focusFirstEntry: true);
            return;
        }
        FocusEntriesList();
    }

    private void DeleteCancelButton_Click(object? sender, RoutedEventArgs e)
    {
        _pendingTargetPath = null;
        CloseAllOverlays();
    }

    private void PreviewCloseButton_Click(object? sender, RoutedEventArgs e) => CloseAllOverlays();

    private void OpenInOsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_currentDirectory) && Directory.Exists(_currentDirectory))
        {
            UrlOpener.Open(_currentDirectory);
        }
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e) => Close();
}
