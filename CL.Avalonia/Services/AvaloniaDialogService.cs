using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CL.Core.Interfaces;
using CL.Core.Models;
using CL_CLegendary_Launcher_.Avalonia.Views.Dialogs;

namespace CL_CLegendary_Launcher_.Avalonia.Services;

public class AvaloniaDialogService : IDialogService
{
    private readonly IAppFileDialogService? _fileDialogService;

    public static AvaloniaDialogService? Current { get; private set; }

    public AvaloniaDialogService(IAppFileDialogService? fileDialogService = null)
    {
        _fileDialogService = fileDialogService;
        Current = this;
    }

    public void ShowMessage(string message, string? title = null, MascotEmotion emotion = MascotEmotion.Normal)
    {
        _ = ShowMessageAsync(message, title, emotion);
    }

    public async Task ShowMessageAsync(string message, string? title = null, MascotEmotion emotion = MascotEmotion.Normal)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            await Dispatcher.UIThread.InvokeAsync(() => ShowMessageAsync(message, title, emotion));
            return;
        }

        var dialog = new MascotDialogWindow(message, title ?? "Message", emotion, false);
        var desktop = Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        var owner = desktop?.MainWindow;

        if (owner != null && owner.IsVisible)
        {
            await dialog.ShowDialog(owner);
        }
        else
        {
            dialog.Show();
        }
    }

    public bool AskQuestion(string message, string? title = null, MascotEmotion emotion = MascotEmotion.Normal)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            return AskQuestionAsync(message, title, emotion).GetAwaiter().GetResult();
        }

        return Dispatcher.UIThread.Invoke(() => AskQuestionAsync(message, title, emotion).GetAwaiter().GetResult());
    }

    public async Task<bool> AskQuestionAsync(string message, string? title = null, MascotEmotion emotion = MascotEmotion.Normal)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            return await Dispatcher.UIThread.InvokeAsync(() => AskQuestionAsync(message, title, emotion));
        }

        var dialog = new MascotDialogWindow(message, title ?? "Confirm", emotion, true);
        var desktop = Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        var owner = desktop?.MainWindow;

        if (owner != null && owner.IsVisible)
        {
            return await dialog.ShowDialog<bool>(owner);
        }
        else
        {
            dialog.Show();
            return false;
        }
    }

    public Task<string?> OpenFileDialogAsync(string title, string filter)
    {
        IAppFileDialogService picker = _fileDialogService ?? AppFileDialogService.Current;
        return picker.PickFileAsync(null, title, ParseFilters(filter));
    }

    public Task<string?> OpenFolderDialogAsync(string title)
    {
        IAppFileDialogService picker = _fileDialogService ?? AppFileDialogService.Current;
        return picker.PickFolderAsync(null, title);
    }

    public Task<string?> SaveFileDialogAsync(string title, string defaultFileName, string extension)
    {
        IAppFileDialogService picker = _fileDialogService ?? AppFileDialogService.Current;
        return picker.SaveFileAsync(null, title, defaultFileName, extension);
    }

    private static IReadOnlyList<AppFileTypeFilter>? ParseFilters(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return null;

        var result = new List<AppFileTypeFilter>();
        string[] parts = filter.Split('|', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2)
        {
            for (int i = 0; i + 1 < parts.Length; i += 2)
            {
                string[] patterns = parts[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (patterns.Length > 0)
                {
                    result.Add(new AppFileTypeFilter(parts[i].Trim(), patterns));
                }
            }
        }
        else
        {
            string[] patterns = filter.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (patterns.Length > 0)
            {
                result.Add(new AppFileTypeFilter("Files", patterns));
            }
        }

        return result.Count > 0 ? result : null;
    }

    #region Static Facades

    public static void Show(string message, string? title = null, MascotEmotion emotion = MascotEmotion.Normal)
    {
        if (Current != null)
        {
            Current.ShowMessage(message, title, emotion);
            return;
        }

        var app = Application.Current as App;
        var dialogService = app?.ServiceProvider?.GetService(typeof(IDialogService)) as IDialogService;
        dialogService?.ShowMessage(message, title, emotion);
    }

    public static async Task<bool> AskAsync(string message, string? title = null, MascotEmotion emotion = MascotEmotion.Alert)
    {
        if (Current != null)
        {
            return await Current.AskQuestionAsync(message, title, emotion);
        }

        var app = Application.Current as App;
        var dialogService = app?.ServiceProvider?.GetService(typeof(IDialogService)) as IDialogService;
        if (dialogService != null)
        {
            return await dialogService.AskQuestionAsync(message, title, emotion);
        }

        return false;
    }

    public static bool Ask(string message, string? title = null, MascotEmotion emotion = MascotEmotion.Alert)
    {
        Show(message, title, emotion);
        return true;
    }

    #endregion
}
