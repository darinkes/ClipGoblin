using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ClipGoblin.App.ViewModels;

namespace ClipGoblin.App.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        var start = await StorageProvider.TryGetFolderFromPathAsync(vm.Folder.Path);
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a replay",
            AllowMultiple = false,
            SuggestedStartLocation = start,
            FileTypeFilter = [new FilePickerFileType("Videos") { Patterns = ["*.mp4", "*.mkv", "*.mov"] }],
        });
        if (files is [var file] && file.TryGetLocalPath() is { } path)
            vm.Load(path);
    }
}
