using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ClipGoblin.Media.Mpv;

/// <summary>
/// Thin, UI-independent wrapper around one libmpv instance.
/// Events are raised on the <see cref="SynchronizationContext"/> that created the player (the UI thread in the app).
/// Video is drawn through <see cref="CreateGlRenderer"/> (mpv render API with vo=libmpv).
/// </summary>
public sealed unsafe class MpvPlayer : IMediaPlayer
{
    private const ulong TimePositionObserverId = 1;
    private const ulong DurationObserverId = 2;
    private const ulong PauseObserverId = 3;

    private readonly SynchronizationContext? _synchronizationContext;
    private GCHandle _selfHandle;
    private nint _handle;
    private int _isDrainQueued;

    // With vo=libmpv, loading a file before a render context exists makes mpv drop the video track
    // ("No render context set"). Loads therefore wait until a renderer is attached.
    private string? _pendingLoad;
    private bool _hasRenderer;

    public MpvPlayer()
    {
        _synchronizationContext = SynchronizationContext.Current;
        _handle = LibMpv.Create();
        if (_handle == 0)
        {
            throw new MpvException("mpv_create failed", -1);
        }

        SetInitialOptions();
        LibMpv.ThrowOnError(LibMpv.Initialize(_handle), "mpv_initialize");

        LibMpv.ObserveProperty(_handle, TimePositionObserverId, "time-pos", MpvFormat.Double);
        LibMpv.ObserveProperty(_handle, DurationObserverId, "duration", MpvFormat.Double);
        LibMpv.ObserveProperty(_handle, PauseObserverId, "pause", MpvFormat.Flag);

        _selfHandle = GCHandle.Alloc(this);
        LibMpv.SetWakeupCallback(_handle, &OnWakeup, GCHandle.ToIntPtr(_selfHandle));
    }

    public event Action<double>? PositionChanged;

    public event Action<double>? DurationChanged;

    public event Action<bool>? PausedChanged;

    public event Action? FileLoaded;

    public event Action<IReadOnlyList<AudioTrack>>? AudioTracksChanged;

    /// <summary>Playback reached the end (argument null) or failed (argument is the error text).</summary>
    public event Action<string?>? PlaybackEnded;

    public bool Paused
    {
        get => GetFlag("pause");
        set => SetFlag("pause", value);
    }

    public double Volume
    {
        get => GetDouble("volume");
        set => SetDouble("volume", value);
    }

    public bool Muted
    {
        get => GetFlag("mute");
        set => SetFlag("mute", value);
    }

    public double Speed
    {
        get => GetDouble("speed");
        set => SetDouble("speed", value);
    }

    /// <summary>
    /// With keep-open, mpv pauses on the last frame at the end instead of closing the file.
    /// The property is unavailable while no file is loaded, which counts as not at the end.
    /// </summary>
    public bool IsAtEnd
    {
        get
        {
            ThrowIfDisposed();
            int value = 0;
            int error = LibMpv.GetProperty(_handle, "eof-reached", MpvFormat.Flag, &value);
            return error >= 0 && value != 0;
        }
    }

    internal nint Handle => _handle;

    public void Load(string path)
    {
        // An audio mix from the previous file would reference tracks the new file may not have.
        ClearAudioMix();

        if (Volatile.Read(ref _hasRenderer))
        {
            Command("loadfile", path, "replace");
        }
        else
        {
            Interlocked.Exchange(ref _pendingLoad, path);
        }
    }

    public void SelectAudioTrack(int trackId)
    {
        ClearAudioMix();
        SetString("aid", trackId.ToString(CultureInfo.InvariantCulture));
    }

    public void MixAudioTracks(IReadOnlyList<int> trackIds)
    {
        if (trackIds.Count < 2)
        {
            SelectAudioTrack(trackIds[0]);
            return;
        }

        // For example "[aid1] [aid2] amix=inputs=2:normalize=0 [ao]". Without normalize=0,
        // amix lowers every input's volume so the mix would be quieter than a single track.
        string inputs = string.Join(" ", trackIds.Select(id => $"[aid{id}]"));
        SetString("lavfi-complex", $"{inputs} amix=inputs={trackIds.Count}:normalize=0 [ao]");
    }

    public void Stop()
    {
        Interlocked.Exchange(ref _pendingLoad, null);
        Command("stop");
    }

