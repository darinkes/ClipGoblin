using Avalonia.Controls;
using Avalonia.Interactivity;
using ClipGoblin.App.Resources;

namespace ClipGoblin.App.Views;

/// <summary>
/// Small modal dialog for confirmations, text prompts and errors.
/// The result is the entered text (prompt), "" (confirmed without input) or null (cancelled).
/// </summary>
public partial class MessageDialog : Window
{
    public MessageDialog()
    {
        InitializeComponent();
    }

    /// <param name="isDestructive">Shows the confirm button in red so it never looks like an ordinary OK.</param>
    public static MessageDialog Confirm(string title, string message, string confirmText, bool isDestructive)
    {
        MessageDialog dialog = Create(title, message, confirmText, showCancel: true, initialText: null);
        if (isDestructive)
        {
            dialog.ConfirmButton.Classes.Remove("accent");
            dialog.ConfirmButton.Classes.Add("dangerFilled");
        }

        return dialog;
    }

    public static MessageDialog Prompt(string title, string message, string initialText)
    {
        return Create(title, message, CommonStrings.Ok, showCancel: true, initialText);
    }

    public static MessageDialog Error(string title, string message)
    {
        return Create(title, message, CommonStrings.Ok, showCancel: false, initialText: null);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (InputBox.IsVisible)
        {
            InputBox.Focus();
            InputBox.SelectAll();
        }
    }

    private static MessageDialog Create(string title, string message, string confirmText, bool showCancel, string? initialText)
    {
        var dialog = new MessageDialog { Title = title };
        dialog.MessageText.Text = message;
        dialog.ConfirmButton.Content = confirmText;
        dialog.CancelButton.IsVisible = showCancel;
        if (initialText is not null)
        {
            dialog.InputBox.IsVisible = true;
            dialog.InputBox.Text = initialText;
        }

        return dialog;
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        string result = InputBox.IsVisible ? InputBox.Text ?? "" : "";
        Close(result);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close(null);
    }
}
