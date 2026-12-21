using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CL.Core.Platform;
using CL.Core.Services;
using CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;
using CL_CLegendary_Launcher_.Avalonia.Views.Dialogs;

namespace CL_CLegendary_Launcher_.Avalonia.Services;

public sealed class AppFileDialogService : IAppFileDialogService
{
    private static readonly Lazy<AppFileDialogService> FallbackInstance = new(() => new AppFileDialogService());

    public static IAppFileDialogService Current =>
        (Application.Current as App)?.ServiceProvider?.GetService(typeof(IAppFileDialogService)) as IAppFileDialogService
        ?? FallbackInstance.Value;

    private static bool IsGamepadActive()
    {
        var router = (Application.Current as App)?.ServiceProvider?.GetService(typeof(GamepadNavigationRouter)) as GamepadNavigationRouter;
        return router?.IsGamepadNavigationActive == true;
    }

    public async Task<string?> PickFileAsync(
        Window? owner,
        string title,
        IReadOnlyList<AppFileTypeFilter>? filters = null,
        string? initialDirectory = null)
    {
        IReadOnlyList<string> result = await PickFilesAsync(owner, title, filters, allowMultiple: false, initialDirectory);
        return result.Count > 0 ? result[0] : null;
    }

    public async Task<IReadOnlyList<string>> PickFilesAsync(
        Window? owner,
        string title,
        IReadOnlyList<AppFileTypeFilter>? filters = null,
        bool allowMultiple = true,
        string? initialDirectory = null)
    {
        Window? resolvedOwner = StorageDialogHelper.ResolveActiveOwnerWindow(owner);
        if (resolvedOwner == null)
        {
            return Array.Empty<string>();
        }

        if (IsGamepadActive())
        {
            var mode = allowMultiple ? GamepadFilePickerMode.OpenFiles : GamepadFilePickerMode.OpenFile;
            var picker = new GamepadFilePickerDialog(mode, title, filters, initialDirectory);
            IInputElement? previousFocus = resolvedOwner.FocusManager?.GetFocusedElement();
            await ModalDialogHelper.ShowModalDialogAsync(picker, resolvedOwner);
            RestoreOwnerFocus(resolvedOwner, previousFocus);

            if (!picker.UseSystemDialogRequested)
            {
                return picker.IsConfirmed ? picker.SelectedPaths : Array.Empty<string>();
            }
        }

        var options = new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = allowMultiple,
            FileTypeFilter = ConvertFilters(filters)
        };

        var files = await StorageDialogHelper.OpenFilePickerAsync(options, resolvedOwner);
        if (files == null || files.Count == 0)
        {
            return Array.Empty<string>();
        }

        var paths = new List<string>(files.Count);
        foreach (IStorageFile file in files)
        {
            string? path = StorageItemHelper.TryGetSafeLocalPath(file);
            if (!string.IsNullOrWhiteSpace(path))
            {
                paths.Add(path);
            }
        }
        return paths;
    }

    public async Task<string?> PickFolderAsync(
        Window? owner,
        string title,
        string? initialDirectory = null)
    {
        Window? resolvedOwner = StorageDialogHelper.ResolveActiveOwnerWindow(owner);
        if (resolvedOwner == null)
        {
            return null;
        }

        if (IsGamepadActive())
        {
            var picker = new GamepadFilePickerDialog(GamepadFilePickerMode.OpenFolder, title, null, initialDirectory);
            IInputElement? previousFocus = resolvedOwner.FocusManager?.GetFocusedElement();
            await ModalDialogHelper.ShowModalDialogAsync(picker, resolvedOwner);
            RestoreOwnerFocus(resolvedOwner, previousFocus);

            if (!picker.UseSystemDialogRequested)
            {
                return picker.IsConfirmed && picker.SelectedPaths.Count > 0
                    ? picker.SelectedPaths[0]
                    : null;
            }
        }

        var folders = await StorageDialogHelper.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = title, AllowMultiple = false },
            resolvedOwner);

        return StorageItemHelper.TryGetSafeLocalPath(folders?.FirstOrDefault());
    }

    public async Task<string?> SaveFileAsync(
        Window? owner,
        string title,
        string? suggestedFileName = null,
        string? defaultExtension = null,
        IReadOnlyList<AppFileTypeFilter>? filters = null,
        string? initialDirectory = null)
    {
        Window? resolvedOwner = StorageDialogHelper.ResolveActiveOwnerWindow(owner);
        if (resolvedOwner == null)
        {
            return null;
        }

        if (IsGamepadActive())
        {
            var picker = new GamepadFilePickerDialog(
                GamepadFilePickerMode.SaveFile,
                title,
                filters,
                initialDirectory,
                suggestedFileName,
                defaultExtension);
            IInputElement? previousFocus = resolvedOwner.FocusManager?.GetFocusedElement();
            await ModalDialogHelper.ShowModalDialogAsync(picker, resolvedOwner);
            RestoreOwnerFocus(resolvedOwner, previousFocus);

            if (!picker.UseSystemDialogRequested)
            {
                return picker.IsConfirmed && picker.SelectedPaths.Count > 0
                    ? picker.SelectedPaths[0]
                    : null;
            }
        }

        var options = new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedFileName,
            DefaultExtension = defaultExtension,
            FileTypeChoices = ConvertFilters(filters)
        };

        IStorageFile? saved = await StorageDialogHelper.SaveFilePickerAsync(options, resolvedOwner);
        return StorageItemHelper.TryGetSafeLocalPath(saved);
    }

    public async Task OpenFolderInExplorerAsync(Window? owner, string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return;

        if (!Directory.Exists(folderPath))
        {
            Directory.CreateDirectory(folderPath);
        }

        if (IsGamepadActive())
        {
            Window? resolvedOwner = StorageDialogHelper.ResolveActiveOwnerWindow(owner);
            if (resolvedOwner != null)
            {
                var explorer = new GamepadFileExplorerDialog(folderPath);
                IInputElement? previousFocus = resolvedOwner.FocusManager?.GetFocusedElement();
                await ModalDialogHelper.ShowModalDialogAsync(explorer, resolvedOwner);
                RestoreOwnerFocus(resolvedOwner, previousFocus);
                return;
            }
        }

        UrlOpener.Open(folderPath);
    }

    private static IReadOnlyList<FilePickerFileType>? ConvertFilters(IReadOnlyList<AppFileTypeFilter>? filters)
    {
        if (filters == null || filters.Count == 0)
        {
            return null;
        }

        return filters.Select(f => new FilePickerFileType(f.Name) { Patterns = f.Patterns }).ToList();
    }

    private static void RestoreOwnerFocus(Window owner, IInputElement? previousFocus)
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
