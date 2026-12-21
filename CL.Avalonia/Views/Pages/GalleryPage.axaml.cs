using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CL.Core.Models;
using CL.Core.Services;
using CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;
using CL_CLegendary_Launcher_.Avalonia.Services;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Pages;

namespace CL_CLegendary_Launcher_.Avalonia.Views.Pages;

public partial class GalleryPage : UserControl
{
    public static readonly StyledProperty<Control?> BackgroundVisualProperty =
        AvaloniaProperty.Register<GalleryPage, Control?>(nameof(BackgroundVisual));

    public Control? BackgroundVisual
    {
        get => GetValue(BackgroundVisualProperty);
        set => SetValue(BackgroundVisualProperty, value);
    }

    private GalleryPageViewModel? _boundVm;
    private bool _isUpdatingSelectionProgrammatically;
    private readonly FocusScopeTrap? _focusScopeTrap;
    private readonly GamepadInputService? _gamepadInput;
    private Control? _lastSelectedContainer;
    private ScreenshotItem? _pendingToggleDeselectItem;
    private ScreenshotItem? _lastPressedItem;
    private Point _pendingPressPoint;

    public GalleryPage()
    {
        InitializeComponent();

        AddHandler(GotFocusEvent, OnGalleryControlGotFocus, RoutingStrategies.Bubble);
        AddHandler(KeyDownEvent, OnGalleryKeyDown, RoutingStrategies.Tunnel);
        ScreenshotsList.AddHandler(PointerPressedEvent, OnScreenshotsListPointerPressed, RoutingStrategies.Tunnel);
        ScreenshotsList.AddHandler(PointerReleasedEvent, OnScreenshotsListPointerReleased, RoutingStrategies.Tunnel);
        Unloaded += OnGalleryUnloaded;

        var sp = (Application.Current as App)?.ServiceProvider;
        _focusScopeTrap = sp?.GetService(typeof(FocusScopeTrap)) as FocusScopeTrap;
        _gamepadInput = sp?.GetService(typeof(GamepadInputService)) as GamepadInputService;

        if (DataContext is not GalleryPageViewModel)
        {
            DataContext = sp?.GetService(typeof(GalleryPageViewModel)) as GalleryPageViewModel ?? new GalleryPageViewModel();
        }
    }

