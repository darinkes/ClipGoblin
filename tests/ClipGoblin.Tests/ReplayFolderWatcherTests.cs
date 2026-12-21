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
