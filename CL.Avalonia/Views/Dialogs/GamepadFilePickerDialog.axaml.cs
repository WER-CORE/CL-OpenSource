using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CL.Core.Input;
using CL.Core.Services;
using CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;
using CL_CLegendary_Launcher_.Avalonia.Services;

namespace CL_CLegendary_Launcher_.Avalonia.Views.Dialogs;

public enum GamepadFilePickerMode
{
    OpenFile,
    OpenFiles,
    OpenFolder,
    SaveFile
}

public sealed class QuickPlaceRow
{
    public QuickPlaceRow(string label, string path, string kind)
    {
        Label = label;
        Path = path;
        Kind = kind;
    }

    public string Label { get; }
    public string Path { get; }
    public string Kind { get; }
    public bool IsStart => Kind == "Start";
    public bool IsDesktop => Kind == "Desktop";
    public bool IsDownloads => Kind == "Downloads";
    public bool IsLauncher => Kind == "Launcher";
    public bool IsDefaultFolderIcon => !IsStart && !IsDesktop && !IsDownloads && !IsLauncher;
}

public sealed class FileEntryRow
{
    public FileEntryRow(FileBrowserEntry entry)
    {
        Name = entry.Name;
        FullPath = entry.FullPath;
        IsDirectory = entry.IsDirectory;
        SizeText = entry.IsDirectory ? string.Empty : FormatSize(entry.SizeBytes);
    }

    public string Name { get; }
    public string FullPath { get; }
    public bool IsDirectory { get; }
    public bool IsFile => !IsDirectory;
    public string SizeText { get; }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F1} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }
}

public partial class GamepadFilePickerDialog : Window, IGamepadActionInterceptor
{
    private readonly GamepadFilePickerMode _mode;
    private readonly HashSet<string> _allowedExtensions;
    private readonly string? _defaultExtension;
    private readonly GamepadDoubleTapTracker _doubleTapTracker = new();
    private readonly Stopwatch _tapClock = Stopwatch.StartNew();
    private readonly GamepadInputService? _gamepadService;
    private string _currentDirectory = string.Empty;
    private bool _suppressQuickPlaceSelection;

    public GamepadFilePickerDialog()
        : this(GamepadFilePickerMode.OpenFile, string.Empty)
    {
    }

    public GamepadFilePickerDialog(
        GamepadFilePickerMode mode,
        string? title,
        IReadOnlyList<AppFileTypeFilter>? filters = null,
        string? initialDirectory = null,
        string? suggestedFileName = null,
        string? defaultExtension = null)
    {
        InitializeComponent();
        this.EnableAutoMemoryCleanup();
        _gamepadService = (Application.Current as App)?.ServiceProvider?.GetService(typeof(GamepadInputService)) as GamepadInputService;

        _mode = mode;
        _defaultExtension = defaultExtension;
        _allowedExtensions = GamepadFileBrowserLogic.ParseAllowedExtensions(
            filters?.SelectMany(f => f.Patterns));

        EntriesListBox.SelectionMode = mode == GamepadFilePickerMode.OpenFiles
            ? SelectionMode.Multiple
            : SelectionMode.Single;

        SaveFileNamePanel.IsVisible = mode == GamepadFilePickerMode.SaveFile;
        if (mode == GamepadFilePickerMode.SaveFile && !string.IsNullOrWhiteSpace(suggestedFileName))
        {
            FileNameTextBox.Text = suggestedFileName;
        }

        ApplyLocalization(title);
        LoadQuickPlaces();

        string startDir = ResolveInitialDirectory(initialDirectory);
        LoadDirectory(startDir, focusFirstEntry: false);

        Opened += OnDialogOpened;
        Closed += (_, _) =>
        {
            _doubleTapTracker.Reset();
            if (_gamepadService != null)
            {
                _gamepadService.GlyphStyleChanged -= OnGlyphStyleChanged;
            }
        };
        if (_gamepadService != null)
        {
            _gamepadService.GlyphStyleChanged += OnGlyphStyleChanged;
        }
        EntriesListBox.LostFocus += (_, _) => _doubleTapTracker.Reset();
    }

