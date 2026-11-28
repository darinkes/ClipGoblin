using System.Globalization;

namespace ClipGoblin.App.Services;

/// <summary>Human-friendly formatting for sizes, durations and dates.</summary>
public static class Format
{
    private static readonly string[] s_sizeUnits = ["B", "KB", "MB", "GB", "TB"];

    /// <summary>Formats a byte count, e.g. "13.9 GB" or "244 MB".</summary>
    public static string Size(long bytes)
    {
        double value = bytes;
        int unitIndex = 0;
        while (value >= 1024 && unitIndex < s_sizeUnits.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        // One decimal place only where it adds information: "1.5 GB", but "244 MB".
        string numberFormat = unitIndex == 0 || value >= 100 ? "0" : "0.0";
        return value.ToString(numberFormat, CultureInfo.CurrentCulture) + " " + s_sizeUnits[unitIndex];
    }

    /// <summary>Formats a duration as "m:ss" or "h:mm:ss"; empty if unknown.</summary>
    public static string Duration(double seconds)
    {
        if (seconds <= 0 || double.IsNaN(seconds))
        {
            return "";
        }

        var time = TimeSpan.FromSeconds(Math.Round(seconds));
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }

    /// <summary>
    /// Formats a position in a video with tenths of a second, e.g. "0:03.0" or "1:02:05.5",
    /// for places where a rounded second would be misleading (playback time, clip marks).
    /// </summary>
    public static string Position(double seconds)
    {
        // Truncate to tenths instead of rounding, so 5.98 s shows as 0:05.9 like the player does.
        var time = TimeSpan.FromSeconds(Math.Floor(Math.Max(0, seconds) * 10) / 10);
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss\.f") : time.ToString(@"m\:ss\.f");
    }

    public static string Date(DateTime localTime)
    {
        return localTime.ToString("g", CultureInfo.CurrentCulture);
    }
}
