using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;
using CL_CLegendary_Launcher_.Avalonia.Services;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Dialogs;

namespace CL_CLegendary_Launcher_.Avalonia.Views.Dialogs;

public partial class CreateModpackDialog : Window
{
    private CreateModpackViewModel? _boundVm;
    private readonly FocusScopeTrap? _focusScopeTrap;
    private readonly GamepadNavigationRouter? _gamepadRouter;
    private IInputElement? _overlayReturnFocus;

    public CreateModpackDialog()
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
            _boundVm.ScrollToTopRequested -= ScrollResultsToTop;
            _boundVm.CloseAction = null;
            _boundVm = null;
        }

        _boundVm = DataContext as CreateModpackViewModel;

        if (_boundVm != null)
        {
            _boundVm.CloseAction = Close;
            _boundVm.ScrollToTopRequested += ScrollResultsToTop;
            _boundVm.PropertyChanged += OnVmPropertyChanged;
            _boundVm.ApplyLocalization();
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_boundVm == null || e.PropertyName != nameof(CreateModpackViewModel.IsMenuInstallerVisible)) return;

        if (_boundVm.IsMenuInstallerVisible)
        {
            _overlayReturnFocus = FocusManager?.GetFocusedElement();
            _focusScopeTrap?.PushScope(
                MenuInstallerOverlay,
                returnFocusTo: _overlayReturnFocus,
                onBack: () => _boundVm.CloseMenuInstallerCommand.Execute(null));
            Dispatcher.UIThread.Post(() => _gamepadRouter?.FocusFirstInScope(MenuInstallerOverlay, this), DispatcherPriority.Loaded);
        }
        else
        {
            _focusScopeTrap?.PopScope(MenuInstallerOverlay);
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_boundVm != null)
        {
            _boundVm.PropertyChanged -= OnVmPropertyChanged;
            _boundVm.ScrollToTopRequested -= ScrollResultsToTop;
            _boundVm.CloseAction = null;
            _boundVm.Cleanup();
            _boundVm = null;
        }
        _focusScopeTrap?.PopScope(MenuInstallerOverlay);
    }

    private void ScrollResultsToTop()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (SearchResultsList != null && SearchResultsList.ItemCount > 0)
            {
                SearchResultsList.ScrollIntoView(0);
            }
            var sv = SearchResultsList?.FindDescendantOfType<ScrollViewer>();
            if (sv != null)
            {
                sv.Offset = new Vector(0, 0);
            }
        }, DispatcherPriority.Loaded);
    }

    private void Header_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }
}
