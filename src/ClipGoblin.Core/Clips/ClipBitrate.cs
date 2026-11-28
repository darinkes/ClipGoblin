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

    /// <summary>Share of the file taken by the MP4 container itself, for size estimates.</summary>
    private const double ContainerOverhead = 0.03;

    /// <summary>Used by encoding presets that set neither a bitrate nor a size.</summary>
    private const int DefaultVideoKbps = 8_000;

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

    /// <summary>
    /// The video bitrate an encoding preset uses for a clip of <paramref name="durationSeconds"/>: its quality
    /// bitrate, lowered when a size limit needs that. Null if the clip is too long for the size limit.
    /// Exporter and dialog both use this, so the size estimate matches the file.
    /// </summary>
    public static int? EffectiveVideoKbps(ExportPreset preset, double durationSeconds)
    {
        int qualityKbps = preset.VideoBitrateKbps ?? DefaultVideoKbps;
        if (preset.TargetSizeBytes is not long targetBytes)
        {
            return qualityKbps;
        }

        int? sizeKbps = VideoKbpsForTargetSize(targetBytes, durationSeconds, preset.AudioBitrateKbps);
        return sizeKbps is null ? null : Math.Min(qualityKbps, sizeKbps.Value);
    }

    /// <summary>Expected file size of an encoded clip, or null for lossless clips and clips too long for the preset.</summary>
    public static long? EstimatedSizeBytes(ExportPreset preset, double durationSeconds)
    {
        if (preset.Video == ClipVideoMode.Copy || EffectiveVideoKbps(preset, durationSeconds) is not int videoKbps)
        {
            return null;
        }

        double totalBits = (videoKbps + preset.AudioBitrateKbps) * 1000.0 * durationSeconds;
        return (long)(totalBits / 8 * (1 + ContainerOverhead));
    }

    /// <summary>The longest clip, in seconds, that still fits <paramref name="targetBytes"/>.</summary>
    public static double MaxDurationSeconds(long targetBytes, int audioKbps)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetBytes);

        double usableBits = targetBytes * 8 * (1 - SizeHeadroom);
        return usableBits / ((MinimumVideoKbps + audioKbps) * 1000.0);
    }
}
