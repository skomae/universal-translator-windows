using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace UniversalTranslator.Controls;

/// <summary>
/// The hold-to-talk countdown: a slim track with a fill that drains left to
/// right as the hold runs out, the same read as the Android HoldBar. The
/// fraction comes from <see cref="UniversalTranslator.Core.HoldBarTiming"/>.
/// </summary>
public sealed class HoldBar : Control
{
    public static readonly StyledProperty<double> FractionProperty =
        AvaloniaProperty.Register<HoldBar, double>(nameof(Fraction), 1);

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<HoldBar, IBrush?>(nameof(TrackBrush),
            new SolidColorBrush(Color.FromArgb(31, 255, 255, 255)));

    public static readonly StyledProperty<IBrush?> FillBrushProperty =
        AvaloniaProperty.Register<HoldBar, IBrush?>(nameof(FillBrush),
            new SolidColorBrush(Color.FromArgb(166, 45, 108, 223)));

    public static readonly StyledProperty<double> BarHeightProperty =
        AvaloniaProperty.Register<HoldBar, double>(nameof(BarHeight), 4);

    static HoldBar()
    {
        AffectsRender<HoldBar>(FractionProperty, TrackBrushProperty, FillBrushProperty);
    }

    public double Fraction
    {
        get => GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    public IBrush? TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public IBrush? FillBrush
    {
        get => GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    public double BarHeight
    {
        get => GetValue(BarHeightProperty);
        set => SetValue(BarHeightProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) || double.IsNaN(availableSize.Width)
            ? 0
            : availableSize.Width;
        return new Size(width, BarHeight);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0 || height <= 0) return;

        var radius = height / 2;
        context.DrawRectangle(TrackBrush, null, new Rect(0, 0, width, height), radius, radius);

        var fraction = Math.Clamp(Fraction, 0, 1);
        if (fraction <= 0) return;
        context.DrawRectangle(FillBrush, null, new Rect(0, 0, width * fraction, height), radius, radius);
    }
}
