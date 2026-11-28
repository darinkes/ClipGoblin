using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ClipGoblin.App.ViewModels;

namespace ClipGoblin.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        IStorageFolder? startFolder = await StorageProvider.TryGetFolderFromPathAsync(viewModel.Folder.Path);
        var options = new FilePickerOpenOptions
        {
            Title = "Open a replay",
            AllowMultiple = false,
            SuggestedStartLocation = startFolder,
            FileTypeFilter = [new FilePickerFileType("Videos") { Patterns = ["*.mp4", "*.mkv", "*.mov"] }],
        };
        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(options);

        string? path = files.Count == 1 ? files[0].TryGetLocalPath() : null;
        if (path is not null)
        {
            viewModel.Load(path);
        }
    }
}