    public void TogglePause()
    {
        Command("cycle", "pause");
    }

    /// <param name="seconds">Target position from the start of the file.</param>
    /// <param name="exact">True for a frame-exact seek (slower), false to jump to the nearest keyframe.</param>
    public void SeekAbsolute(double seconds, bool exact = true)
    {
        string position = seconds.ToString("0.###", CultureInfo.InvariantCulture);
        CommandIgnoringErrors("seek", position, exact ? "absolute+exact" : "absolute+keyframes");
    }

    public void SeekRelative(double seconds)
    {
        string offset = seconds.ToString("0.###", CultureInfo.InvariantCulture);
        CommandIgnoringErrors("seek", offset, "relative+exact");
    }

    public void FrameStep()
    {
        CommandIgnoringErrors("frame-step");
    }

    public void FrameBackStep()
    {
        CommandIgnoringErrors("frame-back-step");
    }

    /// <summary>Creates the OpenGL renderer. Call it with the GL context current, and dispose it before the player.</summary>
    public MpvGlRenderer CreateGlRenderer(Func<string, nint> getProcAddress)
    {
        return new MpvGlRenderer(this, getProcAddress);
    }

    public void Command(params ReadOnlySpan<string> arguments)
    {
        ThrowIfDisposed();
        LibMpv.ThrowOnError(LibMpv.Command(_handle, arguments), $"mpv command '{arguments[0]}'");
    }

    /// <summary>
    /// Runs a navigation command whose failure is harmless: mpv rejects seeks and frame steps while
    /// no file is loaded or a load is still in progress, and that must not crash the app.
    /// </summary>
    private void CommandIgnoringErrors(params ReadOnlySpan<string> arguments)
    {
        ThrowIfDisposed();
        LibMpv.Command(_handle, arguments);
    }

    public void Dispose()
    {
        if (_handle == 0)
        {
            return;
        }

        nint handle = _handle;
        _handle = 0;
        LibMpv.TerminateDestroy(handle);
        if (_selfHandle.IsAllocated)
        {
            _selfHandle.Free();
        }
    }

    internal void OnRendererAttached()
    {
        Volatile.Write(ref _hasRenderer, true);
        string? pending = Interlocked.Exchange(ref _pendingLoad, null);
        if (pending is not null)
        {
            Command("loadfile", pending, "replace");
        }
    }

    internal void OnRendererDetached()
    {
        Volatile.Write(ref _hasRenderer, false);
    }

    private void SetInitialOptions()
    {
        // Render through our own GL surface instead of an mpv window.
        SetOption("vo", "libmpv");

        // Use GPU decoding where it is known to work.
        SetOption("hwdec", "auto-safe");

        // Stay on the last frame at the end instead of unloading the file.
        SetOption("keep-open", "yes");
        SetOption("idle", "yes");

        // No mpv on-screen controls or key bindings; the app provides its own.
        SetOption("osc", "no");
        SetOption("input-default-bindings", "no");
        SetOption("input-vo-keyboard", "no");
        SetOption("terminal", "no");

        // Precise seeking, needed for the clip editor.
        SetOption("hr-seek", "yes");

        // Debugging aid: CLIPGOBLIN_MPV_LOG=<file> writes mpv's verbose log there.
        string? logFile = Environment.GetEnvironmentVariable("CLIPGOBLIN_MPV_LOG");
        if (!string.IsNullOrEmpty(logFile))
        {
            SetOption("log-file", logFile);
            SetOption("msg-level", "all=v");
        }
    }

    private void ClearAudioMix()
    {
        SetString("lavfi-complex", "");
    }

    /// <summary>Reads the loaded file's audio tracks from mpv's "track-list" property.</summary>
    private List<AudioTrack> ReadAudioTracks()
    {
        var tracks = new List<AudioTrack>();
        int count = int.Parse(LibMpv.GetPropertyString(_handle, "track-list/count") ?? "0", CultureInfo.InvariantCulture);
        for (int i = 0; i < count; i++)
        {
            string prefix = $"track-list/{i}/";
            if (LibMpv.GetPropertyString(_handle, prefix + "type") != "audio")
            {
                continue;
            }

            int id = int.Parse(LibMpv.GetPropertyString(_handle, prefix + "id") ?? "0", CultureInfo.InvariantCulture);
            tracks.Add(new AudioTrack(
                id,
                Title: LibMpv.GetPropertyString(_handle, prefix + "title"),
                Language: LibMpv.GetPropertyString(_handle, prefix + "lang"),
                Codec: LibMpv.GetPropertyString(_handle, prefix + "codec")));
        }

        return tracks;
    }

