using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ClipGoblin.App.Views;

namespace ClipGoblin.App.Services;

/// <summary>Shows <see cref="IDialogService"/> dialogs as modal windows over <paramref name="owner"/>.</summary>
public sealed class AvaloniaDialogService(Window owner) : IDialogService
{
    public async Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        string? result = await MessageDialog.Confirm(title, message, confirmText).ShowDialog<string?>(owner);
        return result is not null;
    }

    public Task<string?> PromptAsync(string title, string message, string initialText)
    {
        return MessageDialog.Prompt(title, message, initialText).ShowDialog<string?>(owner);
    }

    public Task ShowErrorAsync(string title, string message)
    {
        return MessageDialog.Error(title, message).ShowDialog<string?>(owner);
    }

    public async Task<string?> PickFolderAsync(string title, string? startPath)
    {
        IStorageProvider storage = TopLevel.GetTopLevel(owner)!.StorageProvider;
        IStorageFolder? startFolder = startPath is null ? null : await storage.TryGetFolderFromPathAsync(startPath);

        var options = new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = startFolder,
        };
        IReadOnlyList<IStorageFolder> folders = await storage.OpenFolderPickerAsync(options);
        return folders.Count == 1 ? folders[0].TryGetLocalPath() : null;
    }
}
