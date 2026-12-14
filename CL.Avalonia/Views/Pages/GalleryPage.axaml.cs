using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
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
    private Control? _lastSelectedContainer;

    public GalleryPage()
    {
        InitializeComponent();

        AddHandler(GotFocusEvent, OnGalleryControlGotFocus, RoutingStrategies.Bubble);
        AddHandler(KeyDownEvent, OnGalleryKeyDown, RoutingStrategies.Tunnel);

        var sp = (Application.Current as App)?.ServiceProvider;
        _focusScopeTrap = sp?.GetService(typeof(FocusScopeTrap)) as FocusScopeTrap;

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
        if (PreviewOverlay != null && PreviewOverlay.IsVisible && e.Key == Key.Escape)
        {
            ClosePreviewOverlay();
            e.Handled = true;
            return;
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
        ApplyLocalization();
        if (_boundVm != null)
        {
            _ = _boundVm.InitializeGalleryAsync();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        SettingsPageViewModel.LanguageConfigurationChanged -= OnLanguageChanged;
        _focusScopeTrap?.PopScope(PreviewOverlay);
        _focusScopeTrap?.PopScope(ActionPanel);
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
                if (_boundVm.IsLoading) ActionPanel.IsVisible = false;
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
        _boundVm.SelectedScreenshot = ScreenshotsList.SelectedItem as ScreenshotItem;

        if (_boundVm.SelectedScreenshot != null)
        {
            SelectedFileNameText.Text = _boundVm.SelectedFileName;
            _lastSelectedContainer = ScreenshotsList.SelectedIndex >= 0
                ? ScreenshotsList.ContainerFromIndex(ScreenshotsList.SelectedIndex)
                : null;
            AvaloniaAnimationService.AnimatePageTransition(ActionPanel);
            _focusScopeTrap?.PushScope(
                ActionPanel,
                returnFocusTo: _lastSelectedContainer ?? ScreenshotsList,
                onBack: CloseActionPanelFromGamepad);
            Dispatcher.UIThread.Post(() =>
            {
                if (ActionPanel.IsVisible && BtnPreviewImage is { IsVisible: true, IsEffectivelyEnabled: true })
                {
                    TopLevel.GetTopLevel(this)?.FocusManager?.Focus(BtnPreviewImage, NavigationMethod.Directional, KeyModifiers.None);
                }
            }, DispatcherPriority.Loaded);
        }
        else
        {
            _focusScopeTrap?.PopScope(ActionPanel);
            AvaloniaAnimationService.AnimatePageTransitionExit(ActionPanel);
        }
    }

    private void CloseActionPanelFromGamepad()
    {
        _isUpdatingSelectionProgrammatically = true;
        try
        {
            ScreenshotsList.SelectedItem = null;
            if (_boundVm != null)
            {
                _boundVm.SelectedScreenshot = null;
            }
        }
        finally
        {
            _isUpdatingSelectionProgrammatically = false;
        }

        _focusScopeTrap?.PopScope(ActionPanel);
        AvaloniaAnimationService.AnimatePageTransitionExit(ActionPanel);
    }

    public void ScreenshotsList_DoubleTapped(object? sender, TappedEventArgs e) =>
        OpenPreviewOverlay();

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
        _focusScopeTrap?.PopScope(PreviewOverlay);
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
