using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ClipGoblin.Media.Mpv;

/// <summary>
/// mpv render context for OpenGL. Every method must be called on the thread that owns the GL context,
/// with that context current. <see cref="FrameReady"/> fires on an mpv thread: just schedule a redraw from it.
/// </summary>
public sealed unsafe class MpvGlRenderer : IDisposable
{
    private readonly Func<string, nint> _getProcAddress;
    private GCHandle _self;
    private nint _ctx;

    /// <summary>mpv has a new frame (or needs a redraw). Raised on an mpv thread.</summary>
    public event Action? FrameReady;

    internal MpvGlRenderer(MpvPlayer player, Func<string, nint> getProcAddress)
    {
        _getProcAddress = getProcAddress;
        _self = GCHandle.Alloc(this);

        var apiType = Marshal.StringToCoTaskMemUTF8("opengl");
        try
        {
            var init = new MpvOpenGlInitParams
            {
                GetProcAddress = &GetProcAddressThunk,
                GetProcAddressCtx = GCHandle.ToIntPtr(_self),
            };
            int advanced = 0;   // we don't implement the advanced-control contract
            var ps = stackalloc MpvRenderParam[]
            {
                new(MpvRenderParamType.ApiType, apiType),
                new(MpvRenderParamType.OpenGlInitParams, (nint)(&init)),
                new(MpvRenderParamType.AdvancedControl, (nint)(&advanced)),
                new(MpvRenderParamType.Invalid, 0),
            };
            nint ctx;
            var rc = LibMpv.RenderContextCreate(&ctx, player.Handle, ps);
            if (rc < 0)
            {
                _self.Free();
                throw new MpvException($"mpv_render_context_create: {LibMpv.ErrorString(rc)}", rc);
            }
            _ctx = ctx;
        }
        finally
        {
            Marshal.FreeCoTaskMem(apiType);
        }

        LibMpv.RenderContextSetUpdateCallback(_ctx, &OnUpdate, GCHandle.ToIntPtr(_self));
        _player = player;
        player.OnRendererAttached();
    }

    private readonly MpvPlayer _player;

    /// <summary>Renders the current video frame into framebuffer <paramref name="fbo"/> of the given pixel size.</summary>
    public void Render(int fbo, int width, int height, bool flipY)
    {
        if (_ctx == 0 || width <= 0 || height <= 0) return;
        LibMpv.RenderContextUpdate(_ctx);   // acknowledge the update so mpv keeps sending them

        var target = new MpvOpenGlFbo { Fbo = fbo, W = width, H = height, InternalFormat = 0 };
        int flip = flipY ? 1 : 0;
        int block = 0;                      // never block the UI/render thread waiting for frame timing
        var ps = stackalloc MpvRenderParam[]
        {
            new(MpvRenderParamType.OpenGlFbo, (nint)(&target)),
            new(MpvRenderParamType.FlipY, (nint)(&flip)),
            new(MpvRenderParamType.BlockForTargetTime, (nint)(&block)),
            new(MpvRenderParamType.Invalid, 0),
        };
        LibMpv.RenderContextRender(_ctx, ps);
    }

    public void ReportSwap()
    {
        if (_ctx != 0) LibMpv.RenderContextReportSwap(_ctx);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint GetProcAddressThunk(nint ctx, nint name)
    {
        if (GCHandle.FromIntPtr(ctx).Target is not MpvGlRenderer r) return 0;
        var fn = Marshal.PtrToStringUTF8(name);
        return fn is null ? 0 : r._getProcAddress(fn);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnUpdate(nint data)
    {
        if (GCHandle.FromIntPtr(data).Target is MpvGlRenderer r) r.FrameReady?.Invoke();
    }

    public void Dispose()
    {
        if (_ctx == 0) return;
        var ctx = _ctx;
        _ctx = 0;
        _player.OnRendererDetached();
        LibMpv.RenderContextFree(ctx);   // blocks until mpv stopped using GL; needs the context current
        if (_self.IsAllocated) _self.Free();
    }
}
