using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ClipGoblin.Media.Mpv;

/// <summary>
/// mpv render context for OpenGL. Every method must be called on the thread that owns the GL context,
/// with that context current. <see cref="FrameReady"/> fires on an mpv thread: only schedule a redraw from it.
/// </summary>
public sealed unsafe class MpvGlRenderer : IDisposable
{
    private readonly MpvPlayer _player;
    private readonly Func<string, nint> _getProcAddress;
    private GCHandle _selfHandle;
    private nint _context;

    internal MpvGlRenderer(MpvPlayer player, Func<string, nint> getProcAddress)
    {
        _player = player;
        _getProcAddress = getProcAddress;
        _selfHandle = GCHandle.Alloc(this);
        _context = CreateContext(player.Handle);

        LibMpv.RenderContextSetUpdateCallback(_context, &OnUpdate, GCHandle.ToIntPtr(_selfHandle));
        player.OnRendererAttached();
    }

    /// <summary>mpv has a new frame or needs a redraw. Raised on an mpv thread.</summary>
    public event Action? FrameReady;

    /// <summary>Renders the current video frame into framebuffer <paramref name="fbo"/> of the given pixel size.</summary>
    public void Render(int fbo, int width, int height, bool flipY)
    {
        if (_context == 0 || width <= 0 || height <= 0)
        {
            return;
        }

        // Acknowledge the update; otherwise mpv stops sending update callbacks.
        LibMpv.RenderContextUpdate(_context);

        var target = new MpvOpenGlFbo { Fbo = fbo, Width = width, Height = height, InternalFormat = 0 };
        int flip = flipY ? 1 : 0;

        // Never block the UI/render thread waiting for the frame's display time.
        int blockForTargetTime = 0;

        MpvRenderParam* parameters = stackalloc MpvRenderParam[]
        {
            new(MpvRenderParamType.OpenGlFbo, (nint)(&target)),
            new(MpvRenderParamType.FlipY, (nint)(&flip)),
            new(MpvRenderParamType.BlockForTargetTime, (nint)(&blockForTargetTime)),
            new(MpvRenderParamType.Invalid, 0),
        };
        LibMpv.RenderContextRender(_context, parameters);
    }

    public void ReportSwap()
    {
        if (_context != 0)
        {
            LibMpv.RenderContextReportSwap(_context);
        }
    }

    public void Dispose()
    {
        if (_context == 0)
        {
            return;
        }

        nint context = _context;
        _context = 0;
        _player.OnRendererDetached();

        // Blocks until mpv has stopped using GL, so the GL context must still be current here.
        LibMpv.RenderContextFree(context);
        if (_selfHandle.IsAllocated)
        {
            _selfHandle.Free();
        }
    }

    private nint CreateContext(nint playerHandle)
    {
        nint apiType = Marshal.StringToCoTaskMemUTF8("opengl");
        try
        {
            var initParams = new MpvOpenGlInitParams
            {
                GetProcAddress = &GetProcAddressThunk,
                GetProcAddressContext = GCHandle.ToIntPtr(_selfHandle),
            };

            // We don't implement mpv's "advanced control" contract.
            int advancedControl = 0;

            MpvRenderParam* parameters = stackalloc MpvRenderParam[]
            {
                new(MpvRenderParamType.ApiType, apiType),
                new(MpvRenderParamType.OpenGlInitParams, (nint)(&initParams)),
                new(MpvRenderParamType.AdvancedControl, (nint)(&advancedControl)),
                new(MpvRenderParamType.Invalid, 0),
            };

            nint context;
            int result = LibMpv.RenderContextCreate(&context, playerHandle, parameters);
            if (result < 0)
            {
                _selfHandle.Free();
                throw new MpvException($"mpv_render_context_create: {LibMpv.ErrorString(result)}", result);
            }

            return context;
        }
        finally
        {
            Marshal.FreeCoTaskMem(apiType);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint GetProcAddressThunk(nint context, nint name)
    {
        if (GCHandle.FromIntPtr(context).Target is not MpvGlRenderer renderer)
        {
            return 0;
        }

        string? functionName = Marshal.PtrToStringUTF8(name);
        return functionName is null ? 0 : renderer._getProcAddress(functionName);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnUpdate(nint data)
    {
        if (GCHandle.FromIntPtr(data).Target is MpvGlRenderer renderer)
        {
            renderer.FrameReady?.Invoke();
        }
    }
}
