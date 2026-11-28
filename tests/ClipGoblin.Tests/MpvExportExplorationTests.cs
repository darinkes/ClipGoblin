using System.Diagnostics;
using ClipGoblin.Media.Mpv;

namespace ClipGoblin.Tests;

/// <summary>
/// Throwaway spike: can libmpv cut losslessly and encode with NVENC, and what happens to a second
/// audio track? Set CLIPGOBLIN_EXPORT_SOURCE and CLIPGOBLIN_EXPORT_OUT.
/// </summary>
public sealed class MpvExportExplorationTests
{
    /// <summary>Selects video plus both audio tracks; mpv needs a filter graph to have two audio tracks selected.</summary>
    private const string BothAudioTracks = "[vid1]null[vo];[aid1][aid2]amix=inputs=2[ao]";

    [Theory]
    [InlineData("stream-record")]
    [InlineData("stream-record-both")]
    [InlineData("dump-cache")]
    [InlineData("dump-cache-both")]
    [InlineData("nvenc")]
    [InlineData("nvenc-both")]
    public void Export(string mode)
    {
        string? source = Environment.GetEnvironmentVariable("CLIPGOBLIN_EXPORT_SOURCE");
        string? outputDirectory = Environment.GetEnvironmentVariable("CLIPGOBLIN_EXPORT_OUT");
        Assert.SkipWhen(string.IsNullOrEmpty(source) || string.IsNullOrEmpty(outputDirectory), "Set CLIPGOBLIN_EXPORT_SOURCE and CLIPGOBLIN_EXPORT_OUT.");

        string output = Path.Combine(outputDirectory!, mode + ".mp4");
        File.Delete(output);
        var stopwatch = Stopwatch.StartNew();

        using (var mpv = new HeadlessMpv())
        {
            mpv.SetOption("vo", "null");
            mpv.SetOption("ao", "null");
            mpv.SetOption("untimed", "yes");
            mpv.SetOption("ao-null-untimed", "yes");
            if (mode.EndsWith("-both", StringComparison.Ordinal))
            {
                mpv.SetOption("lavfi-complex", BothAudioTracks);
            }

            if (mode.StartsWith("dump-cache", StringComparison.Ordinal))
            {
                DumpCache(mpv, source!, output);
            }
            else
            {
                mpv.SetOption("start", "10");
                mpv.SetOption("end", "20");
                if (mode.StartsWith("stream-record", StringComparison.Ordinal))
                {
                    mpv.SetOption("stream-record", output);
                }
                else
                {
                    mpv.SetOption("o", output);
                    mpv.SetOption("ovc", "h264_nvenc");
                    mpv.SetOption("ovcopts", "preset=p5,cq=23");
                    mpv.SetOption("oac", "aac");
                    mpv.SetOption("vo", "lavc");
                    mpv.SetOption("ao", "lavc");
                }

                mpv.Initialize();
                mpv.Command("loadfile", source!);
                mpv.WaitForEndFile(TimeSpan.FromMinutes(2), TestContext.Current.CancellationToken);
            }
        }

        File.AppendAllText(
            Path.Combine(outputDirectory!, "export-report.txt"),
            $"{mode}: {stopwatch.ElapsedMilliseconds} ms, {new FileInfo(output).Length / 1024} KiB{Environment.NewLine}");
        Assert.True(File.Exists(output));
    }

    private static void DumpCache(HeadlessMpv mpv, string source, string output)
    {
        mpv.SetOption("pause", "yes");
        mpv.SetOption("cache", "yes");
        mpv.SetOption("demuxer-max-bytes", "4GiB");
        mpv.SetOption("demuxer-readahead-secs", "3600");
        mpv.Initialize();
        mpv.Command("loadfile", source);
        mpv.WaitForFileLoaded(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);

        // The cache is filled in the background; dump-cache can only write what is already cached.
        DateTime deadline = DateTime.UtcNow.AddMinutes(1);
        while (mpv.GetString("demuxer-cache-idle") != "yes" && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(50);
        }

        mpv.Command("dump-cache", "10", "20", output);
    }
}
