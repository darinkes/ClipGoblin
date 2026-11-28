namespace ClipGoblin.Core.Library;

/// <summary>Technical facts about a video, read from its container.</summary>
public sealed record MediaInfo(
    double DurationSeconds,
    int Width,
    int Height,
    double FramesPerSecond,
    string VideoCodec,
    int AudioTracks)
{
    /// <summary>Short resolution label such as "1440p", or "?" if unknown.</summary>
    public string Resolution => Height > 0 ? $"{Height}p" : "?";
}
