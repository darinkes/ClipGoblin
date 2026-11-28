using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using ClipGoblin.Media;
using ClipGoblin.Media.Mpv;

namespace ClipGoblin.App.Controls;

/// <summary>
/// Shows the video of an <see cref="MpvPlayer"/> by letting mpv render into Avalonia's OpenGL framebuffer.
/// All mpv render calls happen inside the GL callbacks, where the GL context is current.
/// </summary>
public sealed class MpvVideoView : OpenGlControlBase
{
    public static readonly StyledProperty<IMediaPlayer?> PlayerProperty =
        AvaloniaProperty.Register<MpvVideoView, IMediaPlayer?>(nameof(Player));

    private MpvGlRenderer? _renderer;
    private MpvPlayer? _rendererPlayer;

    /// <summary>The player to show. Only <see cref="MpvPlayer"/> can render video; others leave the view black.</summary>
    public IMediaPlayer? Player
    {
        get => GetValue(PlayerProperty);
        set => SetValue(PlayerProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PlayerProperty)
        {
            // The renderer is (re)created in the next GL callback, where the context is current.
            RequestNextFrameRendering();
        }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        DisposeRenderer();
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        EnsureRenderer(gl);
        if (_renderer is null)
        {
            gl.ClearColor(0, 0, 0, 1);
            gl.Clear(GlConsts.GL_COLOR_BUFFER_BIT);
            return;
        }

        double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        int width = Math.Max(1, (int)Math.Round(Bounds.Width * scaling));
        int height = Math.Max(1, (int)Math.Round(Bounds.Height * scaling));
        _renderer.Render(fb, width, height, flipY: true);
        _renderer.ReportSwap();
    }

    private void EnsureRenderer(GlInterface gl)
    {
        var player = Player as MpvPlayer;
        if (ReferenceEquals(player, _rendererPlayer))
        {
            return;
        }

        DisposeRenderer();
        if (player is null)
        {
            return;
        }

        _renderer = player.CreateGlRenderer(gl.GetProcAddress);
        _rendererPlayer = player;
        _renderer.FrameReady += OnFrameReady;
    }

    /// <summary>Called on an mpv thread: only schedule a redraw on the UI thread.</summary>
    private void OnFrameReady()
    {
        Dispatcher.UIThread.Post(RequestNextFrameRendering, DispatcherPriority.Render);
    }

    private void DisposeRenderer()
    {
        _renderer?.Dispose();
        _renderer = null;
        _rendererPlayer = null;
    }
}
