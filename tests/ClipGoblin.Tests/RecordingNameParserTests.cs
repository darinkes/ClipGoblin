using ClipGoblin.Core.Library;

namespace ClipGoblin.Tests;

public class RecordingNameParserTests
{
    private static DateTime At(int y, int mo, int d, int h, int mi, int s) => new(y, mo, d, h, mi, s, DateTimeKind.Local);

    [Fact]
    public void Nvidia_instant_replay()
    {
        var p = RecordingNameParser.Parse("Call of Duty  Modern Warfare 2019 2022.01.21 - 20.48.36.05.DVR");
        Assert.Equal(new ParsedRecordingName("Call of Duty Modern Warfare 2019", At(2022, 1, 21, 20, 48, 36), RecordingKind.InstantReplay, null), p);
    }

    [Fact]
    public void Nvidia_instant_replay_with_unix_timestamp_suffix()
    {
        var p = RecordingNameParser.Parse("Fortnite 2023.04.05 - 17.17.39.02.DVR.1680708188368");
        Assert.Equal(new ParsedRecordingName("Fortnite", At(2023, 4, 5, 17, 17, 39), RecordingKind.InstantReplay, null), p);
    }

    [Fact]
    public void Nvidia_three_digit_fraction()
    {
        var p = RecordingNameParser.Parse("Battlefield 2042 2021.10.08 - 21.03.11.123.DVR.1633719791000");
        Assert.Equal("Battlefield 2042", p.Game);
        Assert.Equal(RecordingKind.InstantReplay, p.Kind);
    }

    [Theory]
    [InlineData("Battlefield V 2025.03.16 - 12.01.44.05.Kopftreffer-Kill.DVR", "Kopftreffer-Kill")]
    [InlineData("Battlefield V 2025.03.16 - 11.23.05.02.Nahkampf-Kill.DVR", "Nahkampf-Kill")]
    public void Nvidia_highlight_keeps_label(string name, string label)
    {
        var p = RecordingNameParser.Parse(name);
        Assert.Equal("Battlefield V", p.Game);
        Assert.Equal(RecordingKind.Highlight, p.Kind);
        Assert.Equal(label, p.Label);
    }

    [Fact]
    public void Nvidia_manual_recording_without_dvr()
    {
        var p = RecordingNameParser.Parse("Battlefield 2042 Open Beta 2021.10.08 - 21.03.11.05");
        Assert.Equal(new ParsedRecordingName("Battlefield 2042 Open Beta", At(2021, 10, 8, 21, 3, 11), RecordingKind.Recording, null), p);
    }

    [Fact]
    public void Game_bar_recording()
    {
        var p = RecordingNameParser.Parse("STAR WARS Battlefront II 2022-09-09 13-52-44");
        Assert.Equal(new ParsedRecordingName("STAR WARS Battlefront II", At(2022, 9, 9, 13, 52, 44), RecordingKind.Recording, null), p);
    }

    [Theory]
    [InlineData("Brotato - 2025-10-18 3-24-40 PM", 15)]
    [InlineData("Brotato - 2025-10-18 12-24-40 AM", 0)]
    [InlineData("Brotato - 2025-10-18 12-24-40 PM", 12)]
    public void Twelve_hour_clock(string name, int expectedHour)
    {
        var p = RecordingNameParser.Parse(name);
        Assert.Equal("Brotato", p.Game);
        Assert.Equal(At(2025, 10, 18, expectedHour, 24, 40), p.RecordedAt);
    }

    [Fact]
    public void Obs_recording_has_date_but_no_game()
    {
        var p = RecordingNameParser.Parse("2020-04-03 15-41-48");
        Assert.Equal(new ParsedRecordingName(null, At(2020, 4, 3, 15, 41, 48), RecordingKind.Recording, null), p);
    }

    [Theory]
    [InlineData("elite")]
    [InlineData("genuconnect-demo1")]
    [InlineData("1")]
    public void Unknown_names_yield_nothing_useful(string name)
    {
        Assert.Equal(new ParsedRecordingName(null, null, RecordingKind.Recording, null), RecordingNameParser.Parse(name));
    }

    [Fact]
    public void Invalid_date_is_dropped_but_rest_is_kept()
    {
        var p = RecordingNameParser.Parse("Game 2025.13.40 - 99.99.99.00.DVR");
        Assert.Equal(new ParsedRecordingName("Game", null, RecordingKind.InstantReplay, null), p);
    }
}
