using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using CL.Core.Services;
using CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Controls;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Pages;

namespace CL_CLegendary_Launcher_.Avalonia.Views.Controls;

public partial class ModpackCard : UserControl
{
    private ModpackCardViewModel? _boundVm;
    private readonly FocusScopeTrap? _focusScopeTrap;

    public ModpackCard()
    {
        InitializeComponent();
        _focusScopeTrap = (Application.Current as App)?.ServiceProvider?.GetService(typeof(FocusScopeTrap)) as FocusScopeTrap;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_boundVm != null)
        {
            _boundVm.PropertyChanged -= OnVmPropertyChanged;
        }

        _boundVm = DataContext as ModpackCardViewModel;

        if (_boundVm != null)
        {
            _boundVm.PropertyChanged += OnVmPropertyChanged;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SettingsPageViewModel.LanguageConfigurationChanged += OnLanguageChanged;
        ApplyLocalization();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        SettingsPageViewModel.LanguageConfigurationChanged -= OnLanguageChanged;
        if (_boundVm != null)
        {
            _focusScopeTrap?.PopScope(GirdFon);
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_boundVm == null || e.PropertyName != nameof(ModpackCardViewModel.IsSettingsVisible))
        {
            return;
        }

        if (_boundVm.IsSettingsVisible)
        {
            _focusScopeTrap?.PushScope(
                GirdFon,
                returnFocusTo: BorderSetting,
                onBack: () =>
                {
                    if (_boundVm != null)
                    {
                        _boundVm.IsSettingsVisible = false;
                    }
                });
            Dispatcher.UIThread.Post(() =>
            {
                if (DeleteBorder is { IsEffectivelyEnabled: true, IsVisible: true })
                {
                    TopLevel.GetTopLevel(this)?.FocusManager?.Focus(DeleteBorder, NavigationMethod.Directional, KeyModifiers.None);
                }
            }, DispatcherPriority.Loaded);
        }
        else
        {
            _focusScopeTrap?.PopScope(GirdFon);
        }
    }

    private void OnLanguageChanged() => Dispatcher.UIThread.Post(ApplyLocalization);

    public void ApplyLocalization()
    {
        if (TxtSetting != null) TxtSetting.Text = LocalizationManager.GetString("Modpacks.SettingsBtn", "Налаштування");
        if (TxtPlay != null) TxtPlay.Text = LocalizationManager.GetString("Modpacks.PlayBtn", "Грати");
        if (TxtDelete != null) TxtDelete.Text = LocalizationManager.GetString("Modpacks.DeleteBtn", "Видалити");
        if (TxtFolder != null) TxtFolder.Text = LocalizationManager.GetString("Modpacks.FolderBtn", "Тека Збірки");
        if (TxtExport != null) TxtExport.Text = LocalizationManager.GetString("Modpacks.ExportZipBtn", "Експортувати ZIP");
        if (TxtEdit != null) TxtEdit.Text = LocalizationManager.GetString("Modpacks.EditBtn", "Редагувати");
    }
}
