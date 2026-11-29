using System.Diagnostics;
using System.Globalization;
using ClipGoblin.Core.Clips;
using ClipGoblin.Core.Library;
using ClipGoblin.Media.Mpv;

namespace ClipGoblin.Media.Export;

/// <summary>
/// Exports clips with headless libmpv instances: lossless clips through mpv's demuxer cache
/// (dump-cache, which copies packets of every selected track), encoded clips through mpv's
/// encoding mode with the GPU's H.264 encoder or, without one, Windows' Media Foundation encoder.
/// The LGPL libmpv build has neither x264 nor OpenH264.
/// </summary>
public sealed class MpvClipExporter : IClipExporter
{
    private const string NvidiaEncoder = "h264_nvenc";
    private const string MediaFoundationEncoder = "h264_mf";

    /// <summary>Extra cache room on top of the estimated clip size, for keyframe lead-in and bitrate peaks.</summary>
    private const long CacheHeadroomBytes = 128L * 1024 * 1024;

    /// <summary>GPU encoders in order of preference: NVIDIA, AMD, Intel.</summary>
    private static readonly string[] s_hardwareEncoders = [NvidiaEncoder, "h264_amf", "h264_qsv"];

    private static readonly TimeSpan s_openTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_progressInterval = TimeSpan.FromMilliseconds(100);

    private readonly Lazy<Task<Encoders>> _encoders;

    public MpvClipExporter()
    {
        _encoders = new(() => Task.Run(DetectEncoders));
    }

    /// <summary>For tests: pretend the machine has exactly these encoders, e.g. to try the fallback.</summary>
    internal MpvClipExporter(ExportCapabilities capabilities)
    {
        var encoders = new Encoders(
            capabilities.HardwareH264 ? NvidiaEncoder : null,
            capabilities.SoftwareH264 ? MediaFoundationEncoder : null);
        _encoders = new(Task.FromResult(encoders));
    }

