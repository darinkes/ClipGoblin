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

    /// <summary>Opens the player on the recordings currently shown, so Previous/Next follow the library's order.</summary>
    private void OpenPlayer(RecordingViewModel recording)
    {
        List<RecordingViewModel> playlist = [.. Library.Recordings];
        Player.Open(playlist, playlist.IndexOf(recording));
        IsPlayerOpen = true;
    }
}
