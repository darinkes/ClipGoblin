using Avalonia.Controls;
using Avalonia.Interactivity;
using ClipGoblin.App.ViewModels;
using ClipGoblin.Core.YouTube;

namespace ClipGoblin.App.Views;

/// <summary>Closes with "ok" when the upload is confirmed and with null when it is cancelled.</summary>
public partial class UploadWindow : Window
{
    public UploadWindow()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is UploadDialogViewModel viewModel)
        {
            viewModel.Confirmed += OnConfirmed;
        }
    }

    /// <summary>Closing while waiting for the browser sign-in cancels that wait.</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (DataContext is UploadDialogViewModel { Account.IsSigningIn: true } viewModel)
        {
            viewModel.Account.SignInCancelCommand.Execute(null);
        }

        base.OnClosing(e);
    }

    private void OnConfirmed(VideoMetadata metadata)
    {
        Close("ok");
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close(null);
    }
}
