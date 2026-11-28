using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ClipGoblin.Media.Mpv;

// Minimal libmpv client API (mpv/client.h, mpv/render.h, mpv/render_gl.h — API v2.x).
// LibraryImport = source-generated marshalling, so this stays Native-AOT friendly.

internal enum MpvFormat
{
    None = 0, String = 1, OsdString = 2, Flag = 3, Int64 = 4, Double = 5, Node = 6,
}

internal enum MpvEventId
{
    None = 0, Shutdown = 1, LogMessage = 2, GetPropertyReply = 3, SetPropertyReply = 4,
    CommandReply = 5, StartFile = 6, EndFile = 7, FileLoaded = 8, Idle = 11, Tick = 14,
    ClientMessage = 16, VideoReconfig = 17, AudioReconfig = 18, Seek = 20, PlaybackRestart = 21,
    PropertyChange = 22, QueueOverflow = 24, Hook = 25,
}

internal enum MpvRenderParamType
{
    Invalid = 0, ApiType = 1, OpenGlInitParams = 2, OpenGlFbo = 3, FlipY = 4, Depth = 5,
    IccProfile = 6, AmbientLight = 7, X11Display = 8, WlDisplay = 9, AdvancedControl = 10,
    NextFrameInfo = 11, BlockForTargetTime = 12, SkipRendering = 13,
}

[StructLayout(LayoutKind.Sequential)]
internal struct MpvEvent
{
    public MpvEventId EventId;
    public int Error;
    public ulong ReplyUserdata;
    public nint Data;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MpvEventProperty
{
    public nint Name;      // const char*
    public MpvFormat Format;
    public nint Data;      // pointer to value of `Format`
}

[StructLayout(LayoutKind.Sequential)]
internal struct MpvEventEndFile
{
    public int Reason;     // 0 eof, 2 stop, 3 quit, 4 error, 5 redirect
    public int Error;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MpvRenderParam
{
    public MpvRenderParamType Type;
    public nint Data;

    public MpvRenderParam(MpvRenderParamType type, nint data) { Type = type; Data = data; }
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MpvOpenGlInitParams
{
    public delegate* unmanaged[Cdecl]<nint, nint, nint> GetProcAddress;
    public nint GetProcAddressCtx;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MpvOpenGlFbo
{
    public int Fbo;
    public int W;
    public int H;
    public int InternalFormat;
}

internal static unsafe partial class LibMpv
{
    private const string Lib = "libmpv-2";

    [LibraryImport(Lib, EntryPoint = "mpv_create")]
    public static partial nint Create();

    [LibraryImport(Lib, EntryPoint = "mpv_initialize")]
    public static partial int Initialize(nint ctx);

    [LibraryImport(Lib, EntryPoint = "mpv_terminate_destroy")]
    public static partial void TerminateDestroy(nint ctx);

    [LibraryImport(Lib, EntryPoint = "mpv_error_string")]
    private static partial nint ErrorStringPtr(int error);

    public static string ErrorString(int error) => Marshal.PtrToStringUTF8(ErrorStringPtr(error)) ?? $"mpv error {error}";

    [LibraryImport(Lib, EntryPoint = "mpv_set_option_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetOptionString(nint ctx, string name, string value);

    [LibraryImport(Lib, EntryPoint = "mpv_set_property_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetPropertyString(nint ctx, string name, string value);

    [LibraryImport(Lib, EntryPoint = "mpv_set_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetProperty(nint ctx, string name, MpvFormat format, void* data);

    [LibraryImport(Lib, EntryPoint = "mpv_get_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int GetProperty(nint ctx, string name, MpvFormat format, void* data);

    [LibraryImport(Lib, EntryPoint = "mpv_observe_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int ObserveProperty(nint ctx, ulong replyUserdata, string name, MpvFormat format);

    [LibraryImport(Lib, EntryPoint = "mpv_command")]
    public static partial int Command(nint ctx, nint* args);

    [LibraryImport(Lib, EntryPoint = "mpv_wait_event")]
    public static partial MpvEvent* WaitEvent(nint ctx, double timeout);

    [LibraryImport(Lib, EntryPoint = "mpv_set_wakeup_callback")]
    public static partial void SetWakeupCallback(nint ctx, delegate* unmanaged[Cdecl]<nint, void> cb, nint data);

    // ---- render API ----

    [LibraryImport(Lib, EntryPoint = "mpv_render_context_create")]
    public static partial int RenderContextCreate(nint* res, nint mpv, MpvRenderParam* parameters);

    [LibraryImport(Lib, EntryPoint = "mpv_render_context_set_update_callback")]
    public static partial void RenderContextSetUpdateCallback(nint ctx, delegate* unmanaged[Cdecl]<nint, void> cb, nint data);

    [LibraryImport(Lib, EntryPoint = "mpv_render_context_update")]
    public static partial ulong RenderContextUpdate(nint ctx);

    [LibraryImport(Lib, EntryPoint = "mpv_render_context_render")]
    public static partial int RenderContextRender(nint ctx, MpvRenderParam* parameters);

    [LibraryImport(Lib, EntryPoint = "mpv_render_context_report_swap")]
    public static partial void RenderContextReportSwap(nint ctx);

    [LibraryImport(Lib, EntryPoint = "mpv_render_context_free")]
    public static partial void RenderContextFree(nint ctx);

    /// <summary>Runs an mpv command given as a string list (null-terminated char** for mpv_command).</summary>
    public static int Command(nint ctx, ReadOnlySpan<string> args)
    {
        var ptrs = stackalloc nint[args.Length + 1];
        try
        {
            for (var i = 0; i < args.Length; i++)
                ptrs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            ptrs[args.Length] = 0;
            return Command(ctx, ptrs);
        }
        finally
        {
            for (var i = 0; i < args.Length; i++)
                if (ptrs[i] != 0) Marshal.FreeCoTaskMem(ptrs[i]);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Check(int result, string what)
    {
        if (result < 0) throw new MpvException($"{what}: {ErrorString(result)}", result);
    }
}

public sealed class MpvException(string message, int code) : Exception(message)
{
    public int Code { get; } = code;
}
