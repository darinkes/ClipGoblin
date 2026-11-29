using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ClipGoblin.App.ViewModels;
using ClipGoblin.App.Views;

namespace ClipGoblin.App.Services;

/// <summary>Shows <see cref="IDialogService"/> dialogs as modal windows over <paramref name="owner"/>.</summary>
public sealed class AvaloniaDialogService(Window owner) : IDialogService
{
    public async Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDestructive = false)
    {
        string? result = await ShowModalAsync(MessageDialog.Confirm(title, message, confirmText, isDestructive));
        return result is not null;
    }

    public Task<string?> PromptAsync(string title, string message, string initialText)
    {
        return ShowModalAsync(MessageDialog.Prompt(title, message, initialText));
    }

    public Task ShowErrorAsync(string title, string message)
    {
        return ShowModalAsync(MessageDialog.Error(title, message));
    }

    public Task ShowExportClipAsync(ExportClipViewModel exportClip)
    {
        return ShowModalAsync(new ExportClipWindow { DataContext = exportClip });
    }

    public async Task<bool> ShowUploadAsync(UploadDialogViewModel upload)
    {
        string? result = await ShowModalAsync(new UploadWindow { DataContext = upload });
        return result is not null;
    }

    public void OpenInBrowser(Uri uri)
    {
        // Fire and forget: there is nothing useful to do if the browser can't be started.
        _ = TopLevel.GetTopLevel(owner)?.Launcher.LaunchUriAsync(uri);
    }

    public async Task CopyToClipboardAsync(string text)
    {
        if (TopLevel.GetTopLevel(owner)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);

            // Otherwise the link may vanish from the clipboard when ClipGoblin closes before it's pasted.
            await clipboard.FlushAsync();
        }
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

    /// <summary>
    /// Shows <paramref name="dialog"/> modally and afterwards gives keyboard focus back to whatever had it
    /// before. Without that the owner window comes back without a focused element, and keyboard shortcuts
    /// (e.g. the player's) stay dead until the user clicks somewhere.
    /// </summary>
    private async Task<string?> ShowModalAsync(Window dialog)
    {
        IInputElement? focusedBefore = owner.FocusManager?.GetFocusedElement();
        try
        {
            return await dialog.ShowDialog<string?>(owner);
        }
        finally
        {
            // Wait until the owner is active again; focusing it while the dialog is still closing is ignored.
            Dispatcher.UIThread.Post(() => focusedBefore?.Focus(), DispatcherPriority.Input);
        }
    }
}
