using System.Globalization;
using System.Text.RegularExpressions;

namespace ClipGoblin.Core.Library;

public enum RecordingKind
{
    /// <summary>Saved from the Instant Replay buffer (NVIDIA: ".DVR" in the name, AMD: "_replay_").</summary>
    InstantReplay,

    /// <summary>NVIDIA Highlight: an automatic replay with a label from the game, e.g. "Headshot".</summary>
    Highlight,

    /// <summary>Anything else: manual recordings, OBS, Game Bar, unknown files.</summary>
    Recording,

    /// <summary>A clip exported by ClipGoblin (saved in a "Clips" folder).</summary>
    Clip,
}

/// <summary>What can be read from a recording's file name (without extension).</summary>
public sealed record ParsedRecordingName(string? Game, DateTime? RecordedAt, RecordingKind Kind, string? Label);

/// <summary>
/// Understands the file names written by NVIDIA (GeForce Experience / NVIDIA App), AMD Software
/// (Radeon ReLive), Xbox Game Bar and OBS.
/// </summary>
public static partial class RecordingNameParser
{
    /// <summary>The game name AMD writes (in the file and folder name) when it recorded the desktop.</summary>
    public const string AmdUnknownGame = "unknown";

    /// <summary>
    /// NVIDIA style, for example:
    /// <list type="bullet">
    /// <item>"Battlefield V 2025.03.16 - 12.01.44.05.Kopftreffer-Kill.DVR" (Highlight with label)</item>
    /// <item>"Fortnite 2023.04.05 - 17.17.39.02.DVR.1680708188368" (Instant Replay with timestamp suffix)</item>
    /// <item>"Game 2022.01.21 - 20.48.36.05" (manual recording, no ".DVR")</item>
    /// </list>
    /// The negative lookahead keeps "DVR" from being taken as a Highlight label.
    /// </summary>
    [GeneratedRegex("""
        ^(?<game>.+?)\s+
        (?<year>\d{4})\.(?<month>\d{2})\.(?<day>\d{2})
        \s+-\s+
        (?<hour>\d{2})\.(?<minute>\d{2})\.(?<second>\d{2})\.\d{2,3}
        (?:\.(?!DVR(?:\.|$))(?<label>[^.]+))?
        (?<dvr>\.DVR)?
        (?:\.\d+)?$
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant)]
    private static partial Regex NvidiaPattern();

    /// <summary>
    /// AMD Software (Radeon ReLive) style, for example:
    /// <list type="bullet">
    /// <item>"Path of Exile 2_replay_2026.12.21-00.37" (Instant Replay, minutes only)</item>
    /// <item>"Brotato_2026.12.21-12.30" (manual recording)</item>
    /// <item>"unknown_2026.12.21-11.36" (manual desktop recording: AMD writes "unknown" for no game)</item>
    /// <item>"Path of Exile 2_2026.12.21-00.37.12" (with seconds, in case AMD ever adds them)</item>
    /// <item>"Desktop_replay_2026.12.21-00.37_1" (counter added when the name already exists)</item>
    /// </list>
    /// The game is taken lazily, so a game name with "_" in it stays whole.
    /// </summary>
    [GeneratedRegex("""
        ^(?<game>.+?)_
        (?:(?<kind>replay|record)_)?
        (?<year>\d{4})\.(?<month>\d{2})\.(?<day>\d{2})
        -
        (?<hour>\d{2})\.(?<minute>\d{2})(?:\.(?<second>\d{2}))?
        (?:_\d+)?$
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AmdPattern();

    /// <summary>
    /// Dashed date style, for example:
    /// <list type="bullet">
    /// <item>"STAR WARS Battlefront II 2022-09-09 13-52-44" (Xbox Game Bar)</item>
    /// <item>"Brotato - 2025-10-18 3-24-40 PM" (NVIDIA App, 12-hour clock)</item>
    /// <item>"2020-04-03 15-41-48" (OBS, no game)</item>
    /// </list>
    /// </summary>
    [GeneratedRegex("""
        ^(?:(?<game>.+?)\s*-?\s+)?
        (?<year>\d{4})-(?<month>\d{2})-(?<day>\d{2})
        \s+
        (?<hour>\d{1,2})-(?<minute>\d{2})-(?<second>\d{2})
        (?:\s*(?<ampm>[AaPp][Mm]))?$
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant)]
    private static partial Regex DashedPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    public static ParsedRecordingName Parse(string fileNameWithoutExtension)
    {
        string name = fileNameWithoutExtension.Trim();

        Match nvidia = NvidiaPattern().Match(name);
        if (nvidia.Success)
        {
            string? label = nvidia.Groups["label"].Success ? nvidia.Groups["label"].Value : null;
            bool isReplay = nvidia.Groups["dvr"].Success;
            RecordingKind kind = GetNvidiaKind(isReplay, label);
            string? game = NormalizeGame(nvidia.Groups["game"].Value);
            return new ParsedRecordingName(game, ReadDate(nvidia), kind, label);
        }

        Match amd = AmdPattern().Match(name);
        if (amd.Success)
        {
            RecordingKind kind = GetAmdKind(amd.Groups["kind"]);
            string? game = NormalizeGame(amd.Groups["game"].Value);
            if (string.Equals(game, AmdUnknownGame, StringComparison.OrdinalIgnoreCase))
            {
                game = null;
            }

            return new ParsedRecordingName(game, ReadDate(amd), kind, null);
        }

        Match dashed = DashedPattern().Match(name);
        if (dashed.Success)
        {
            string? game = dashed.Groups["game"].Success ? NormalizeGame(dashed.Groups["game"].Value) : null;
            return new ParsedRecordingName(game, ReadDate(dashed), RecordingKind.Recording, null);
        }

        return new ParsedRecordingName(null, null, RecordingKind.Recording, null);
    }

    /// <summary>
    /// Collapses whitespace in a game name. NVIDIA replaces characters that are invalid in file names
    /// (such as ':') with spaces, giving "Call of Duty  Modern Warfare"; this makes folder and file names agree.
    /// </summary>
    public static string? NormalizeGame(string? game)
    {
        if (string.IsNullOrWhiteSpace(game))
        {
            return null;
        }

        return Whitespace().Replace(game.Trim(), " ");
    }

    private static RecordingKind GetNvidiaKind(bool isReplay, string? label)
    {
        if (!isReplay)
        {
            return RecordingKind.Recording;
        }

        return label is null ? RecordingKind.InstantReplay : RecordingKind.Highlight;
    }

    private static RecordingKind GetAmdKind(Group kind)
    {
        bool isReplay = kind.Success && kind.Value.Equals("replay", StringComparison.OrdinalIgnoreCase);
        return isReplay ? RecordingKind.InstantReplay : RecordingKind.Recording;
    }

    private static DateTime? ReadDate(Match match)
    {
        int year = ReadInt(match, "year");
        int month = ReadInt(match, "month");
        int day = ReadInt(match, "day");
        int hour = ReadInt(match, "hour");
        int minute = ReadInt(match, "minute");

        // AMD Instant Replays name only the minute.
        int second = match.Groups["second"].Success ? ReadInt(match, "second") : 0;

        Group amPm = match.Groups["ampm"];
        if (amPm.Success)
        {
            if (hour is < 1 or > 12)
            {
                return null;
            }

            bool isPm = char.ToUpperInvariant(amPm.Value[0]) == 'P';

            // 12 AM is midnight (0), 12 PM is noon (12).
            hour = (hour % 12) + (isPm ? 12 : 0);
        }

        try
        {
            return new DateTime(year, month, day, hour, minute, second, DateTimeKind.Local);
        }
        catch (ArgumentOutOfRangeException)
        {
            // It looked like a date but isn't a valid one, e.g. month 13.
            return null;
        }
    }

    private static int ReadInt(Match match, string group)
    {
        return int.Parse(match.Groups[group].ValueSpan, CultureInfo.InvariantCulture);
    }
}
