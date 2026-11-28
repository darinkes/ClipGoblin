using System.Globalization;
using System.Text.RegularExpressions;

namespace ClipGoblin.Core.Library;

public enum RecordingKind
{
    /// <summary>Saved from the NVIDIA Instant Replay buffer (".DVR").</summary>
    InstantReplay,
    /// <summary>NVIDIA Highlight: an automatic replay with a game-provided label, e.g. "Headshot".</summary>
    Highlight,
    /// <summary>Anything else: manual recordings, OBS, Game Bar, unknown files.</summary>
    Recording,
}

/// <summary>What can be read from a recording's file name (without extension).</summary>
public sealed record ParsedRecordingName(string? Game, DateTime? RecordedAt, RecordingKind Kind, string? Label);

/// <summary>
/// Understands the file names written by NVIDIA (GeForce Experience / NVIDIA App), Xbox Game Bar and OBS.
/// </summary>
public static partial class RecordingNameParser
{
    // NVIDIA: "Battlefield V 2025.03.16 - 12.01.44.05.Kopftreffer-Kill.DVR.mp4"
    //         "Fortnite 2023.04.05 - 17.17.39.02.DVR.1680708188368.mp4"
    //         "Game 2022.01.21 - 20.48.36.05.mp4" (manual recording, no .DVR)
    [GeneratedRegex("""
        ^(?<game>.+?)\s+
        (?<y>\d{4})\.(?<mo>\d{2})\.(?<d>\d{2})\s+-\s+(?<h>\d{2})\.(?<mi>\d{2})\.(?<s>\d{2})\.\d{2,3}
        (?:\.(?!DVR(?:\.|$))(?<label>[^.]+))?
        (?<dvr>\.DVR)?
        (?:\.\d+)?$
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant)]
    private static partial Regex NvidiaPattern();

    // Game Bar: "STAR WARS Battlefront II 2022-09-09 13-52-44"
    // NVIDIA App: "Brotato - 2025-10-18 3-24-40 PM"
    // OBS: "2020-04-03 15-41-48"
    [GeneratedRegex("""
        ^(?:(?<game>.+?)\s*-?\s+)?
        (?<y>\d{4})-(?<mo>\d{2})-(?<d>\d{2})\s+(?<h>\d{1,2})-(?<mi>\d{2})-(?<s>\d{2})
        (?:\s*(?<ampm>[AaPp][Mm]))?$
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant)]
    private static partial Regex DashedPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    public static ParsedRecordingName Parse(string fileNameWithoutExtension)
    {
        var name = fileNameWithoutExtension.Trim();

        var m = NvidiaPattern().Match(name);
        if (m.Success)
        {
            var label = m.Groups["label"].Success ? m.Groups["label"].Value : null;
            var kind = !m.Groups["dvr"].Success ? RecordingKind.Recording
                : label is null ? RecordingKind.InstantReplay
                : RecordingKind.Highlight;
            return new(NormalizeGame(m.Groups["game"].Value), ReadDate(m), kind, label);
        }

        m = DashedPattern().Match(name);
        if (m.Success)
        {
            var game = m.Groups["game"].Success ? NormalizeGame(m.Groups["game"].Value) : null;
            return new(game, ReadDate(m), RecordingKind.Recording, null);
        }

        return new(null, null, RecordingKind.Recording, null);
    }

    /// <summary>
    /// NVIDIA replaces characters that are invalid in file names (e.g. ':') with spaces,
    /// giving "Call of Duty  Modern Warfare". Collapse whitespace so folder and file names agree.
    /// </summary>
    public static string? NormalizeGame(string? game)
    {
        if (string.IsNullOrWhiteSpace(game)) return null;
        return Whitespace().Replace(game.Trim(), " ");
    }

    private static DateTime? ReadDate(Match m)
    {
        int Int(string group) => int.Parse(m.Groups[group].ValueSpan, CultureInfo.InvariantCulture);

        var hour = Int("h");
        if (m.Groups["ampm"].Success)
        {
            if (hour is < 1 or > 12) return null;
            var pm = char.ToUpperInvariant(m.Groups["ampm"].Value[0]) == 'P';
            hour = hour % 12 + (pm ? 12 : 0);
        }

        try
        {
            return new DateTime(Int("y"), Int("mo"), Int("d"), hour, Int("mi"), Int("s"), DateTimeKind.Local);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;   // looked like a date but isn't one (e.g. month 13)
        }
    }
}
