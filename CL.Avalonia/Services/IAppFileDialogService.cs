using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace CL_CLegendary_Launcher_.Avalonia.Services;

public sealed record AppFileTypeFilter(string Name, IReadOnlyList<string> Patterns);

public interface IAppFileDialogService
{
    Task<string?> PickFileAsync(
        Window? owner,
        string title,
        IReadOnlyList<AppFileTypeFilter>? filters = null,
        string? initialDirectory = null);

    Task<IReadOnlyList<string>> PickFilesAsync(
        Window? owner,
        string title,
        IReadOnlyList<AppFileTypeFilter>? filters = null,
        bool allowMultiple = true,
        string? initialDirectory = null);

    Task<string?> PickFolderAsync(
        Window? owner,
        string title,
        string? initialDirectory = null);

    Task<string?> SaveFileAsync(
        Window? owner,
        string title,
        string? suggestedFileName = null,
        string? defaultExtension = null,
        IReadOnlyList<AppFileTypeFilter>? filters = null,
        string? initialDirectory = null);

    Task OpenFolderInExplorerAsync(
        Window? owner,
        string folderPath);
}