    private void SetString(string name, string value)
    {
        ThrowIfDisposed();
        LibMpv.ThrowOnError(LibMpv.SetPropertyString(_handle, name, value), name);
    }

    private void SetOption(string name, string value)
    {
        LibMpv.ThrowOnError(LibMpv.SetOptionString(_handle, name, value), $"option {name}");
    }

    private bool GetFlag(string name)
    {
        ThrowIfDisposed();
        int value = 0;
        LibMpv.ThrowOnError(LibMpv.GetProperty(_handle, name, MpvFormat.Flag, &value), name);
        return value != 0;
    }

    private void SetFlag(string name, bool value)
    {
        ThrowIfDisposed();
        int flag = value ? 1 : 0;
        LibMpv.ThrowOnError(LibMpv.SetProperty(_handle, name, MpvFormat.Flag, &flag), name);
    }

    private double GetDouble(string name)
    {
        ThrowIfDisposed();
        double value = 0;
        LibMpv.ThrowOnError(LibMpv.GetProperty(_handle, name, MpvFormat.Double, &value), name);
        return value;
    }

    private void SetDouble(string name, double value)
    {
        ThrowIfDisposed();
        LibMpv.ThrowOnError(LibMpv.SetProperty(_handle, name, MpvFormat.Double, &value), name);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_handle == 0, this);
    }

    /// <summary>
    /// Called by mpv on one of its own threads when events are waiting.
    /// It must not call back into mpv, so it only schedules <see cref="DrainEvents"/>.
    /// </summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnWakeup(nint data)
    {
        if (GCHandle.FromIntPtr(data).Target is not MpvPlayer player)
        {
            return;
        }

        // One pending drain is enough; it reads all queued events.
        if (Interlocked.Exchange(ref player._isDrainQueued, 1) == 1)
        {
            return;
        }

        if (player._synchronizationContext is not null)
        {
            player._synchronizationContext.Post(static state => ((MpvPlayer)state!).DrainEvents(), player);
        }
        else
        {
            ThreadPool.UnsafeQueueUserWorkItem(static state => state.DrainEvents(), player, preferLocal: false);
        }
    }

    private void DrainEvents()
    {
        Volatile.Write(ref _isDrainQueued, 0);
        while (_handle != 0)
        {
            MpvEvent* mpvEvent = LibMpv.WaitEvent(_handle, 0);
            if (mpvEvent == null || mpvEvent->EventId == MpvEventId.None)
            {
                break;
            }

            HandleEvent(mpvEvent);
        }
    }

    private void HandleEvent(MpvEvent* mpvEvent)
    {
        switch (mpvEvent->EventId)
        {
            case MpvEventId.PropertyChange:
                HandlePropertyChange(mpvEvent->ReplyUserdata, (MpvEventProperty*)mpvEvent->Data);
                break;

            case MpvEventId.FileLoaded:
                FileLoaded?.Invoke();
                AudioTracksChanged?.Invoke(ReadAudioTracks());
                break;

            case MpvEventId.EndFile:
                HandleEndFile((MpvEventEndFile*)mpvEvent->Data);
                break;
        }
    }

    private void HandlePropertyChange(ulong observerId, MpvEventProperty* property)
    {
        // Data is zero when the property is unavailable, e.g. while no file is loaded.
        if (property->Data == 0)
        {
            return;
        }

        switch (observerId)
        {
            case TimePositionObserverId:
                PositionChanged?.Invoke(*(double*)property->Data);
                break;

            case DurationObserverId:
                DurationChanged?.Invoke(*(double*)property->Data);
                break;

            case PauseObserverId:
                PausedChanged?.Invoke(*(int*)property->Data != 0);
                break;
        }
    }

    private void HandleEndFile(MpvEventEndFile* endFile)
    {
        if (endFile->Reason == MpvEndFileReason.Error)
        {
            PlaybackEnded?.Invoke(LibMpv.ErrorString(endFile->Error));
        }
        else if (endFile->Reason == MpvEndFileReason.Eof)
        {
            PlaybackEnded?.Invoke(null);
        }
    }
}
