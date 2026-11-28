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
