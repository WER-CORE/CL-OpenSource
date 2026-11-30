using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using CL_CLegendary_Launcher_.Avalonia.Services;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Dialogs;

namespace CL_CLegendary_Launcher_.Avalonia.Views.Dialogs;

public partial class CreditsDialog : Window
{
    public CreditsDialog()
    {
        InitializeComponent();
        this.EnableAutoMemoryCleanup();

        var vm = new CreditsDialogViewModel();
        vm.CloseAction = () => this.Close();
        DataContext = vm;

        Opened += (_, _) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (CreditsScrollViewer != null)
                {
                    TopLevel.GetTopLevel(this)?.FocusManager?.Focus(CreditsScrollViewer, NavigationMethod.Directional, KeyModifiers.None);
                }
            }, DispatcherPriority.Loaded);
        };
    }

    private void Window_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }
}
