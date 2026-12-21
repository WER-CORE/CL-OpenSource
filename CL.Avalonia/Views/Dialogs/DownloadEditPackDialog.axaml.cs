using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;
using CL_CLegendary_Launcher_.Avalonia.Services;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Dialogs;

namespace CL_CLegendary_Launcher_.Avalonia.Views.Dialogs;

public partial class DownloadEditPackDialog : Window
{
    private DownloadEditPackViewModel? _boundVm;
    private readonly FocusScopeTrap? _focusScopeTrap;
    private readonly GamepadNavigationRouter? _gamepadRouter;
    private IInputElement? _overlayReturnFocus;

    public DownloadEditPackDialog()
    {
        InitializeComponent();
        this.EnableAutoMemoryCleanup();
        var sp = (Application.Current as App)?.ServiceProvider;
        _focusScopeTrap = sp?.GetService(typeof(FocusScopeTrap)) as FocusScopeTrap;
        _gamepadRouter = sp?.GetService(typeof(GamepadNavigationRouter)) as GamepadNavigationRouter;
        DataContextChanged += OnDataContextChanged;
        Closed += OnClosed;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_boundVm != null)
        {
            _boundVm.PropertyChanged -= OnVmPropertyChanged;
            _boundVm.ScrollToTopRequested -= ScrollModsToTop;
            _boundVm.CloseAction = null;
            _boundVm = null;
        }

        _boundVm = DataContext as DownloadEditPackViewModel;

        if (_boundVm != null)
        {
            _boundVm.CloseAction = Close;
            _boundVm.ScrollToTopRequested += ScrollModsToTop;
            _boundVm.PropertyChanged += OnVmPropertyChanged;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_boundVm == null || e.PropertyName != nameof(DownloadEditPackViewModel.IsVersionSelectionOpen)) return;

        var overlay = this.FindControl<Grid>("VersionSelectionOverlay");
        if (overlay == null) return;

        if (_boundVm.IsVersionSelectionOpen)
        {
            _overlayReturnFocus = FocusManager?.GetFocusedElement();
            _focusScopeTrap?.PushScope(
                overlay,
                returnFocusTo: _overlayReturnFocus,
                onBack: () => _boundVm.CloseVersionSelectionCommand.Execute(null));
            Dispatcher.UIThread.Post(() => _gamepadRouter?.FocusFirstInScope(overlay, this), DispatcherPriority.Loaded);
        }
        else
        {
            _focusScopeTrap?.PopScope(overlay);
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_boundVm != null)
        {
            _boundVm.PropertyChanged -= OnVmPropertyChanged;
            _boundVm.ScrollToTopRequested -= ScrollModsToTop;
            _boundVm.CloseAction = null;
            _boundVm = null;
        }
        var overlay = this.FindControl<Grid>("VersionSelectionOverlay");
        if (overlay != null)
        {
            _focusScopeTrap?.PopScope(overlay);
        }
    }

    private void ScrollModsToTop()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (ModsListBox != null && ModsListBox.ItemCount > 0)
            {
                ModsListBox.ScrollIntoView(0);
            }
            var sv = ModsListBox?.FindDescendantOfType<ScrollViewer>();
            if (sv != null)
            {
                sv.Offset = new Vector(0, 0);
            }
        }, DispatcherPriority.Loaded);
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void Header_PointerPressed(object sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            this.BeginMoveDrag(e);
        }
    }
}
