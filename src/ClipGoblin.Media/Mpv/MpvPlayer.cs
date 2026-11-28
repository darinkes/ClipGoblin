using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ClipGoblin.Media.Mpv;

/// <summary>
/// Thin, UI-agnostic wrapper around one libmpv instance.
/// Events are raised on the SynchronizationContext that created the player (the UI thread in the app).
/// Video output goes through <see cref="CreateGlRenderer"/> (mpv render API, vo=libmpv).
/// </summary>
public sealed unsafe class MpvPlayer : IDisposable
{
    private const ulong ObsTimePos = 1, ObsDuration = 2, ObsPause = 3;

    private readonly SynchronizationContext? _sync;
    private GCHandle _self;
    private nint _handle;
    private int _drainQueued;

    public event Action<double>? PositionChanged;
    public event Action<double>? DurationChanged;
    public event Action<bool>? PausedChanged;
    public event Action? FileLoaded;
    public event Action<string?>? PlaybackEnded;   // null = normal end, otherwise error text

    public MpvPlayer()
    {
        _sync = SynchronizationContext.Current;
        _handle = LibMpv.Create();
        if (_handle == 0) throw new MpvException("mpv_create failed", -1);

        // Must be set before initialize.
        SetOption("vo", "libmpv");              // render through our own GL surface
        SetOption("hwdec", "auto-safe");        // GPU decoding where it is known to work
        SetOption("keep-open", "yes");          // stay on the last frame instead of unloading
        SetOption("idle", "yes");
        SetOption("osc", "no");
        SetOption("input-default-bindings", "no");
        SetOption("input-vo-keyboard", "no");
        SetOption("terminal", "no");
        SetOption("hr-seek", "yes");            // precise seeks (needed for the clip editor later)

        // Debugging aid: CLIPGOBLIN_MPV_LOG=<file> writes mpv's verbose log there.
        if (Environment.GetEnvironmentVariable("CLIPGOBLIN_MPV_LOG") is { Length: > 0 } logFile)
        {
            SetOption("log-file", logFile);
            SetOption("msg-level", "all=v");
        }

        LibMpv.Check(LibMpv.Initialize(_handle), "mpv_initialize");

        LibMpv.ObserveProperty(_handle, ObsTimePos, "time-pos", MpvFormat.Double);
        LibMpv.ObserveProperty(_handle, ObsDuration, "duration", MpvFormat.Double);
        LibMpv.ObserveProperty(_handle, ObsPause, "pause", MpvFormat.Flag);

        _self = GCHandle.Alloc(this);
        LibMpv.SetWakeupCallback(_handle, &OnWakeup, GCHandle.ToIntPtr(_self));
    }

    internal nint Handle => _handle;

    // With vo=libmpv, loading a file before a render context exists makes mpv drop the video track
    // ("No render context set"). So loads wait until a renderer is attached.
    private string? _pendingLoad;
    private bool _hasRenderer;

    public void Load(string path)
    {
        if (Volatile.Read(ref _hasRenderer)) Command("loadfile", path, "replace");
        else Interlocked.Exchange(ref _pendingLoad, path);
    }

    internal void OnRendererAttached()
    {
        Volatile.Write(ref _hasRenderer, true);
        if (Interlocked.Exchange(ref _pendingLoad, null) is { } path) Command("loadfile", path, "replace");
    }

    internal void OnRendererDetached() => Volatile.Write(ref _hasRenderer, false);
    public void Stop() => Command("stop");

    public bool Paused
    {
        get => GetFlag("pause");
        set => SetFlag("pause", value);
    }

    public void TogglePause() => Command("cycle", "pause");

    /// <param name="exact">true = frame-exact (slower), false = nearest keyframe.</param>
    public void SeekAbsolute(double seconds, bool exact = true) =>
        Command("seek", seconds.ToString("0.###", CultureInfo.InvariantCulture), exact ? "absolute+exact" : "absolute+keyframes");

