using System.Runtime.InteropServices;

namespace ClipGoblin.Media.Mpv;

// Minimal bindings for the libmpv client API (mpv/client.h, mpv/render.h, mpv/render_gl.h, API v2.x).
// LibraryImport generates the marshalling code at compile time, which keeps this Native-AOT friendly.

internal enum MpvFormat
{
    None = 0,
    String = 1,
    OsdString = 2,
    Flag = 3,
    Int64 = 4,
    Double = 5,
    Node = 6,
}

internal enum MpvEventId
{
    None = 0,
    Shutdown = 1,
    LogMessage = 2,
    GetPropertyReply = 3,
    SetPropertyReply = 4,
    CommandReply = 5,
    StartFile = 6,
    EndFile = 7,
    FileLoaded = 8,
    Idle = 11,
    Tick = 14,
    ClientMessage = 16,
    VideoReconfig = 17,
    AudioReconfig = 18,
    Seek = 20,
    PlaybackRestart = 21,
    PropertyChange = 22,
    QueueOverflow = 24,
    Hook = 25,
}

internal enum MpvEndFileReason
{
    Eof = 0,
    Stop = 2,
    Quit = 3,
    Error = 4,
    Redirect = 5,
}

internal enum MpvRenderParamType
{
    Invalid = 0,
    ApiType = 1,
    OpenGlInitParams = 2,
    OpenGlFbo = 3,
    FlipY = 4,
    Depth = 5,
    IccProfile = 6,
    AmbientLight = 7,
    X11Display = 8,
    WlDisplay = 9,
    AdvancedControl = 10,
    NextFrameInfo = 11,
    BlockForTargetTime = 12,
    SkipRendering = 13,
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
    /// <summary>Property name (const char*).</summary>
    public nint Name;
    public MpvFormat Format;

    /// <summary>Pointer to the value, typed by <see cref="Format"/>. Zero if the property is unavailable.</summary>
    public nint Data;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MpvEventEndFile
{
    public MpvEndFileReason Reason;
    public int Error;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MpvRenderParam
{
    public MpvRenderParamType Type;
    public nint Data;

    public MpvRenderParam(MpvRenderParamType type, nint data)
    {
        Type = type;
        Data = data;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MpvOpenGlInitParams
{
    public delegate* unmanaged[Cdecl]<nint, nint, nint> GetProcAddress;
    public nint GetProcAddressContext;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MpvOpenGlFbo
{
    public int Fbo;
    public int Width;
    public int Height;
    public int InternalFormat;
}

internal static unsafe partial class LibMpv
{
    private const string LibraryName = "libmpv-2";

    [LibraryImport(LibraryName, EntryPoint = "mpv_create")]
    public static partial nint Create();

    [LibraryImport(LibraryName, EntryPoint = "mpv_initialize")]
    public static partial int Initialize(nint handle);

    [LibraryImport(LibraryName, EntryPoint = "mpv_terminate_destroy")]
    public static partial void TerminateDestroy(nint handle);

    [LibraryImport(LibraryName, EntryPoint = "mpv_error_string")]
    private static partial nint ErrorStringPointer(int error);

    [LibraryImport(LibraryName, EntryPoint = "mpv_set_option_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetOptionString(nint handle, string name, string value);

    [LibraryImport(LibraryName, EntryPoint = "mpv_set_property_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetPropertyString(nint handle, string name, string value);

    [LibraryImport(LibraryName, EntryPoint = "mpv_get_property_string", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetPropertyStringPointer(nint handle, string name);

    [LibraryImport(LibraryName, EntryPoint = "mpv_free")]
    private static partial void Free(nint data);

    [LibraryImport(LibraryName, EntryPoint = "mpv_set_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetProperty(nint handle, string name, MpvFormat format, void* data);

    [LibraryImport(LibraryName, EntryPoint = "mpv_get_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int GetProperty(nint handle, string name, MpvFormat format, void* data);

    [LibraryImport(LibraryName, EntryPoint = "mpv_observe_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int ObserveProperty(nint handle, ulong replyUserdata, string name, MpvFormat format);

    [LibraryImport(LibraryName, EntryPoint = "mpv_command")]
    private static partial int Command(nint handle, nint* arguments);

    [LibraryImport(LibraryName, EntryPoint = "mpv_wait_event")]
    public static partial MpvEvent* WaitEvent(nint handle, double timeout);

    [LibraryImport(LibraryName, EntryPoint = "mpv_set_wakeup_callback")]
    public static partial void SetWakeupCallback(nint handle, delegate* unmanaged[Cdecl]<nint, void> callback, nint data);

    [LibraryImport(LibraryName, EntryPoint = "mpv_render_context_create")]
    public static partial int RenderContextCreate(nint* context, nint handle, MpvRenderParam* parameters);

    [LibraryImport(LibraryName, EntryPoint = "mpv_render_context_set_update_callback")]
    public static partial void RenderContextSetUpdateCallback(nint context, delegate* unmanaged[Cdecl]<nint, void> callback, nint data);

    [LibraryImport(LibraryName, EntryPoint = "mpv_render_context_update")]
    public static partial ulong RenderContextUpdate(nint context);

    [LibraryImport(LibraryName, EntryPoint = "mpv_render_context_render")]
    public static partial int RenderContextRender(nint context, MpvRenderParam* parameters);

    [LibraryImport(LibraryName, EntryPoint = "mpv_render_context_report_swap")]
    public static partial void RenderContextReportSwap(nint context);

    [LibraryImport(LibraryName, EntryPoint = "mpv_render_context_free")]
    public static partial void RenderContextFree(nint context);

    /// <summary>Reads a property as text, or null if it is unavailable. Frees mpv's copy of the string.</summary>
    public static string? GetPropertyString(nint handle, string name)
    {
        nint value = GetPropertyStringPointer(handle, name);
        if (value == 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUTF8(value);
        }
        finally
        {
            Free(value);
        }
    }

    public static string ErrorString(int error)
    {
        return Marshal.PtrToStringUTF8(ErrorStringPointer(error)) ?? $"mpv error {error}";
    }

    /// <summary>Runs an mpv command, passing the arguments as the null-terminated char* array mpv expects.</summary>
    public static int Command(nint handle, ReadOnlySpan<string> arguments)
    {
        nint* utf8Arguments = stackalloc nint[arguments.Length + 1];
        try
        {
            for (int i = 0; i < arguments.Length; i++)
            {
                utf8Arguments[i] = Marshal.StringToCoTaskMemUTF8(arguments[i]);
            }

            utf8Arguments[arguments.Length] = 0;
            return Command(handle, utf8Arguments);
        }
        finally
        {
            for (int i = 0; i < arguments.Length; i++)
            {
                Marshal.FreeCoTaskMem(utf8Arguments[i]);
            }
        }
    }

    /// <summary>Throws an <see cref="MpvException"/> if <paramref name="result"/> is an mpv error code.</summary>
    public static void ThrowOnError(int result, string operation)
    {
        if (result < 0)
        {
            throw new MpvException($"{operation}: {ErrorString(result)}", result);
        }
    }
}

public sealed class MpvException(string message, int code) : Exception(message)
{
    public int Code { get; } = code;
}
