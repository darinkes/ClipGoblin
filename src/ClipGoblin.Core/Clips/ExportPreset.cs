namespace ClipGoblin.Core.Clips;

public enum ClipVideoMode
{
    /// <summary>Copies the original streams: no quality loss, but the clip starts at a keyframe.</summary>
    Copy,

    /// <summary>Re-encodes the video, which allows scaling and size limits.</summary>
    Encode,
}

public enum ClipAudio
{
    /// <summary>Every audio track of the recording, each kept separately (game and microphone).</summary>
    AllTracks,

    /// <summary>Only the track chosen in the player.</summary>
    SingleTrack,

    /// <summary>All tracks mixed into one.</summary>
    Mixed,
}

/// <summary>How a clip is exported. The built-in presets cover the common targets.</summary>
public sealed record ExportPreset(
    string Id,
    string Name,
    ClipVideoMode Video,
    int? MaxHeight,
    int? MaxFramesPerSecond,
    int? VideoBitrateKbps,
    long? TargetSizeBytes,
    int AudioBitrateKbps)
{
    public static ExportPreset Lossless { get; } = new(
        "lossless", "Lossless (original quality)", ClipVideoMode.Copy,
        MaxHeight: null, MaxFramesPerSecond: null, VideoBitrateKbps: null, TargetSizeBytes: null, AudioBitrateKbps: 0);

    public static ExportPreset YouTube1080p60 { get; } = new(
        "youtube-1080p60", "YouTube 1080p60", ClipVideoMode.Encode,
        MaxHeight: 1080, MaxFramesPerSecond: 60, VideoBitrateKbps: 12_000, TargetSizeBytes: null, AudioBitrateKbps: 192);

    /// <summary>
    /// Discord's upload limit without Nitro is 10 MB; decimal megabytes keep a little headroom. Short clips
    /// stay at the 720p30 quality bitrate instead of filling the limit.
    /// </summary>
    public static ExportPreset Discord10MB { get; } = new(
        "discord-10mb", "Discord (under 10 MB)", ClipVideoMode.Encode,
        MaxHeight: 720, MaxFramesPerSecond: 30, VideoBitrateKbps: 4_000, TargetSizeBytes: 10_000_000, AudioBitrateKbps: 96);

    public static IReadOnlyList<ExportPreset> All { get; } = [Lossless, YouTube1080p60, Discord10MB];

    /// <summary>
    /// Audio choices this preset can produce. Copying keeps tracks as they are, so it cannot mix them;
    /// mpv's encoder writes a single audio track, so encoding cannot keep them apart.
    /// </summary>
    public IReadOnlyList<ClipAudio> SupportedAudio => Video == ClipVideoMode.Copy
        ? [ClipAudio.AllTracks, ClipAudio.SingleTrack]
        : [ClipAudio.Mixed, ClipAudio.SingleTrack];
}
