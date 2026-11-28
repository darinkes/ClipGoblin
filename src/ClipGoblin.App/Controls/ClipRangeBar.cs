using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ClipGoblin.App.Controls;

/// <summary>
/// Draws the marked clip range as a coloured band, meant to sit right under the timeline slider.
/// Nothing is drawn while <see cref="IsActive"/> is false or the duration is unknown.
/// </summary>
public sealed class ClipRangeBar : Control
{
    public static readonly StyledProperty<double> DurationProperty =
        AvaloniaProperty.Register<ClipRangeBar, double>(nameof(Duration));

    public static readonly StyledProperty<double> StartProperty =
        AvaloniaProperty.Register<ClipRangeBar, double>(nameof(Start));

    public static readonly StyledProperty<double> EndProperty =
        AvaloniaProperty.Register<ClipRangeBar, double>(nameof(End));

    public static readonly StyledProperty<bool> IsActiveProperty =
        AvaloniaProperty.Register<ClipRangeBar, bool>(nameof(IsActive));

    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<ClipRangeBar, IBrush?>(nameof(Fill));

    static ClipRangeBar()
    {
        AffectsRender<ClipRangeBar>(DurationProperty, StartProperty, EndProperty, IsActiveProperty, FillProperty);
    }

    public double Duration
    {
        get => GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    public double Start
    {
        get => GetValue(StartProperty);
        set => SetValue(StartProperty, value);
    }

    public double End
    {
        get => GetValue(EndProperty);
        set => SetValue(EndProperty, value);
    }

    public bool IsActive
    {
        get => GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (!IsActive || Duration <= 0 || Fill is null)
        {
            return;
        }

        double width = Bounds.Width;
        double left = Math.Clamp(Start / Duration, 0, 1) * width;
        double right = Math.Clamp(End / Duration, 0, 1) * width;
        if (right <= left)
        {
            return;
        }

        context.FillRectangle(Fill, new Rect(left, 0, right - left, Bounds.Height), cornerRadius: 2);
    }
}
