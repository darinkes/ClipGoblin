using CommunityToolkit.Mvvm.ComponentModel;

namespace ClipGoblin.App.ViewModels;

/// <summary>Switches between the library and the player.</summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    public MainWindowViewModel(LibraryViewModel library, PlayerViewModel player)
    {
        Library = library;
        Player = player;
        Library.PlayRequested += OpenPlayer;
        Player.CloseRequested += () => IsPlayerOpen = false;
    }

    public LibraryViewModel Library { get; }

    public PlayerViewModel Player { get; }

    [ObservableProperty]
    public partial bool IsPlayerOpen { get; set; }

    private void OpenPlayer(RecordingViewModel recording)
    {
        Player.Open(recording);
        IsPlayerOpen = true;
    }
}
