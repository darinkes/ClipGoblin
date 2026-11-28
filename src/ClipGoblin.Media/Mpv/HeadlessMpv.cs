using System.Diagnostics;

namespace ClipGoblin.Media.Mpv;

/// <summary>
/// A short-lived mpv instance without a window or render context, used for one probe or one thumbnail.
/// All calls must come from the same thread.
/// </summary>
internal sealed unsafe class HeadlessMpv : IDisposable
{
    private nint _handle;

    public HeadlessMpv()
    {
        _handle = LibMpv.Create();
        if (_handle == 0)
        {
            throw new MpvException("mpv_create failed", 0);
        }

        // Keep the instance independent of the user's mpv setup and quiet on the console.
        SetOption("config", "no");
        SetOption("load-scripts", "no");
        SetOption("ytdl", "no");
        SetOption("terminal", "no");
        SetOption("input-default-bindings", "no");
        SetOption("idle", "yes");
    }

    public void SetOption(string name, string value)
    {
        LibMpv.ThrowOnError(LibMpv.SetOptionString(_handle, name, value), $"Setting mpv option '{name}'");
    }

    public void Initialize()
    {
        LibMpv.ThrowOnError(LibMpv.Initialize(_handle), "Initializing mpv");
    }

    public void Command(params ReadOnlySpan<string> arguments)
    {
        LibMpv.ThrowOnError(LibMpv.Command(_handle, arguments), $"mpv command '{arguments[0]}'");
    }

    public string? GetString(string property)
    {
        return LibMpv.GetPropertyString(_handle, property);
    }

    public void SetProperty(string name, string value)
    {
        LibMpv.ThrowOnError(LibMpv.SetPropertyString(_handle, name, value), $"Setting mpv property '{name}'");
    }

    /// <summary>Waits until the loaded file is open and its properties can be read.</summary>
    public void WaitForFileLoaded(TimeSpan timeout, CancellationToken cancellationToken)
    {
        WaitFor(MpvEventId.FileLoaded, timeout, cancellationToken);
    }

    /// <summary>Waits until playback has resumed after loading or seeking, so the position is settled.</summary>
    public void WaitForPlaybackRestart(TimeSpan timeout, CancellationToken cancellationToken)
    {
        WaitFor(MpvEventId.PlaybackRestart, timeout, cancellationToken);
    }

    /// <summary>
    /// Waits until mpv has finished playing the loaded file. <paramref name="onTick"/> runs about ten
    /// times a second, e.g. to report progress. A playback error throws <see cref="MpvException"/>.
    /// </summary>
    public void WaitForEndFile(TimeSpan timeout, CancellationToken cancellationToken, Action? onTick = null)
    {
        WaitFor(MpvEventId.EndFile, timeout, cancellationToken, onTick);
    }

    public void Dispose()
    {
        if (_handle != 0)
        {
            LibMpv.TerminateDestroy(_handle);
            _handle = 0;
        }
    }

    private void WaitFor(MpvEventId expected, TimeSpan timeout, CancellationToken cancellationToken, Action? onTick = null)
    {
        // A stopwatch, unlike the wall clock, is not affected by system time changes.
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A short wait keeps cancellation responsive without busy-looping.
            MpvEvent* mpvEvent = LibMpv.WaitEvent(_handle, 0.1);
            onTick?.Invoke();

            if (mpvEvent->EventId == MpvEventId.EndFile)
            {
                MpvEventEndFile endFile = *(MpvEventEndFile*)mpvEvent->Data;
                if (endFile.Reason == MpvEndFileReason.Error)
                {
                    throw new MpvException($"mpv could not play the file: {LibMpv.ErrorString(endFile.Error)}", endFile.Error);
                }

                if (expected != MpvEventId.EndFile)
                {
                    // The file ended before the expected event, so waiting longer cannot help.
                    throw new MpvException($"mpv ended the file ({endFile.Reason}) before {expected}", 0);
                }
            }

            if (mpvEvent->EventId == expected)
            {
                return;
            }

            if (mpvEvent->EventId == MpvEventId.Shutdown)
            {
                throw new MpvException("mpv shut down unexpectedly", 0);
            }
        }

        throw new TimeoutException($"mpv did not report {expected} within {timeout.TotalSeconds} seconds.");
    }
}
