using ClipGoblin.Core.Library;

namespace ClipGoblin.Tests;

public class RecordingNameParserTests
{
    [Fact]
    public void Nvidia_instant_replay()
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse("Call of Duty  Modern Warfare 2019 2022.01.21 - 20.48.36.05.DVR");

        var expected = new ParsedRecordingName("Call of Duty Modern Warfare 2019", Local(2022, 1, 21, 20, 48, 36), RecordingKind.InstantReplay, null);
        Assert.Equal(expected, parsed);
    }

    [Fact]
    public void Nvidia_instant_replay_with_unix_timestamp_suffix()
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse("Fortnite 2023.04.05 - 17.17.39.02.DVR.1680708188368");

        var expected = new ParsedRecordingName("Fortnite", Local(2023, 4, 5, 17, 17, 39), RecordingKind.InstantReplay, null);
        Assert.Equal(expected, parsed);
    }

    [Fact]
    public void Nvidia_three_digit_fraction()
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse("Battlefield 2042 2021.10.08 - 21.03.11.123.DVR.1633719791000");

        Assert.Equal("Battlefield 2042", parsed.Game);
        Assert.Equal(RecordingKind.InstantReplay, parsed.Kind);
    }

    [Theory]
    [InlineData("Battlefield V 2025.03.16 - 12.01.44.05.Kopftreffer-Kill.DVR", "Kopftreffer-Kill")]
    [InlineData("Battlefield V 2025.03.16 - 11.23.05.02.Nahkampf-Kill.DVR", "Nahkampf-Kill")]
    public void Nvidia_highlight_keeps_label(string name, string label)
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse(name);

        Assert.Equal("Battlefield V", parsed.Game);
        Assert.Equal(RecordingKind.Highlight, parsed.Kind);
        Assert.Equal(label, parsed.Label);
    }

    [Fact]
    public void Nvidia_manual_recording_without_dvr()
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse("Battlefield 2042 Open Beta 2021.10.08 - 21.03.11.05");

        var expected = new ParsedRecordingName("Battlefield 2042 Open Beta", Local(2021, 10, 8, 21, 3, 11), RecordingKind.Recording, null);
        Assert.Equal(expected, parsed);
    }

    [Fact]
    public void Amd_instant_replay()
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse("Path of Exile 2_replay_2026.12.21-00.37");

        var expected = new ParsedRecordingName("Path of Exile 2", Local(2026, 12, 21, 0, 37, 0), RecordingKind.InstantReplay, null);
        Assert.Equal(expected, parsed);
    }

    [Fact]
    public void Amd_manual_desktop_recording_has_no_game()
    {
        // A real name from AMD Software 26.20: a manual recording of the desktop.
        ParsedRecordingName parsed = RecordingNameParser.Parse("unknown_2026.12.21-11.36");

        var expected = new ParsedRecordingName(null, Local(2026, 12, 21, 11, 36, 0), RecordingKind.Recording, null);
        Assert.Equal(expected, parsed);
    }

    [Fact]
    public void Amd_manual_game_recording()
    {
        // A real name from AMD Software 26.20: a manual recording of a game.
        ParsedRecordingName parsed = RecordingNameParser.Parse("Brotato_2026.12.21-12.30");

        var expected = new ParsedRecordingName("Brotato", Local(2026, 12, 21, 12, 30, 0), RecordingKind.Recording, null);
        Assert.Equal(expected, parsed);
    }

    [Fact]
    public void Amd_recording_with_seconds()
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse("Path of Exile 2_2026.12.21-00.37.12");

        var expected = new ParsedRecordingName("Path of Exile 2", Local(2026, 12, 21, 0, 37, 12), RecordingKind.Recording, null);
        Assert.Equal(expected, parsed);
    }

    [Fact]
    public void Amd_record_marker_is_a_recording()
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse("Desktop_record_2026.12.21-00.37");

        Assert.Equal("Desktop", parsed.Game);
        Assert.Equal(RecordingKind.Recording, parsed.Kind);
    }

    [Theory]
    [InlineData("Half_Life_replay_2026.12.21-00.37", "Half_Life")]
    [InlineData("Half_Life_replay_2026.12.21-00.37_2", "Half_Life")]
    public void Amd_game_with_underscore_and_counter(string name, string game)
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse(name);

        Assert.Equal(game, parsed.Game);
        Assert.Equal(RecordingKind.InstantReplay, parsed.Kind);
        Assert.Equal(Local(2026, 12, 21, 0, 37, 0), parsed.RecordedAt);
    }

    [Fact]
    public void Game_bar_recording()
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse("STAR WARS Battlefront II 2022-09-09 13-52-44");

        var expected = new ParsedRecordingName("STAR WARS Battlefront II", Local(2022, 9, 9, 13, 52, 44), RecordingKind.Recording, null);
        Assert.Equal(expected, parsed);
    }

    [Theory]
    [InlineData("Brotato - 2025-10-18 3-24-40 PM", 15)]
    [InlineData("Brotato - 2025-10-18 12-24-40 AM", 0)]
    [InlineData("Brotato - 2025-10-18 12-24-40 PM", 12)]
    public void Twelve_hour_clock(string name, int expectedHour)
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse(name);

        Assert.Equal("Brotato", parsed.Game);
        Assert.Equal(Local(2025, 10, 18, expectedHour, 24, 40), parsed.RecordedAt);
    }

    [Fact]
    public void Obs_recording_has_date_but_no_game()
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse("2020-04-03 15-41-48");

        var expected = new ParsedRecordingName(null, Local(2020, 4, 3, 15, 41, 48), RecordingKind.Recording, null);
        Assert.Equal(expected, parsed);
    }

    [Theory]
    [InlineData("elite")]
    [InlineData("genuconnect-demo1")]
    [InlineData("1")]
    public void Unknown_names_yield_nothing_useful(string name)
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse(name);

        Assert.Equal(new ParsedRecordingName(null, null, RecordingKind.Recording, null), parsed);
    }

    [Fact]
    public void Invalid_date_is_dropped_but_rest_is_kept()
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse("Game 2025.13.40 - 99.99.99.00.DVR");

        Assert.Equal(new ParsedRecordingName("Game", null, RecordingKind.InstantReplay, null), parsed);
    }

    private static DateTime Local(int year, int month, int day, int hour, int minute, int second)
    {
        return new DateTime(year, month, day, hour, minute, second, DateTimeKind.Local);
    }
}