    private void OnGlyphStyleChanged(GamepadGlyphStyle _)
    {
        Dispatcher.UIThread.Post(UpdateGamepadHints);
    }

    public bool IsConfirmed { get; private set; }
    public bool UseSystemDialogRequested { get; private set; }
    public IReadOnlyList<string> SelectedPaths { get; private set; } = Array.Empty<string>();

    private void OnDialogOpened(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (EntriesListBox.ItemCount > 0)
            {
                if (EntriesListBox.SelectedIndex < 0)
                {
                    EntriesListBox.SelectedIndex = 0;
                }
                EntriesListBox.ScrollIntoView(EntriesListBox.SelectedIndex);
                Control? container = EntriesListBox.ContainerFromIndex(EntriesListBox.SelectedIndex);
                if (container != null)
                {
                    TopLevel.GetTopLevel(this)?.FocusManager?.Focus(container, NavigationMethod.Directional, KeyModifiers.None);
                    return;
                }
            }

            TopLevel.GetTopLevel(this)?.FocusManager?.Focus(ConfirmButton, NavigationMethod.Directional, KeyModifiers.None);
        }, DispatcherPriority.Loaded);
    }

    public bool HandleGamepadAction(UiNavAction action)
    {
        if (action == UiNavAction.Confirm)
        {
            Visual? focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
            ListBoxItem? entryItem = focused?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
            if (entryItem != null &&
                entryItem.FindAncestorOfType<ListBox>() == EntriesListBox &&
                entryItem.DataContext is FileEntryRow row)
            {
                if (!ReferenceEquals(EntriesListBox.SelectedItem, row))
                {
                    EntriesListBox.SelectedItem = row;
                }

                if (_doubleTapTracker.RegisterTap(row.FullPath, _tapClock.Elapsed.TotalMilliseconds))
                {
                    ActivateEntry(row, fromKeyboardOrGamepad: true);
                }
                return true;
            }

            _doubleTapTracker.Reset();
            return false;
        }

        _doubleTapTracker.Reset();

        if (action is UiNavAction.TabPrev or UiNavAction.TabNext)
        {
            Visual? focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
            bool inQuickPlaces = focused?.FindAncestorOfType<ListBox>(includeSelf: true) == QuickPlacesListBox;
            if (inQuickPlaces)
            {
                FocusEntriesList();
            }
            else
            {
                FocusQuickPlacesList();
            }
            return true;
        }

        if (action == UiNavAction.Secondary)
        {
            ConfirmSelection();
            return true;
        }

        if (action == UiNavAction.Tertiary)
        {
            GamepadKeyboardDialog.OpenForTextBox(SearchTextBox);
            return true;
        }

        if (action == UiNavAction.Back)
        {
            if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual focused &&
                focused.FindAncestorOfType<ListBox>() == EntriesListBox &&
                GamepadFileBrowserLogic.GetParentDirectory(_currentDirectory) != null)
            {
                NavigateUp(focusFirstEntry: true);
                return true;
            }

            return false;
        }

        return false;
    }

    private void ApplyLocalization(string? customTitle)
    {
        string defaultTitle = _mode switch
        {
            GamepadFilePickerMode.OpenFolder => LocalizationManager.GetString("FilePicker.TitleOpenFolder", "Вибір папки"),
            GamepadFilePickerMode.SaveFile => LocalizationManager.GetString("FilePicker.TitleSaveFile", "Збереження файлу"),
            _ => LocalizationManager.GetString("FilePicker.TitleOpenFile", "Вибір файлу")
        };

        string resolvedTitle = string.IsNullOrWhiteSpace(customTitle) ? defaultTitle : customTitle;
        Title = resolvedTitle;
        TitleTextBlock.Text = resolvedTitle;

        PlacesHeaderTextBlock.Text = LocalizationManager.GetString("FilePicker.Places", "Швидкий доступ");
        SearchTextBox.PlaceholderText = LocalizationManager.GetString("FilePicker.SearchPlaceholder", "Пошук за назвою...");
        ToolTip.SetTip(ClearSearchButton, LocalizationManager.GetString("FilePicker.ClearSearch", "Очистити фільтр"));
        UpButtonTextBlock.Text = LocalizationManager.GetString("FilePicker.Up", "Вгору");
        EmptyFolderTextBlock.Text = LocalizationManager.GetString("FilePicker.EmptyFolder", "Папка порожня");
        FileNameLabelTextBlock.Text = LocalizationManager.GetString("FilePicker.FileName", "Ім'я файлу:");
        SystemDialogButtonText.Text = LocalizationManager.GetString("FilePicker.SystemDialog", "Системний діалог");
        CancelButtonText.Text = LocalizationManager.GetString("FilePicker.Cancel", "Скасувати");

        ConfirmButtonText.Text = _mode switch
        {
            GamepadFilePickerMode.OpenFolder => LocalizationManager.GetString("FilePicker.SelectFolder", "Вибрати папку"),
            GamepadFilePickerMode.SaveFile => LocalizationManager.GetString("FilePicker.Save", "Зберегти"),
            _ => LocalizationManager.GetString("FilePicker.Select", "Вибрати")
        };

        UpdateGamepadHints();
    }

    private void UpdateGamepadHints()
    {
        if (HintsTextBlock == null) return;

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
        string selectLabel = ConfirmButtonText.Text ?? LocalizationManager.GetString("FilePicker.Select", "Вибрати");
        string searchLabel = LocalizationManager.GetString("FileExplorer.HintSearch", "Пошук");
        string switchLabel = LocalizationManager.GetString("FileExplorer.HintSwitchPane", "Панель");

        HintsTextBlock.Text =
            $"{Glyph(UiNavAction.Confirm)}×2 {openLabel}  •  " +
            $"{Glyph(UiNavAction.Back)} {upLabel}  •  " +
            $"{Glyph(UiNavAction.Secondary)} {selectLabel}  •  " +
            $"{Glyph(UiNavAction.Tertiary)} {searchLabel}  •  " +
            $"{Glyph(UiNavAction.TabPrev)}/{Glyph(UiNavAction.TabNext)} {switchLabel}";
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
                UpButton.IsEnabled ? UpButton : ConfirmButton,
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

    private void LoadQuickPlaces()
    {
        string launcherPath = SettingsManager.Default.PathLacunher;
        if (string.IsNullOrWhiteSpace(launcherPath))
        {
            launcherPath = PlatformPaths.DefaultLauncherPath();
        }

        IReadOnlyList<QuickPlaceItem> items = GamepadFileBrowserLogic.BuildQuickPlaces(
            launcherPath,
            key => LocalizationManager.GetString(key, string.Empty));

        QuickPlacesListBox.ItemsSource = items
            .Select(i => new QuickPlaceRow(i.Label, i.Path, i.Kind))
            .ToList();
    }

    private static string ResolveInitialDirectory(string? initialDirectory)
    {
        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
        {
            return initialDirectory;
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home) && Directory.Exists(home))
        {
            return home;
        }

        string launcherPath = SettingsManager.Default.PathLacunher;
        if (!string.IsNullOrWhiteSpace(launcherPath) && Directory.Exists(launcherPath))
        {
            return launcherPath;
        }

        return AppContext.BaseDirectory;
    }

    private void LoadDirectory(string path, bool focusFirstEntry)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;

        _doubleTapTracker.Reset();
        _currentDirectory = path;
        CurrentPathTextBlock.Text = path;
        UpButton.IsEnabled = GamepadFileBrowserLogic.GetParentDirectory(path) != null;

        bool foldersOnly = _mode == GamepadFilePickerMode.OpenFolder;
        IReadOnlyList<FileBrowserEntry> entries = GamepadFileBrowserLogic.ListEntries(
            path,
            foldersOnly,
            _allowedExtensions,
            SearchTextBox.Text);
        List<FileEntryRow> rows = entries.Select(e => new FileEntryRow(e)).ToList();

        EntriesListBox.ItemsSource = rows;
        EmptyFolderTextBlock.IsVisible = rows.Count == 0;

        if (rows.Count > 0)
        {
            EntriesListBox.SelectedIndex = 0;
        }

        SyncQuickPlaceHighlight(path);

        if (focusFirstEntry)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (EntriesListBox.ItemCount > 0)
                {
                    EntriesListBox.ScrollIntoView(0);
                    Control? container = EntriesListBox.ContainerFromIndex(0);
                    if (container != null)
                    {
                        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(container, NavigationMethod.Directional, KeyModifiers.None);
                        return;
                    }
                }
                TopLevel.GetTopLevel(this)?.FocusManager?.Focus(UpButton.IsEnabled ? UpButton : ConfirmButton, NavigationMethod.Directional, KeyModifiers.None);
            }, DispatcherPriority.Loaded);
        }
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

    private void ActivateEntry(FileEntryRow row, bool fromKeyboardOrGamepad)
    {
        if (row.IsDirectory)
        {
            LoadDirectory(row.FullPath, focusFirstEntry: fromKeyboardOrGamepad);
            return;
        }

        if (_mode == GamepadFilePickerMode.SaveFile)
        {
            FileNameTextBox.Text = row.Name;
            ConfirmSelection();
            return;
        }

        if (_mode == GamepadFilePickerMode.OpenFile)
        {
            SelectedPaths = new[] { row.FullPath };
            IsConfirmed = true;
            Close();
            return;
        }

        if (_mode == GamepadFilePickerMode.OpenFiles)
        {
            var selected = EntriesListBox.SelectedItems?
                .OfType<FileEntryRow>()
                .Where(r => !r.IsDirectory)
                .Select(r => r.FullPath)
                .ToList();

            SelectedPaths = selected is { Count: > 0 }
                ? selected
                : new[] { row.FullPath };
            IsConfirmed = true;
            Close();
        }
    }

    private void ConfirmSelection()
    {
        if (_mode == GamepadFilePickerMode.OpenFolder)
        {
            if (Directory.Exists(_currentDirectory))
            {
                SelectedPaths = new[] { _currentDirectory };
                IsConfirmed = true;
                Close();
            }
            return;
        }

        if (_mode == GamepadFilePickerMode.SaveFile)
        {
            string target = GamepadFileBrowserLogic.BuildSavePath(
                _currentDirectory,
                FileNameTextBox.Text ?? string.Empty,
                _defaultExtension);

            if (!string.IsNullOrWhiteSpace(target))
            {
                SelectedPaths = new[] { target };
                IsConfirmed = true;
                Close();
            }
            return;
        }

        var selectedFiles = EntriesListBox.SelectedItems?
            .OfType<FileEntryRow>()
            .Where(r => !r.IsDirectory)
            .Select(r => r.FullPath)
            .ToList();

        if (selectedFiles is { Count: > 0 })
        {
            SelectedPaths = selectedFiles;
            IsConfirmed = true;
            Close();
            return;
        }

        if (EntriesListBox.SelectedItem is FileEntryRow { IsDirectory: true } dirRow)
        {
            LoadDirectory(dirRow.FullPath, focusFirstEntry: true);
        }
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

    private void EntriesListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _doubleTapTracker.Reset();
        if (_mode == GamepadFilePickerMode.SaveFile &&
            EntriesListBox.SelectedItem is FileEntryRow { IsDirectory: false } fileRow)
        {
            FileNameTextBox.Text = fileRow.Name;
        }
    }

    private void EntriesListBox_KeyDown(object? sender, KeyEventArgs e)
    {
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
        if (EntriesListBox.SelectedItem is FileEntryRow row)
        {
            ActivateEntry(row, fromKeyboardOrGamepad: false);
        }
    }

    private void FileNameTextBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ConfirmSelection();
        }
    }

    private void UpButton_Click(object? sender, RoutedEventArgs e) => NavigateUp(focusFirstEntry: false);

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

    private void SystemDialogButton_Click(object? sender, RoutedEventArgs e)
    {
        UseSystemDialogRequested = true;
        IsConfirmed = false;
        Close();
    }

    private void CancelButton_Click(object? sender, RoutedEventArgs e)
    {
        IsConfirmed = false;
        Close();
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e)
    {
        IsConfirmed = false;
        Close();
    }

    private void ConfirmButton_Click(object? sender, RoutedEventArgs e) => ConfirmSelection();
}
