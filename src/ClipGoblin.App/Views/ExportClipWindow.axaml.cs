using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ClipGoblin.App.ViewModels;

namespace ClipGoblin.App.Views;

public partial class ExportClipWindow : Window
{
    public ExportClipWindow()
    {
        InitializeComponent();

        // Tunnel, so Enter exports even when the preset list has focus; the list would swallow it otherwise.
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is ExportClipViewModel viewModel && viewModel.ExportCommand.CanExecute(null))
        {
            viewModel.ExportCommand.Execute(null);
            e.Handled = true;
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is ExportClipViewModel viewModel)
        {
            viewModel.CloseRequested += Close;
        }
    }

    /// <summary>Closing the dialog while exporting cancels the export, so no half-written clip stays behind.</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (DataContext is ExportClipViewModel { IsBusy: true } viewModel)
        {
            viewModel.ExportCancelCommand.Execute(null);
        }

        base.OnClosing(e);
    }

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ExportClipViewModel viewModel)
        {
            return;
        }

        string? folder = Path.GetDirectoryName(viewModel.OutputPath);
        IStorageFolder? startFolder = folder is not null && Directory.Exists(folder)
            ? await StorageProvider.TryGetFolderFromPathAsync(folder)
            : null;

        var options = new FilePickerSaveOptions
        {
            Title = "Save clip as",
            SuggestedFileName = Path.GetFileName(viewModel.OutputPath),
            SuggestedStartLocation = startFolder,
            DefaultExtension = "mp4",
            FileTypeChoices = [new FilePickerFileType("MP4 video") { Patterns = ["*.mp4"] }],
        };
        IStorageFile? file = await StorageProvider.SaveFilePickerAsync(options);
        string? path = file?.TryGetLocalPath();
        if (path is not null)
        {
            viewModel.OutputPath = path;
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}
