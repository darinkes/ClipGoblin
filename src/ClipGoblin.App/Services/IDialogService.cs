using ClipGoblin.App.ViewModels;

namespace ClipGoblin.App.Services;

/// <summary>Dialogs the view models need, implemented by the view layer so view models stay UI-independent.</summary>
public interface IDialogService
{
    /// <param name="isDestructive">Shows the confirm button as dangerous (red), e.g. for deleting.</param>
    /// <returns>True if the user confirmed.</returns>
    Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDestructive = false);

    /// <returns>The entered text, or null if the user cancelled.</returns>
    Task<string?> PromptAsync(string title, string message, string initialText);

    /// <returns>The chosen folder's path, or null if the user cancelled.</returns>
    Task<string?> PickFolderAsync(string title, string? startPath);

    Task ShowErrorAsync(string title, string message);

    /// <summary>Shows the "Export clip" dialog and returns when it is closed.</summary>
    Task ShowExportClipAsync(ExportClipViewModel exportClip);

    /// <summary>Shows the "Upload to YouTube" dialog.</summary>
    /// <returns>True if the user confirmed the upload.</returns>
    Task<bool> ShowUploadAsync(UploadDialogViewModel upload);

    /// <summary>Opens a web page in the user's default browser.</summary>
    void OpenInBrowser(Uri uri);

    /// <summary>Puts <paramref name="text"/> on the clipboard, e.g. a link to paste into a chat.</summary>
    Task CopyToClipboardAsync(string text);
}