    public void FrameStep() => Command("frame-step");
    public void FrameBackStep() => Command("frame-back-step");

    public double Volume
    {
        get => GetDouble("volume");
        set => SetDouble("volume", value);
    }

    /// <summary>Creates the OpenGL renderer. Call with the GL context current; dispose it before the player.</summary>
    public MpvGlRenderer CreateGlRenderer(Func<string, nint> getProcAddress) => new(this, getProcAddress);

    // ---- helpers ----

    public void Command(params ReadOnlySpan<string> args)
    {
        ThrowIfDisposed();
        LibMpv.Check(LibMpv.Command(_handle, args), $"mpv command '{args[0]}'");
    }

    private void SetOption(string name, string value) =>
        LibMpv.Check(LibMpv.SetOptionString(_handle, name, value), $"option {name}");

    private bool GetFlag(string name)
    {
        ThrowIfDisposed();
        int v = 0;
        LibMpv.Check(LibMpv.GetProperty(_handle, name, MpvFormat.Flag, &v), name);
        return v != 0;
    }

    private void SetFlag(string name, bool value)
    {
        ThrowIfDisposed();
        int v = value ? 1 : 0;
        LibMpv.Check(LibMpv.SetProperty(_handle, name, MpvFormat.Flag, &v), name);
    }

    private double GetDouble(string name)
    {
        ThrowIfDisposed();
        double v = 0;
        LibMpv.Check(LibMpv.GetProperty(_handle, name, MpvFormat.Double, &v), name);
        return v;
    }

    private void SetDouble(string name, double value)
    {
        ThrowIfDisposed();
        LibMpv.Check(LibMpv.SetProperty(_handle, name, MpvFormat.Double, &value), name);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_handle == 0, this);

    // ---- event pump ----

    // Called by mpv on one of its own threads: only schedule a drain, never call back into mpv here.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnWakeup(nint data)
    {
        if (GCHandle.FromIntPtr(data).Target is not MpvPlayer p) return;
        if (Interlocked.Exchange(ref p._drainQueued, 1) == 1) return;   // one pending drain is enough
        if (p._sync is { } sync) sync.Post(static s => ((MpvPlayer)s!).DrainEvents(), p);
        else ThreadPool.UnsafeQueueUserWorkItem(static s => s.DrainEvents(), p, preferLocal: false);
    }

    private void DrainEvents()
    {
        Volatile.Write(ref _drainQueued, 0);
        while (_handle != 0)
        {
            var ev = LibMpv.WaitEvent(_handle, 0);
            if (ev == null || ev->EventId == MpvEventId.None) break;
            Dispatch(ev);
        }
    }

    private void Dispatch(MpvEvent* ev)
    {
        switch (ev->EventId)
        {
            case MpvEventId.PropertyChange:
                var prop = (MpvEventProperty*)ev->Data;
                if (prop->Data == 0) break;   // property unavailable (e.g. no file loaded)
                switch (ev->ReplyUserdata)
                {
                    case ObsTimePos: PositionChanged?.Invoke(*(double*)prop->Data); break;
                    case ObsDuration: DurationChanged?.Invoke(*(double*)prop->Data); break;
                    case ObsPause: PausedChanged?.Invoke(*(int*)prop->Data != 0); break;
                }
                break;

            case MpvEventId.FileLoaded:
                FileLoaded?.Invoke();
                break;

            case MpvEventId.EndFile:
                var end = (MpvEventEndFile*)ev->Data;
                if (end->Reason == 4) PlaybackEnded?.Invoke(LibMpv.ErrorString(end->Error));
                else if (end->Reason == 0) PlaybackEnded?.Invoke(null);
                break;
        }
    }

    public void Dispose()
    {
        if (_handle == 0) return;
        var h = _handle;
        _handle = 0;
        LibMpv.TerminateDestroy(h);
        if (_self.IsAllocated) _self.Free();
    }
}
