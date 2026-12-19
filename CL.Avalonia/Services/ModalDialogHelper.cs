using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using CL.Core.Input;

namespace CL_CLegendary_Launcher_.Avalonia.Services;

public static class ModalDialogHelper
{
    public static async Task ShowModalDialogAsync(Window dialog, Window owner)
    {
        using IDisposable modalScope = ModalDialogNavigationGuard.Shared.EnterModal(dialog);
        void OnClosed(object? sender, EventArgs e) => modalScope.Dispose();
        dialog.Closed += OnClosed;
        try
        {
            await dialog.ShowDialog(owner);
        }
        finally
        {
            dialog.Closed -= OnClosed;
            modalScope.Dispose();
        }
    }
}
