using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;

namespace CL_CLegendary_Launcher_.Avalonia.Services;

public static class StorageDialogHelper
{
    public static Window? ResolveActiveOwnerWindow(Window? preferredOwner = null)
    {
        if (preferredOwner is { IsVisible: true })
        {
            return preferredOwner;
        }

        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return null;
        }

        var router = (Application.Current as App)?.ServiceProvider?.GetService(typeof(GamepadNavigationRouter)) as GamepadNavigationRouter;
        Window? tracked = router?.ResolveTargetWindow(desktop);
        if (tracked is { IsVisible: true })
        {
            return tracked;
        }

        var windows = desktop.Windows;
        for (int i = windows.Count - 1; i >= 0; i--)
        {
            Window w = windows[i];
            if (w.IsVisible && w.IsActive && !string.Equals(w.GetType().Name, "LoadScreenWindow", StringComparison.Ordinal))
            {
                return w;
            }
        }

        for (int i = windows.Count - 1; i >= 0; i--)
        {
            Window w = windows[i];
            if (w.IsVisible && !string.Equals(w.GetType().Name, "LoadScreenWindow", StringComparison.Ordinal))
            {
                return w;
            }
        }

        return desktop.MainWindow;
    }

    public static async Task<IReadOnlyList<IStorageFile>> OpenFilePickerAsync(
        FilePickerOpenOptions options,
        Window? preferredOwner = null)
    {
        Window? owner = ResolveActiveOwnerWindow(preferredOwner);
        if (owner == null)
        {
            return Array.Empty<IStorageFile>();
        }

        IInputElement? previousFocus = owner.FocusManager?.GetFocusedElement();
        try
        {
            return await owner.StorageProvider.OpenFilePickerAsync(options);
        }
        finally
        {
            RestoreOwnerWindow(owner, previousFocus);
        }
    }

    public static async Task<IReadOnlyList<IStorageFolder>> OpenFolderPickerAsync(
        FolderPickerOpenOptions options,
        Window? preferredOwner = null)
    {
        Window? owner = ResolveActiveOwnerWindow(preferredOwner);
        if (owner == null)
        {
            return Array.Empty<IStorageFolder>();
        }

        IInputElement? previousFocus = owner.FocusManager?.GetFocusedElement();
        try
        {
            return await owner.StorageProvider.OpenFolderPickerAsync(options);
        }
        finally
        {
            RestoreOwnerWindow(owner, previousFocus);
        }
    }

    public static async Task<IStorageFile?> SaveFilePickerAsync(
        FilePickerSaveOptions options,
        Window? preferredOwner = null)
    {
        Window? owner = ResolveActiveOwnerWindow(preferredOwner);
        if (owner == null)
        {
            return null;
        }

        IInputElement? previousFocus = owner.FocusManager?.GetFocusedElement();
        try
        {
            return await owner.StorageProvider.SaveFilePickerAsync(options);
        }
        finally
        {
            RestoreOwnerWindow(owner, previousFocus);
        }
    }

    private static void RestoreOwnerWindow(Window owner, IInputElement? previousFocus)
    {
        var router = (Application.Current as App)?.ServiceProvider?.GetService(typeof(GamepadNavigationRouter)) as GamepadNavigationRouter;
        Dispatcher.UIThread.Post(() =>
        {
            if (!owner.IsVisible) return;

            owner.Activate();
            router?.NotifyWindowActivated(owner);

            if (previousFocus is Control ctrl &&
                ctrl.IsVisible &&
                ctrl.IsEffectivelyVisible &&
                ctrl.IsEffectivelyEnabled &&
                ctrl.IsAttachedToVisualTree())
            {
                NavigationMethod method = router is { IsGamepadFocusActive: true }
                    ? NavigationMethod.Directional
                    : NavigationMethod.Unspecified;
                owner.FocusManager?.Focus(ctrl, method, KeyModifiers.None);
            }
        }, DispatcherPriority.Input);
    }
}
