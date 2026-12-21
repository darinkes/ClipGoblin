using ClipGoblin.Core.Library;

namespace ClipGoblin.Tests;

/// <summary>Uses a real folder and FileSystemWatcher with a short quiet period.</summary>
public sealed class ReplayFolderWatcherTests : IDisposable
{
    private static readonly TimeSpan s_quietPeriod = TimeSpan.FromMilliseconds(300);

    /// <summary>Long enough for the quiet period to pass and the event to arrive.</summary>
    private static readonly TimeSpan s_settleTime = TimeSpan.FromMilliseconds(1200);

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"clipgoblin-watch-{Guid.NewGuid():N}");
    private readonly ReplayFolderWatcher _watcher;
    private int _events;

    public ReplayFolderWatcherTests()
    {
        Directory.CreateDirectory(_root);
        _watcher = new ReplayFolderWatcher(_root, TimeProvider.System, s_quietPeriod);
        _watcher.RecordingsChanged += (_, _) => Interlocked.Increment(ref _events);
    }

    public void Dispose()
    {
        _watcher.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private int Events => Volatile.Read(ref _events);

    [Fact]
    public async Task A_burst_of_new_recordings_is_one_event()
    {
        string game = Directory.CreateDirectory(Path.Combine(_root, "Fortnite")).FullName;
        for (int index = 0; index < 5; index++)
        {
            await File.WriteAllBytesAsync(Path.Combine(game, $"replay {index}.mp4"), new byte[1000]);
        }

        await Task.Delay(s_settleTime);

        Assert.Equal(1, Events);
    }

    [Fact]
    public async Task Recording_still_being_written_is_reported_once_closed()
    {
        string path = Path.Combine(_root, "Battlefield V 2026.11.28 - 20.00.00.01.DVR.mp4");
        await using (var recording = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        {
            // NVIDIA keeps writing for a while; the file stays open the whole time.
            for (int second = 0; second < 3; second++)
            {
                await recording.WriteAsync(new byte[4096]);
                await recording.FlushAsync();
                await Task.Delay(s_quietPeriod);
            }

            await Task.Delay(s_settleTime);
            Assert.Equal(0, Events);
        }

        await Task.Delay(s_settleTime);

        Assert.Equal(1, Events);
    }

    [Fact]
    public async Task Open_recording_does_not_hold_back_other_changes()
    {
        string finished = Path.Combine(_root, "finished.mp4");
        await File.WriteAllBytesAsync(finished, new byte[1000]);
        await Task.Delay(s_settleTime);
        Assert.Equal(1, Events);

        await using var running = new FileStream(Path.Combine(_root, "running.mp4"), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        await running.WriteAsync(new byte[4096]);
        File.Delete(finished);
        await Task.Delay(s_settleTime);

        Assert.Equal(2, Events);
    }

    [Fact]
    public async Task Deleted_recording_is_reported()
    {
        string path = Path.Combine(_root, "old.mp4");
        await File.WriteAllBytesAsync(path, new byte[1000]);
        await Task.Delay(s_settleTime);

        File.Delete(path);
        await Task.Delay(s_settleTime);

        Assert.Equal(2, Events);
    }

    [Fact]
    public async Task Renamed_recording_is_reported()
    {
        string path = Path.Combine(_root, "old.mp4");
        await File.WriteAllBytesAsync(path, new byte[1000]);
        await Task.Delay(s_settleTime);

        File.Move(path, Path.Combine(_root, "new name.mp4"));
        await Task.Delay(s_settleTime);

        Assert.Equal(2, Events);
    }

    [Fact]
    public async Task Other_files_are_ignored()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "notes.txt"), "not a video");
        await File.WriteAllBytesAsync(Path.Combine(_root, "thumb.jpg"), new byte[100]);
        await Task.Delay(s_settleTime);

        Assert.Equal(0, Events);
    }

    /// <summary>
    /// Adding files changes the folder's write time, and Windows may report that after the quiet period
    /// (seen on CI runners). The files report themselves, so the folder change must not count again.
    /// </summary>
    [Fact]
    public async Task Late_change_of_a_folder_is_not_a_new_event()
    {
        string game = Directory.CreateDirectory(Path.Combine(_root, "Fortnite")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(game, "replay.mp4"), new byte[1000]);
        await Task.Delay(s_settleTime);
        Assert.Equal(1, Events);

        Directory.SetLastWriteTimeUtc(game, DateTime.UtcNow.AddMinutes(1));
        await Task.Delay(s_settleTime);

        Assert.Equal(1, Events);
    }

    /// <summary>
    /// The quiet period can find a recording closed before Windows reports the close (seen on CI runners).
    /// The late report then finds nothing new about the file and must not count again.
    /// </summary>
    [Fact]
    public async Task Late_report_of_an_unchanged_recording_is_not_a_new_event()
    {
        string path = Path.Combine(_root, "replay.mp4");
        await File.WriteAllBytesAsync(path, new byte[1000]);
        await Task.Delay(s_settleTime);
        Assert.Equal(1, Events);

        // Rewriting the same write time makes Windows report a change that changed nothing.
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path));
        await Task.Delay(s_settleTime);

        Assert.Equal(1, Events);
    }

    [Fact]
    public async Task Rewritten_recording_is_reported_again()
    {
        string path = Path.Combine(_root, "replay.mp4");
        await File.WriteAllBytesAsync(path, new byte[1000]);
        await Task.Delay(s_settleTime);

        await File.WriteAllBytesAsync(path, new byte[2000]);
        await Task.Delay(s_settleTime);

        Assert.Equal(2, Events);
    }

    [Fact]
    public async Task Amd_working_folder_is_ignored()
    {
        string cache = Directory.CreateDirectory(Path.Combine(_root, "replay_cache")).FullName;
        string segment = Path.Combine(cache, "segment.mp4");
        await File.WriteAllBytesAsync(segment, new byte[1000]);
        File.Move(segment, Path.Combine(cache, "segment 2.mp4"));
        File.Delete(Path.Combine(cache, "segment 2.mp4"));
        await Task.Delay(s_settleTime);

        Assert.Equal(0, Events);
    }

    [Fact]
    public async Task Recording_moved_out_of_the_working_folder_is_reported()
    {
        string cache = Directory.CreateDirectory(Path.Combine(_root, "replay_cache")).FullName;
        string game = Directory.CreateDirectory(Path.Combine(_root, "Some Game")).FullName;
        await Task.Delay(s_settleTime);
        int before = Events;

        string segment = Path.Combine(cache, "replay.mp4");
        await File.WriteAllBytesAsync(segment, new byte[1000]);
        File.Move(segment, Path.Combine(game, "replay.mp4"));
        await Task.Delay(s_settleTime);

        Assert.Equal(before + 1, Events);
    }

    [Fact]
    public async Task No_events_after_dispose()
    {
        _watcher.Dispose();

        await File.WriteAllBytesAsync(Path.Combine(_root, "late.mp4"), new byte[1000]);
        await Task.Delay(s_settleTime);

        Assert.Equal(0, Events);
    }

    [Fact]
    public void Missing_folder_is_not_an_error()
    {
        using var watcher = new ReplayFolderWatcher(Path.Combine(_root, "does-not-exist"), TimeProvider.System, s_quietPeriod);
    }
}
