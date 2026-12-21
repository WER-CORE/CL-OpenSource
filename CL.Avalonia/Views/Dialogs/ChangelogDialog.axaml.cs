using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CL_CLegendary_Launcher_.Avalonia.Services;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Dialogs;

namespace CL_CLegendary_Launcher_.Avalonia.Views.Dialogs;

public partial class ChangelogDialog : Window
{
    public ChangelogDialog()
    {
        InitializeComponent();
        this.EnableAutoMemoryCleanup();
    }

    public ChangelogDialog(string versionId, string versionType)
    {
        InitializeComponent();
        this.EnableAutoMemoryCleanup();

        var vm = new ChangelogDialogViewModel(versionId, versionType);
        vm.CloseAction = () => this.Close();
        vm.PropertyChanged += OnVmPropertyChanged;
        DataContext = vm;

        Closed += (_, _) => vm.PropertyChanged -= OnVmPropertyChanged;
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not ChangelogDialogViewModel vm) return;

        if (e.PropertyName is nameof(ChangelogDialogViewModel.IsMarkdownVisible) or nameof(ChangelogDialogViewModel.IsWikiFallbackVisible))
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (vm.IsMarkdownVisible && ChangelogMarkdownViewer != null)
                {
                    ScrollViewer? sv = ChangelogMarkdownViewer.FindDescendantOfType<ScrollViewer>();
                    if (sv != null)
                    {
                        sv.Focusable = true;
                        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(sv, NavigationMethod.Directional, KeyModifiers.None);
                    }
                    else
                    {
                        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(ChangelogMarkdownViewer, NavigationMethod.Directional, KeyModifiers.None);
                    }
                }
                else if (vm.IsWikiFallbackVisible && OpenWikiButton is { IsEffectivelyEnabled: true })
                {
                    TopLevel.GetTopLevel(this)?.FocusManager?.Focus(OpenWikiButton, NavigationMethod.Directional, KeyModifiers.None);
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private void Header_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }
}
