using ClipGoblin.Core.Library;
using ClipGoblin.Media.Ffmpeg;

namespace ClipGoblin.Tests;

public class FfprobeParsingTests
{
    [Fact]
    public void Reads_nvidia_replay_output()
    {
        const string Json = """
            {
              "programs": [],
              "streams": [
                { "codec_name": "h264", "codec_type": "video", "width": 2560, "height": 1440, "avg_frame_rate": "60/1" },
                { "codec_name": "aac", "codec_type": "audio", "avg_frame_rate": "0/0" },
                { "codec_name": "aac", "codec_type": "audio", "avg_frame_rate": "0/0" }
              ],
              "format": { "duration": "30.016000" }
            }
            """;

        MediaInfo info = FfmpegTools.ParseProbeJson(Json);

        Assert.Equal(30.016, info.DurationSeconds, 3);
        Assert.Equal(2560, info.Width);
        Assert.Equal(1440, info.Height);
        Assert.Equal(60, info.FramesPerSecond, 3);
        Assert.Equal("h264", info.VideoCodec);
        Assert.Equal(2, info.AudioTracks);
        Assert.Equal("1440p", info.Resolution);
    }

    [Fact]
    public void Fractional_frame_rate()
    {
        const string Json = """
            {
              "streams": [
                { "codec_type": "video", "codec_name": "hevc", "width": 1920, "height": 1080, "avg_frame_rate": "30000/1001" }
              ],
              "format": {}
            }
            """;

        MediaInfo info = FfmpegTools.ParseProbeJson(Json);

        Assert.Equal(29.97, info.FramesPerSecond, 2);
        Assert.Equal(0, info.DurationSeconds);
    }

    [Fact]
    public void Audio_only_file()
    {
        const string Json = """{ "streams": [ { "codec_type": "audio", "codec_name": "aac" } ] }""";

        MediaInfo info = FfmpegTools.ParseProbeJson(Json);

        Assert.Equal("", info.VideoCodec);
        Assert.Equal(1, info.AudioTracks);
        Assert.Equal("?", info.Resolution);
    }
}
