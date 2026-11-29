using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using ClipGoblin.App.ViewModels;

namespace ClipGoblin.App.Views;

public partial class MainWindow : Window
{
    private PlayerViewModel? _player;
    private WindowState _stateBeforeFullScreen = WindowState.Normal;

    public MainWindow()
    {
        InitializeComponent();
        PlayerPanel.PropertyChanged += OnPlayerPanelPropertyChanged;
        SettingsPanel.PropertyChanged += OnSettingsPanelPropertyChanged;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_player is not null)
        {
            _player.PropertyChanged -= OnPlayerPropertyChanged;
        }

        _player = (DataContext as MainWindowViewModel)?.Player;
        if (_player is not null)
        {
            _player.PropertyChanged += OnPlayerPropertyChanged;
        }
    }

    /// <summary>Gives the settings keyboard focus when they open, so Esc goes back right away.</summary>
    private void OnSettingsPanelPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && SettingsPanel.IsVisible)
        {
            SettingsPage.Focus();
        }
    }

    /// <summary>Gives the player keyboard focus when it opens, so its shortcuts work right away.</summary>
    private void OnPlayerPanelPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && PlayerPanel.IsVisible)
        {
            PlayerPage.Focus();
        }
    }

    /// <summary>Full screen is a window concern, so the window follows the player's IsFullScreen flag.</summary>
    private void OnPlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PlayerViewModel.IsFullScreen) || _player is null)
        {
            return;
        }

        if (_player.IsFullScreen)
        {
            _stateBeforeFullScreen = WindowState;
            WindowState = WindowState.FullScreen;
        }
        else
        {
            WindowState = _stateBeforeFullScreen;
        }

        PlayerPage.Focus();
    }
}
