using Avalonia.Controls;
using Avalonia.Input;
using ClipGoblin.App.ViewModels;

namespace ClipGoblin.App.Views;

public partial class LibraryView : UserControl
{
    public LibraryView()
    {
        InitializeComponent();
    }

    /// <summary>Double-clicking a card plays it (the first click already selected it).</summary>
    private void OnRecordingDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is LibraryViewModel viewModel && viewModel.PlayCommand.CanExecute(null))
        {
            viewModel.PlayCommand.Execute(null);
        }
    }
}
