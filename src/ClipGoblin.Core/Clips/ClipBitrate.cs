namespace ClipGoblin.Core.Clips;

/// <summary>Bitrate math for size-limited presets.</summary>
public static class ClipBitrate
{
    /// <summary>Below this the video is too blurry to be worth exporting.</summary>
    public const int MinimumVideoKbps = 150;

    /// <summary>Share of the file taken by the MP4 container itself (headers, index).</summary>
    private const double ContainerOverhead = 0.03;

    /// <summary>
    /// Video bitrate in kbit/s so that video, audio and container fit into <paramref name="targetBytes"/>,
    /// or null if the clip is too long for that size at <see cref="MinimumVideoKbps"/>.
    /// </summary>
    public static int? VideoKbpsForTargetSize(long targetBytes, double durationSeconds, int audioKbps)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationSeconds);

        double usableBits = targetBytes * 8 * (1 - ContainerOverhead);
        double totalKbps = usableBits / durationSeconds / 1000;
        int videoKbps = (int)Math.Floor(totalKbps - audioKbps);
        return videoKbps >= MinimumVideoKbps ? videoKbps : null;
    }

    /// <summary>The longest clip, in seconds, that still fits <paramref name="targetBytes"/>.</summary>
    public static double MaxDurationSeconds(long targetBytes, int audioKbps)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetBytes);

        double usableBits = targetBytes * 8 * (1 - ContainerOverhead);
        return usableBits / ((MinimumVideoKbps + audioKbps) * 1000.0);
    }
}