    private static void OnGalleryControlGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (e.NavigationMethod is NavigationMethod.Directional or NavigationMethod.Tab && e.Source is Control ctrl)
        {
            ctrl.BringIntoView();
        }
    }

    private void OnGalleryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (PreviewOverlay != null && PreviewOverlay.IsVisible)
            {
                ClosePreviewOverlay();
                e.Handled = true;
                return;
            }

            if (_boundVm?.SelectedScreenshot != null ||
                ScreenshotsList.SelectedItem != null ||
                ActionPanel is { IsVisible: true })
            {
                ClearGallerySelection(animateExit: true);
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.Enter &&
            PreviewOverlay is { IsVisible: false } &&
            ScreenshotsList.SelectedItem is ScreenshotItem &&
            TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control focused &&
            (ReferenceEquals(focused, ScreenshotsList) || focused is ListBoxItem))
        {
            OpenPreviewOverlay();
            e.Handled = true;
        }
    }

    private void OnScreenshotsListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(ScreenshotsList).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if ((e.Source as Visual)?.FindAncestorOfType<ScrollBar>(includeSelf: true) != null)
        {
            return;
        }

        var itemContainer = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        if (itemContainer == null)
        {
            _pendingToggleDeselectItem = null;
            if (_boundVm?.SelectedScreenshot != null || ScreenshotsList.SelectedItem != null)
            {
                AvaloniaSoundService.Click();
                ClearGallerySelection(animateExit: true);
            }
            return;
        }

        if (itemContainer.DataContext is ScreenshotItem clickedItem)
        {
            _lastPressedItem = clickedItem;
            if (e.ClickCount == 1 && ReferenceEquals(_boundVm?.SelectedScreenshot, clickedItem))
            {
                _pendingToggleDeselectItem = clickedItem;
                _pendingPressPoint = e.GetPosition(ScreenshotsList);
            }
            else
            {
                _pendingToggleDeselectItem = null;
            }
        }
    }

    private void OnScreenshotsListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_pendingToggleDeselectItem == null)
        {
            return;
        }

        var target = _pendingToggleDeselectItem;
        _pendingToggleDeselectItem = null;

        Point releasePoint = e.GetPosition(ScreenshotsList);
        double dx = releasePoint.X - _pendingPressPoint.X;
        double dy = releasePoint.Y - _pendingPressPoint.Y;
        if ((dx * dx) + (dy * dy) <= 36.0 &&
            PreviewOverlay is not { IsVisible: true } &&
            ReferenceEquals(_boundVm?.SelectedScreenshot, target))
        {
            AvaloniaSoundService.Click();
            ClearGallerySelection(animateExit: true);
            e.Handled = true;
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_boundVm != null)
        {
            _boundVm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _boundVm = DataContext as GalleryPageViewModel;

        if (_boundVm != null)
        {
            SourceSelector.ItemsSource = _boundVm.Sources;
            ScreenshotsList.ItemsSource = _boundVm.Screenshots;
            _boundVm.PropertyChanged += OnViewModelPropertyChanged;
            UpdateScreenshotCountText();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SettingsPageViewModel.LanguageConfigurationChanged += OnLanguageChanged;
        ClearGallerySelection(animateExit: false);
        ApplyLocalization();
        if (_boundVm != null)
        {
            _ = _boundVm.InitializeGalleryAsync();
        }
    }

    private void OnGalleryUnloaded(object? sender, RoutedEventArgs e)
    {
        ClearGallerySelection(animateExit: false);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        SettingsPageViewModel.LanguageConfigurationChanged -= OnLanguageChanged;
        ClearGallerySelection(animateExit: false);
    }

    private void OnLanguageChanged() => Dispatcher.UIThread.Post(ApplyLocalization);

    public void ApplyLocalization()
    {
        if (Loc_TxtGalleryTitle != null) Loc_TxtGalleryTitle.Text = LocalizationManager.GetString("Sidebar.Gallery", "Галерея");
        if (Loc_TxtGalleryOpenFolder != null) Loc_TxtGalleryOpenFolder.Text = LocalizationManager.GetString("Gallery.OpenFolderBtn", "Відкрити папку");
        if (Loc_TxtGalleryEmptyOpenFolder != null) Loc_TxtGalleryEmptyOpenFolder.Text = LocalizationManager.GetString("Gallery.OpenFolderBtn", "Відкрити папку");
        if (BtnRefresh != null) ToolTip.SetTip(BtnRefresh, LocalizationManager.GetString("Sidebar.ToolTipRefresh", "Оновити"));
        if (Loc_TxtGalleryEmptyTitle != null) Loc_TxtGalleryEmptyTitle.Text = LocalizationManager.GetString("Gallery.EmptyTitle", "Тут поки що порожньо");
        if (Loc_TxtGalleryEmptyDesc != null) Loc_TxtGalleryEmptyDesc.Text = LocalizationManager.GetString("Gallery.EmptyDesc", "Зробіть скріншот у грі (F2), щоб він з'явився тут");
        if (Loc_TxtGallerySelected != null) Loc_TxtGallerySelected.Text = LocalizationManager.GetString("Gallery.Selected", "Обрано");
        if (Loc_TxtGalleryPreviewBtn != null) Loc_TxtGalleryPreviewBtn.Text = LocalizationManager.GetString("Gallery.PreviewBtn", "Перегляд");
        if (Loc_TxtGalleryOpenBtn != null) Loc_TxtGalleryOpenBtn.Text = LocalizationManager.GetString("Gallery.OpenImageBtn", "Відкрити");
        if (Loc_TxtGalleryDeleteBtn != null) Loc_TxtGalleryDeleteBtn.Text = LocalizationManager.GetString("Gallery.DeleteBtn", "Видалити");
        if (Loc_TxtGalleryPreviewOpenBtn != null) Loc_TxtGalleryPreviewOpenBtn.Text = LocalizationManager.GetString("Gallery.OpenImageBtn", "Відкрити");
        if (Loc_TxtGalleryPreviewDeleteBtn != null) Loc_TxtGalleryPreviewDeleteBtn.Text = LocalizationManager.GetString("Gallery.DeleteBtn", "Видалити");
        if (Loc_TxtGalleryCloseBtn != null) Loc_TxtGalleryCloseBtn.Text = LocalizationManager.GetString("Generic.Close", "Закрити");
        UpdateScreenshotCountText();
    }

    private void UpdateScreenshotCountText()
    {
        if (ScreenshotCountText == null) return;
        int count = _boundVm?.ScreenshotCount ?? 0;
        string template = LocalizationManager.GetString("Gallery.CountFormat", "{0} знімків");
        ScreenshotCountText.Text = string.Format(template, count);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_boundVm == null) return;

        switch (e.PropertyName)
        {
            case nameof(GalleryPageViewModel.IsLoading):
                if (LoadingProgressBar != null) LoadingProgressBar.IsVisible = _boundVm.IsLoading;
                if (_boundVm.IsLoading)
                {
                    ClearGallerySelection(animateExit: false);
                }
                break;

            case nameof(GalleryPageViewModel.IsNoScreenshotsVisible):
                NoScreenshotsText.IsVisible = _boundVm.IsNoScreenshotsVisible;
                break;

            case nameof(GalleryPageViewModel.ScreenshotCount):
                UpdateScreenshotCountText();
                break;

            case nameof(GalleryPageViewModel.SelectedSource):
                _isUpdatingSelectionProgrammatically = true;
                try
                {
                    SourceSelector.SelectedItem = _boundVm.SelectedSource;
                }
                finally
                {
                    _isUpdatingSelectionProgrammatically = false;
                }
                break;

            case nameof(GalleryPageViewModel.SelectedScreenshot):
                _isUpdatingSelectionProgrammatically = true;
                try
                {
                    if (!ReferenceEquals(ScreenshotsList.SelectedItem, _boundVm.SelectedScreenshot))
                    {
                        ScreenshotsList.SelectedItem = _boundVm.SelectedScreenshot;
                    }
                }
                finally
                {
                    _isUpdatingSelectionProgrammatically = false;
                }
                ApplySelectionUiState(_boundVm.SelectedScreenshot, animate: !_boundVm.IsLoading);
                break;
        }
    }

    public void SourceSelector_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingSelectionProgrammatically || _boundVm == null) return;

        if (SourceSelector.SelectedItem is ScreenshotSourceItem selectedSource &&
            !Equals(_boundVm.SelectedSource, selectedSource))
        {
            AvaloniaSoundService.Click();
            _boundVm.SelectedSource = selectedSource;
        }
    }

    public void BtnOpenFolder_Click(object? sender, RoutedEventArgs e)
    {
        AvaloniaSoundService.Click();
        _boundVm?.OpenFolder();
    }

    public void BtnRefresh_Click(object? sender, RoutedEventArgs e)
    {
        AvaloniaSoundService.Click();
        if (_boundVm != null)
            _ = _boundVm.LoadScreenshotsAsync();
    }

    public void ScreenshotsList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingSelectionProgrammatically || _boundVm == null) return;

        AvaloniaSoundService.Click();
        var selected = ScreenshotsList.SelectedItem as ScreenshotItem;
        if (!ReferenceEquals(_boundVm.SelectedScreenshot, selected))
        {
            _boundVm.SelectedScreenshot = selected;
        }
        else
        {
            ApplySelectionUiState(selected, animate: true);
        }
    }

    private void ApplySelectionUiState(ScreenshotItem? selected, bool animate)
    {
        PopAllScopesFor(ActionPanel);

        if (selected != null)
        {
            SelectedFileNameText.Text = _boundVm?.SelectedFileName ?? selected.FileName ?? string.Empty;
            _lastSelectedContainer = ScreenshotsList.SelectedIndex >= 0
                ? ScreenshotsList.ContainerFromIndex(ScreenshotsList.SelectedIndex)
                : null;

            if (!ActionPanel.IsVisible)
            {
                if (animate && IsLoaded)
                {
                    AvaloniaAnimationService.AnimatePageTransition(ActionPanel);
                }
                else
                {
                    ActionPanel.IsVisible = true;
                    ActionPanel.Opacity = 1;
                }
            }

            bool gamepadActive = _gamepadInput?.IsGamepadNavigationActive == true;
            _focusScopeTrap?.PushScope(
                ActionPanel,
                returnFocusTo: gamepadActive ? (_lastSelectedContainer ?? ScreenshotsList) : null,
                onBack: CloseActionPanelFromGamepad);

            if (gamepadActive)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (ActionPanel.IsVisible && BtnPreviewImage is { IsVisible: true, IsEffectivelyEnabled: true })
                    {
                        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(BtnPreviewImage, NavigationMethod.Directional, KeyModifiers.None);
                    }
                }, DispatcherPriority.Loaded);
            }
        }
        else
        {
            if (PreviewOverlay != null && PreviewOverlay.IsVisible)
            {
                PreviewOverlay.IsVisible = false;
                PopAllScopesFor(PreviewOverlay);
            }

            if (animate && ActionPanel.IsVisible && IsLoaded)
            {
                AvaloniaAnimationService.AnimatePageTransitionExit(ActionPanel);
            }
            else
            {
                ActionPanel.IsVisible = false;
                ActionPanel.Opacity = 1;
            }
        }
    }

    private void PopAllScopesFor(Control? scopeRoot)
    {
        if (scopeRoot == null || _focusScopeTrap == null) return;
        while (_focusScopeTrap.PopScope(scopeRoot))
        {
        }
    }

    private void ClearGallerySelection(bool animateExit)
    {
        _pendingToggleDeselectItem = null;
        _lastPressedItem = null;
        var restoreTarget = _lastSelectedContainer ?? ScreenshotsList;

        if (PreviewOverlay != null)
        {
            PreviewOverlay.IsVisible = false;
            PopAllScopesFor(PreviewOverlay);
        }

        _isUpdatingSelectionProgrammatically = true;
        try
        {
            ScreenshotsList.SelectedItem = null;
            _boundVm?.ClearSelection();
        }
        finally
        {
            _isUpdatingSelectionProgrammatically = false;
        }

        PopAllScopesFor(ActionPanel);
        _lastSelectedContainer = null;

        if (ActionPanel != null)
        {
            if (animateExit && ActionPanel.IsVisible && IsLoaded)
            {
                AvaloniaAnimationService.AnimatePageTransitionExit(ActionPanel);
            }
            else
            {
                ActionPanel.IsVisible = false;
                ActionPanel.Opacity = 1;
            }
        }

        if (_gamepadInput?.IsGamepadNavigationActive == true && restoreTarget.IsAttachedToVisualTree())
        {
            TopLevel.GetTopLevel(this)?.FocusManager?.Focus(restoreTarget, NavigationMethod.Directional, KeyModifiers.None);
        }
    }

    private void CloseActionPanelFromGamepad()
    {
        ClearGallerySelection(animateExit: true);
    }

    public void ScreenshotsList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        _pendingToggleDeselectItem = null;
        var tappedItem = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as ScreenshotItem
                         ?? _boundVm?.SelectedScreenshot
                         ?? _lastPressedItem;

        if (tappedItem != null && _boundVm != null)
        {
            if (!ReferenceEquals(_boundVm.SelectedScreenshot, tappedItem))
            {
                _boundVm.SelectedScreenshot = tappedItem;
            }
            OpenPreviewOverlay();
        }
    }

    public void BtnPreviewImage_Click(object? sender, RoutedEventArgs e)
    {
        AvaloniaSoundService.Click();
        OpenPreviewOverlay();
    }

    public void BtnPreviewClose_Click(object? sender, RoutedEventArgs e)
    {
        AvaloniaSoundService.Click();
        ClosePreviewOverlay();
    }

    private void OpenPreviewOverlay()
    {
        if (_boundVm?.SelectedScreenshot == null || PreviewOverlay == null) return;

        ScreenshotItem item = _boundVm.SelectedScreenshot;
        PreviewFileNameText.Text = item.FileName;
        PreviewMetaText.Text = $"{item.CreationDate}  |  {item.FileSize}";
        _boundVm.OpenPreview();
        PreviewOverlay.IsVisible = true;
        PopAllScopesFor(PreviewOverlay);
        _focusScopeTrap?.PushScope(
            PreviewOverlay,
            returnFocusTo: _lastSelectedContainer ?? ScreenshotsList,
            onBack: ClosePreviewOverlay);

        Dispatcher.UIThread.Post(() =>
        {
            if (PreviewOverlay.IsVisible && BtnPreviewCloseText is { IsVisible: true, IsEffectivelyEnabled: true })
            {
                TopLevel.GetTopLevel(this)?.FocusManager?.Focus(BtnPreviewCloseText, NavigationMethod.Directional, KeyModifiers.None);
            }
        }, DispatcherPriority.Loaded);
    }

    private void ClosePreviewOverlay()
    {
        if (PreviewOverlay == null) return;
        PreviewOverlay.IsVisible = false;
        _boundVm?.ClosePreview();
        PopAllScopesFor(PreviewOverlay);
    }

    public void BtnOpenImage_Click(object? sender, RoutedEventArgs e)
    {
        AvaloniaSoundService.Click();
        _boundVm?.OpenImage();
    }

    public void BtnDelete_Click(object? sender, RoutedEventArgs e)
    {
        AvaloniaSoundService.Click();
        int deletedIndex = ScreenshotsList.SelectedIndex;
        if (_boundVm != null && _boundVm.DeleteScreenshot())
        {
            ClosePreviewOverlay();
            _isUpdatingSelectionProgrammatically = true;
            try
            {
                ScreenshotsList.SelectedItem = null;
            }
            finally
            {
                _isUpdatingSelectionProgrammatically = false;
            }

            _focusScopeTrap?.PopScope(ActionPanel);
            AvaloniaAnimationService.AnimatePageTransitionExit(ActionPanel);

            Dispatcher.UIThread.Post(() =>
            {
                var fm = TopLevel.GetTopLevel(this)?.FocusManager;
                if (fm == null) return;

                if (ScreenshotsList.ItemCount > 0)
                {
                    int targetIdx = Math.Clamp(deletedIndex, 0, ScreenshotsList.ItemCount - 1);
                    ScreenshotsList.ScrollIntoView(targetIdx);
                    ScreenshotsList.UpdateLayout();
                    if (ScreenshotsList.ContainerFromIndex(targetIdx) is { } nextContainer)
                    {
                        fm.Focus(nextContainer, NavigationMethod.Directional, KeyModifiers.None);
                        return;
                    }
                }

                if (BtnRefresh is { IsEffectivelyEnabled: true })
                {
                    fm.Focus(BtnRefresh, NavigationMethod.Directional, KeyModifiers.None);
                }
            }, DispatcherPriority.Loaded);
        }
    }
}
