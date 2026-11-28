using Avalonia.Controls;
using Avalonia.Input;
using ClipGoblin.App.ViewModels;

namespace ClipGoblin.App.Views;

public partial class PlayerView : UserControl
{
    public PlayerView()
    {
        InitializeComponent();
    }

    /// <summary>Double-clicking the video toggles full screen, as in most players.</summary>
    private void OnVideoDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is PlayerViewModel viewModel)
        {
            viewModel.ToggleFullScreenCommand.Execute(null);
        }
    }
}
