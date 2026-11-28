using System.Diagnostics;
using ClipGoblin.Media.Mpv;

namespace ClipGoblin.Tests;

/// <summary>Throwaway spike: can libmpv cut losslessly and encode with NVENC? Set CLIPGOBLIN_EXPORT_SOURCE and CLIPGOBLIN_EXPORT_OUT.</summary>
public sealed class MpvExportExplorationTests
{
    [Theory]
    [InlineData("stream-record")]
    [InlineData("nvenc")]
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
            mpv.SetOption("start", "10");
            mpv.SetOption("end", "20");
            mpv.SetOption("aid", "1");
            if (mode == "stream-record")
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

        File.AppendAllText(
            Path.Combine(outputDirectory!, "export-report.txt"),
            $"{mode}: {stopwatch.ElapsedMilliseconds} ms, {new FileInfo(output).Length / 1024} KiB{Environment.NewLine}");
        Assert.True(File.Exists(output));
    }
}
