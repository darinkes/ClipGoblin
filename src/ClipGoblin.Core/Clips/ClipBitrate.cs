namespace ClipGoblin.Core.Clips;

/// <summary>Bitrate math for size-limited presets.</summary>
public static class ClipBitrate
{
    /// <summary>Below this the video is too blurry to be worth exporting.</summary>
    public const int MinimumVideoKbps = 150;

    /// <summary>
    /// Share of the target size kept free: the MP4 container takes about 3 %, and NVENC overshoots
    /// the requested bitrate by up to 8 % on busy game footage even in CBR mode.
    /// </summary>
    private const double SizeHeadroom = 0.12;

    /// <summary>
    /// Video bitrate in kbit/s so that video, audio and container reliably fit into <paramref name="targetBytes"/>,
    /// or null if the clip is too long for that size at <see cref="MinimumVideoKbps"/>.
    /// </summary>
    public static int? VideoKbpsForTargetSize(long targetBytes, double durationSeconds, int audioKbps)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationSeconds);

        double usableBits = targetBytes * 8 * (1 - SizeHeadroom);
        double totalKbps = usableBits / durationSeconds / 1000;
        int videoKbps = (int)Math.Floor(totalKbps - audioKbps);
        return videoKbps >= MinimumVideoKbps ? videoKbps : null;
    }

    /// <summary>The longest clip, in seconds, that still fits <paramref name="targetBytes"/>.</summary>
    public static double MaxDurationSeconds(long targetBytes, int audioKbps)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetBytes);

        double usableBits = targetBytes * 8 * (1 - SizeHeadroom);
        return usableBits / ((MinimumVideoKbps + audioKbps) * 1000.0);
    }
}
