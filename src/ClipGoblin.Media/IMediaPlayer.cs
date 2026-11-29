namespace ClipGoblin.Media;

/// <summary>An audio track of the loaded file, as reported by the player.</summary>
/// <param name="Id">The player's track id (1-based in mpv).</param>
public sealed record AudioTrack(int Id, string? Title, string? Language, string? Codec);

/// <summary>
/// Playback controls the UI needs. <see cref="Mpv.MpvPlayer"/> is the real implementation;
/// the abstraction lets view models be tested without libmpv.
/// Events are raised on the UI thread.
/// </summary>
public interface IMediaPlayer : IDisposable
{
    event Action<double>? PositionChanged;

    event Action<double>? DurationChanged;

    event Action<bool>? PausedChanged;

    /// <summary>The loaded file's audio tracks are known (raised after each load).</summary>
    event Action<IReadOnlyList<AudioTrack>>? AudioTracksChanged;

    /// <summary>Playback reached the end (argument null) or failed (argument is the error text).</summary>
    event Action<string?>? PlaybackEnded;

    /// <summary>Volume in percent, 0 to 100.</summary>
    double Volume { get; set; }

    bool Muted { get; set; }

    /// <summary>Playback speed factor, 1 is normal speed.</summary>
    double Speed { get; set; }

    /// <summary>True while the player rests on the last frame because the file has ended.</summary>
    bool IsAtEnd { get; }

    void Load(string path);

    void Stop();

    void TogglePause();

    void SeekAbsolute(double seconds, bool exact = true);

    void SeekRelative(double seconds);

    void FrameStep();

    void FrameBackStep();

    /// <summary>Plays only the given audio track.</summary>
    void SelectAudioTrack(int trackId);

    /// <summary>Mixes the given audio tracks, e.g. game sound and microphone recorded separately.</summary>
    void MixAudioTracks(IReadOnlyList<int> trackIds);
}
