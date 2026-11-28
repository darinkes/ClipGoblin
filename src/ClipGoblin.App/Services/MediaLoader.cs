using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using ClipGoblin.App.ViewModels;
using ClipGoblin.Core.Library;
using ClipGoblin.Media.Mpv;

namespace ClipGoblin.App.Services;

/// <summary>
/// Fills in <see cref="RecordingViewModel.Info"/> and <see cref="RecordingViewModel.Thumbnail"/> in the background.
/// Probe results come from the database while the file is unchanged; thumbnails are cached as JPEG files.
/// </summary>
public sealed class MediaLoader(AppServices services, IUiDispatcher uiDispatcher)
{
    /// <summary>Generated thumbnail width; sharp on 256 px cards up to 150 % display scaling.</summary>
    private const int ThumbnailWidth = 480;

    /// <summary>Width the thumbnail is decoded to in memory.</summary>
    private const int DecodeWidth = 384;

    private const int MaxParallelJobs = 3;

    private CancellationTokenSource? _cancellation;

    /// <summary>
    /// Raised on the UI thread with (loaded, total) when a run starts and after each recording,
    /// including ones that failed to load, so a run always ends with loaded == total.
    /// </summary>
    public event Action<int, int>? ProgressChanged;

    /// <summary>Loads everything for <paramref name="items"/> in order, cancelling the previous run.</summary>
    public void Start(IReadOnlyList<RecordingViewModel> items)
    {
        Stop();
        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;

        RecordingViewModel[] snapshot = [.. items];
        var loaded = new StrongBox<int>(0);
        ReportProgress(loaded, snapshot.Length, cancellation.Token);
        _ = Task.Run(() => LoadAllAsync(snapshot, loaded, cancellation.Token));
    }

    public void Stop()
    {
        _cancellation?.Cancel();
        _cancellation = null;
    }

    /// <summary>Reloads a single item, e.g. after a rename.</summary>
    public Task ReloadAsync(RecordingViewModel item)
    {
        return Task.Run(() => LoadAsync(item, CancellationToken.None));
    }

    private async Task LoadAllAsync(RecordingViewModel[] items, StrongBox<int> loaded, CancellationToken cancellationToken)
    {
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = MaxParallelJobs,
            CancellationToken = cancellationToken,
        };

        try
        {
            await Parallel.ForEachAsync(items, options, async (item, token) =>
            {
                try
                {
                    await LoadAsync(item, token);
                }
                finally
                {
                    // Counted even if loading threw something unexpected, so the bar can't hang below the total.
                    Interlocked.Increment(ref loaded.Value);
                    ReportProgress(loaded, items.Length, token);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // A newer scan replaced this run.
        }
    }

    /// <summary>
    /// Posts a progress report that reads the counter when it runs, not when it was posted:
    /// parallel loads post out of order, and a stale count arriving last would undo "finished".
    /// </summary>
    private void ReportProgress(StrongBox<int> loaded, int total, CancellationToken cancellationToken)
    {
        uiDispatcher.Post(() =>
        {
            // Progress from a replaced run would make the bar jump back and forth.
            if (!cancellationToken.IsCancellationRequested)
            {
                ProgressChanged?.Invoke(Volatile.Read(ref loaded.Value), total);
            }
        });
    }

    private async Task LoadAsync(RecordingViewModel item, CancellationToken cancellationToken)
    {
        Recording recording = item.Model;
        try
        {
            MediaInfo info = await GetMediaInfoAsync(recording, cancellationToken);
            uiDispatcher.Post(() => item.Info = info);

            string thumbnailPath = GetThumbnailPath(recording);
            if (!File.Exists(thumbnailPath))
            {
                // Replays tend to end on the action, so take a frame from the middle rather than the start.
                double position = info.DurationSeconds * 0.5;
                await services.MediaTools.CreateThumbnailAsync(recording.Path, thumbnailPath, position, ThumbnailWidth, cancellationToken);
            }

            Bitmap thumbnail = DecodeThumbnail(thumbnailPath);
            uiDispatcher.Post(() => ApplyThumbnail(item, recording, thumbnail));
        }
        catch (Exception e) when (e is MpvException or TimeoutException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // A broken or locked file must not stop the rest of the library from loading.
            Trace.WriteLine($"ClipGoblin: loading {recording.Path} failed: {e.Message}");
        }
    }

    private async Task<MediaInfo> GetMediaInfoAsync(Recording recording, CancellationToken cancellationToken)
    {
        MediaInfo? cached = services.Database.TryGetMediaInfo(recording);
        if (cached is not null)
        {
            return cached;
        }

        MediaInfo info = await services.MediaTools.ProbeAsync(recording.Path, cancellationToken);
        services.Database.SaveMediaInfo(recording, info);
        return info;
    }

    private static Bitmap DecodeThumbnail(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Bitmap.DecodeToWidth(stream, DecodeWidth);
    }

    private static void ApplyThumbnail(RecordingViewModel item, Recording loadedRecording, Bitmap thumbnail)
    {
        // The item may have been renamed meanwhile; only apply the thumbnail if it's still the same file.
        if (ReferenceEquals(item.Model, loadedRecording))
        {
            item.Thumbnail = thumbnail;
        }
        else
        {
            thumbnail.Dispose();
        }
    }

    /// <summary>The cache file name is a hash of path, size and modification time, so changed files get new thumbnails.</summary>
    private string GetThumbnailPath(Recording recording)
    {
        string key = $"{recording.Path.ToUpperInvariant()}|{recording.SizeBytes}|{recording.ModifiedUtc.Ticks}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        string fileName = Convert.ToHexStringLower(hash.AsSpan(0, 16)) + ".jpg";
        return Path.Combine(services.Paths.ThumbnailDirectory, fileName);
    }
}
