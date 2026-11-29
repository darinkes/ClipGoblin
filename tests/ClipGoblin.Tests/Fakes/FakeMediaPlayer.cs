using ClipGoblin.Media;

namespace ClipGoblin.Tests.Fakes;

/// <summary>Records what the view model asks the player to do and lets tests raise player events.</summary>
internal sealed class FakeMediaPlayer : IMediaPlayer
{
    public event Action<double>? PositionChanged;

    public event Action<double>? DurationChanged;

    public event Action<bool>? PausedChanged;

    public event Action<IReadOnlyList<AudioTrack>>? AudioTracksChanged;

    public event Action<string?>? PlaybackEnded;

    public double Volume { get; set; } = 100;

    public bool Muted { get; set; }

    public double Speed { get; set; } = 1;

    public string? LoadedPath { get; private set; }

    public List<double> AbsoluteSeeks { get; } = [];

    public List<double> RelativeSeeks { get; } = [];

    public int? SelectedAudioTrack { get; private set; }

    public IReadOnlyList<int>? MixedAudioTracks { get; private set; }

    public bool IsStopped { get; private set; }

    public void Load(string path)
    {
        LoadedPath = path;
        IsStopped = false;
    }

    public void Stop()
    {
        IsStopped = true;
    }

    public bool IsAtEnd { get; set; }

    public int TogglePauseCount { get; private set; }

    public void TogglePause()
    {
        TogglePauseCount++;
    }

    public void SeekAbsolute(double seconds, bool exact = true)
    {
        AbsoluteSeeks.Add(seconds);
    }

    public void SeekRelative(double seconds)
    {
        RelativeSeeks.Add(seconds);
    }

    public void FrameStep()
    {
    }

    public void FrameBackStep()
    {
    }

    public void SelectAudioTrack(int trackId)
    {
        SelectedAudioTrack = trackId;
        MixedAudioTracks = null;
    }

    public void MixAudioTracks(IReadOnlyList<int> trackIds)
    {
        MixedAudioTracks = trackIds;
        SelectedAudioTrack = null;
    }

    public void Dispose()
    {
    }

    public void RaisePositionChanged(double seconds)
    {
        PositionChanged?.Invoke(seconds);
    }

    public void RaiseAudioTracksChanged(params AudioTrack[] tracks)
    {
        AudioTracksChanged?.Invoke(tracks);
    }

    public void RaisePlaybackEnded(string? error)
    {
        PlaybackEnded?.Invoke(error);
    }

    public void RaiseDurationChanged(double seconds)
    {
        DurationChanged?.Invoke(seconds);
    }

    public void RaisePausedChanged(bool paused)
    {
        PausedChanged?.Invoke(paused);
    }
}