    public async Task<ExportCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        Encoders encoders = await _encoders.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        return encoders.Capabilities;
    }

    public Task<double> GetLosslessStartAsync(string sourcePath, double startSeconds, CancellationToken cancellationToken = default)
    {
        return Task.Run(() => FindKeyframeAtOrBefore(sourcePath, startSeconds, cancellationToken), cancellationToken);
    }

    public async Task ExportAsync(ExportRequest request, IProgress<ExportProgress>? progress, CancellationToken cancellationToken = default)
    {
        string? error = request.Validate();
        if (error is not null)
        {
            throw new ArgumentException(error, nameof(request));
        }

        Encoders encoders = await _encoders.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (!encoders.Capabilities.Supports(request.Preset))
        {
            throw new ArgumentException($"\"{request.Preset.Name}\" needs an H.264 encoder, and none is available.", nameof(request));
        }

        await Task.Run(() => Export(request, encoders, progress, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    private static void Export(ExportRequest request, Encoders encoders, IProgress<ExportProgress>? progress, CancellationToken cancellationToken)
    {
        MediaInfo source = ProbeSource(request.SourcePath, cancellationToken);
        if (request.Range.EndSeconds > source.DurationSeconds + 0.5)
        {
            throw new ArgumentException("The clip ends after the end of the recording.", nameof(request));
        }

        if (request.Audio == ClipAudio.SingleTrack && (request.AudioTrackId < 1 || request.AudioTrackId > source.AudioTracks))
        {
            throw new ArgumentException($"The recording has no audio track {request.AudioTrackId}.", nameof(request));
        }

        if (request.Preset.Video == ClipVideoMode.Encode && ClipBitrate.EffectiveVideoKbps(request.Preset, request.Range.DurationSeconds) is null)
        {
            throw new ArgumentException($"The clip is too long for \"{request.Preset.Name}\".", nameof(request));
        }

        // The clip is written under a temporary name and only renamed once it is complete.
        string partialPath = Path.ChangeExtension(request.OutputPath, ".partial.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(request.OutputPath))!);
        try
        {
            var reporter = new ProgressReporter(progress);
            if (request.Preset.Video == ClipVideoMode.Copy)
            {
                CopyClip(request, source, partialPath, reporter, cancellationToken);
            }
            else
            {
                string encoder = (encoders.Hardware ?? encoders.Software)!;
                EncodeClip(request, source, encoder, partialPath, reporter, cancellationToken);
            }

            if (!File.Exists(partialPath) || new FileInfo(partialPath).Length == 0)
            {
                throw new ClipExportException("mpv did not write the clip.");
            }

            File.Move(partialPath, request.OutputPath, overwrite: true);
            reporter.ReportFinished();
        }
        catch (MpvException exception)
        {
            // Only mpv's reason: the export dialog says that saving failed, in the user's language.
            throw new ClipExportException(exception.Message, exception);
        }
        finally
        {
            File.Delete(partialPath);
        }
    }

    private static void CopyClip(ExportRequest request, MediaInfo source, string partialPath, ProgressReporter reporter, CancellationToken cancellationToken)
    {
        ClipRange range = request.Range;
        using var mpv = new HeadlessMpv();
        mpv.SetOption("vo", "null");
        mpv.SetOption("ao", "null");
        mpv.SetOption("pause", "yes");
        mpv.SetOption("cache", "yes");
        mpv.SetOption("start", Format(range.StartSeconds));

        // A keyframe seek leaves the position on the keyframe the clip will start with.
        mpv.SetOption("hr-seek", "no");
        mpv.SetOption("demuxer-readahead-secs", Format(range.DurationSeconds + 5));
        // Even paused, the decoder consumes the first packets after the seek. Without a back buffer
        // the cache drops them and the clip loses its first keyframe interval.
        string cacheBytes = EstimateCacheBytes(request, source).ToString(CultureInfo.InvariantCulture);
        mpv.SetOption("demuxer-max-bytes", cacheBytes);
        mpv.SetOption("demuxer-max-back-bytes", cacheBytes);
        SelectAudio(mpv, request, source, videoFilter: "null");
        mpv.Initialize();

        mpv.Command("loadfile", request.SourcePath);
        mpv.WaitForPlaybackRestart(s_openTimeout, cancellationToken);
        double keyframe = ParseDouble(mpv.GetString("time-pos"));

        // dump-cache can only write what the demuxer has already read, so wait for the clip's end.
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double cachedUntil = ParseDouble(mpv.GetString("demuxer-cache-time"));
            bool cacheIdle = mpv.GetString("demuxer-cache-idle") == "yes";
            if (cachedUntil >= range.EndSeconds || cacheIdle)
            {
                break;
            }

            // Reading is nearly all of the work; writing the cached packets takes a fraction of it.
            reporter.Report((cachedUntil - range.StartSeconds) / range.DurationSeconds * 0.9, stopwatch.Elapsed);
            Thread.Sleep(s_progressInterval);
        }

        mpv.Command("dump-cache", Format(range.StartSeconds), Format(range.EndSeconds), partialPath);

        // dump-cache keeps video up to the next keyframe after the out-mark; the edit list makes
        // players stop at the out-mark. If the file has an unexpected layout it simply stays longer.
        Mp4EditList.TrimVideo(partialPath, range.EndSeconds - keyframe);
    }

    private static void EncodeClip(
        ExportRequest request,
        MediaInfo source,
        string encoder,
        string partialPath,
        ProgressReporter reporter,
        CancellationToken cancellationToken)
    {
        ClipRange range = request.Range;
        ExportPreset preset = request.Preset;

        using var mpv = new HeadlessMpv();
        mpv.SetOption("o", partialPath);
        mpv.SetOption("of", "mp4");
        mpv.SetOption("ovc", encoder);
        mpv.SetOption("ovcopts", BuildVideoEncoderOptions(encoder, preset, range));
        mpv.SetOption("oac", "aac");
        mpv.SetOption("oacopts", $"b={preset.AudioBitrateKbps}k");
        mpv.SetOption("start", Format(range.StartSeconds));
        mpv.SetOption("end", Format(range.EndSeconds));
        SelectAudio(mpv, request, source, BuildVideoFilter(preset, source));
        mpv.Initialize();

        mpv.Command("loadfile", request.SourcePath);
        var stopwatch = Stopwatch.StartNew();
        TimeSpan lastReport = TimeSpan.Zero;
        mpv.WaitForEndFile(TimeSpan.FromHours(2), cancellationToken, () =>
        {
            if (stopwatch.Elapsed - lastReport < s_progressInterval)
            {
                return;
            }

            lastReport = stopwatch.Elapsed;
            double position = ParseDouble(mpv.GetString("time-pos"));
            reporter.Report((position - range.StartSeconds) / range.DurationSeconds, stopwatch.Elapsed);
        });
    }

    /// <summary>
    /// Builds the filter graph that decides which tracks mpv reads. mpv only demuxes selected tracks,
    /// and more than one audio track can only be selected by feeding all of them into a graph.
    /// </summary>
    private static void SelectAudio(HeadlessMpv mpv, ExportRequest request, MediaInfo source, string videoFilter)
    {
        string videoPart = $"[vid1]{videoFilter}[vo]";
        if (source.AudioTracks == 0)
        {
            mpv.SetOption("lavfi-complex", videoPart);
            return;
        }

        if (request.Audio == ClipAudio.SingleTrack)
        {
            mpv.SetOption("lavfi-complex", $"{videoPart};[aid{request.AudioTrackId}]anull[ao]");
            return;
        }

        if (source.AudioTracks == 1)
        {
            mpv.SetOption("lavfi-complex", $"{videoPart};[aid1]anull[ao]");
            return;
        }

        // AllTracks (copy) and Mixed (encode) both select every track; copying keeps them apart,
        // encoding writes the mix.
        string inputs = string.Concat(Enumerable.Range(1, source.AudioTracks).Select(id => $"[aid{id}]"));
        mpv.SetOption("lavfi-complex", $"{videoPart};{inputs}amix=inputs={source.AudioTracks}:normalize=0[ao]");
    }

    private static string BuildVideoFilter(ExportPreset preset, MediaInfo source)
    {
        var filters = new List<string>();
        if (preset.MaxHeight is int maxHeight && source.Height > maxHeight)
        {
            filters.Add($"scale=-2:{maxHeight}");
        }

        if (preset.MaxFramesPerSecond is int maxFps && source.FramesPerSecond > maxFps + 0.5)
        {
            filters.Add($"fps={maxFps}");
        }

        return filters.Count == 0 ? "null" : string.Join(",", filters);
    }

    private static string BuildVideoEncoderOptions(string encoder, ExportPreset preset, ClipRange range)
    {
        int videoKbps = ClipBitrate.EffectiveVideoKbps(preset, range.DurationSeconds)
            ?? throw new ArgumentException($"The clip is too long for \"{preset.Name}\".");

        // A size limit needs a constant bitrate: in VBR mode NVENC overshoots by a quarter or more.
        bool sizeLimited = preset.TargetSizeBytes is not null;
        int maxKbps = sizeLimited ? videoKbps : videoKbps * 3 / 2;
        int bufferKbits = sizeLimited ? videoKbps : videoKbps * 2;
        string bitrate = $"b={videoKbps}k,maxrate={maxKbps}k,bufsize={bufferKbits}k";

        return encoder switch
        {
            NvidiaEncoder => $"{bitrate},preset=p5,rc={(sizeLimited ? "cbr" : "vbr")}",
            // Media Foundation overshoots with maxrate/bufsize set; its peak-constrained VBR mode
            // alone hits the requested bitrate within about 1 %.
            MediaFoundationEncoder => sizeLimited ? $"b={videoKbps}k,rate_control=pc_vbr" : $"b={videoKbps}k",
            _ => bitrate,
        };
    }

    /// <summary>The demuxer cache must hold the whole clip, but no more than that: replays can be gigabytes.</summary>
    private static long EstimateCacheBytes(ExportRequest request, MediaInfo source)
    {
        long fileBytes = new FileInfo(request.SourcePath).Length;
        double bytesPerSecond = source.DurationSeconds > 0 ? fileBytes / source.DurationSeconds : fileBytes;
        return (long)(bytesPerSecond * (request.Range.DurationSeconds + 5)) + CacheHeadroomBytes;
    }

    private static double FindKeyframeAtOrBefore(string sourcePath, double startSeconds, CancellationToken cancellationToken)
    {
        using var mpv = new HeadlessMpv();
        mpv.SetOption("vo", "null");
        mpv.SetOption("ao", "null");
        mpv.SetOption("aid", "no");
        mpv.SetOption("pause", "yes");
        mpv.SetOption("hr-seek", "no");
        mpv.SetOption("start", Format(startSeconds));
        mpv.Initialize();

        mpv.Command("loadfile", sourcePath);
        mpv.WaitForPlaybackRestart(s_openTimeout, cancellationToken);
        return ParseDouble(mpv.GetString("time-pos"));
    }

    private static Encoders DetectEncoders()
    {
        string? hardware = s_hardwareEncoders.FirstOrDefault(CanEncode);
        string? software = CanEncode(MediaFoundationEncoder) ? MediaFoundationEncoder : null;
        return new Encoders(hardware, software);
    }

    /// <summary>Encodes a few generated frames; the encoder exists if that works.</summary>
    private static bool CanEncode(string encoder)
    {
        string testPath = Path.Combine(Path.GetTempPath(), $"clipgoblin-{encoder}-{Guid.NewGuid():N}.mp4");
        try
        {
            using var mpv = new HeadlessMpv();
            mpv.SetOption("o", testPath);
            mpv.SetOption("of", "mp4");
            mpv.SetOption("ovc", encoder);
            mpv.SetOption("frames", "3");
            mpv.SetOption("aid", "no");
            mpv.Initialize();
            mpv.Command("loadfile", "av://lavfi:color=c=black:s=256x144:r=30:d=1");
            mpv.WaitForEndFile(s_openTimeout, CancellationToken.None);
            return File.Exists(testPath) && new FileInfo(testPath).Length > 0;
        }
        catch (Exception exception) when (exception is MpvException or TimeoutException or IOException)
        {
            return false;
        }
        finally
        {
            File.Delete(testPath);
        }
    }

    private static MediaInfo ProbeSource(string sourcePath, CancellationToken cancellationToken)
    {
        try
        {
            return MpvMediaTools.Probe(sourcePath, cancellationToken);
        }
        catch (MpvException exception)
        {
            throw new ClipExportException($"The recording cannot be read: {exception.Message}", exception);
        }
    }

    private static string Format(double seconds)
    {
        return seconds.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static double ParseDouble(string? text)
    {
        bool parsed = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value);
        return parsed ? value : 0;
    }

    /// <summary>The mpv encoder names found on this machine; null where none works.</summary>
    private sealed record Encoders(string? Hardware, string? Software)
    {
        public ExportCapabilities Capabilities => new(HardwareH264: Hardware is not null, SoftwareH264: Software is not null);
    }

    /// <summary>Clamps, estimates the remaining time and reports the finished state exactly once.</summary>
    private sealed class ProgressReporter(IProgress<ExportProgress>? progress)
    {
        /// <summary>Below this the time estimate jumps around too much to show.</summary>
        private const double MinimumFractionForEstimate = 0.05;

        public void Report(double fraction, TimeSpan elapsed)
        {
            double clamped = Math.Clamp(fraction, 0, 0.99);
            TimeSpan? remaining = null;
            if (clamped >= MinimumFractionForEstimate)
            {
                remaining = elapsed * ((1 - clamped) / clamped);
            }

            progress?.Report(new ExportProgress(clamped, remaining));
        }

        public void ReportFinished()
        {
            progress?.Report(new ExportProgress(1, TimeSpan.Zero));
        }
    }
}
