using Avalonia;
using Avalonia.Controls;

namespace ClipGoblin.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        PlayerPanel.PropertyChanged += OnPlayerPanelPropertyChanged;
    }

    /// <summary>Gives the player keyboard focus when it opens, so its shortcuts work right away.</summary>
    private void OnPlayerPanelPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && PlayerPanel.IsVisible)
        {
            PlayerPage.Focus();
        }
    }
}
