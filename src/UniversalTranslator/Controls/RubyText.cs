using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using UniversalTranslator.Core;

namespace UniversalTranslator.Controls;

/// <summary>Where one ruby column ended up. Exposed so tests and probes can check the stack.</summary>
public sealed record RubyTextColumn(string Text, string? Pinyin, Rect PinyinBounds, Rect BaseBounds);

/// <summary>
/// Pinyin above each Han character, like the Android app.
///
/// Avalonia has no ruby primitive, so this control does the layout itself:
/// <see cref="PinyinRuby.Rows"/> turns text + pinyin into unbreakable columns,
/// <see cref="RubyLayout"/> wraps those columns into lines, and each column is
/// drawn as two FormattedTexts — the small syllable centred over the larger
/// character. Columns without a syllable keep the syllable band reserved, so
/// Latin words and punctuation stay level with the characters beside them.
/// If no character has a reading, it falls back to ordinary wrapped text.
/// </summary>
public sealed class RubyText : Control
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<RubyText, string?>(nameof(Text));

    /// <summary>Space-separated syllables, one per Han character (as ASR/romanisation gives them).</summary>
    public static readonly StyledProperty<string?> PinyinProperty =
        AvaloniaProperty.Register<RubyText, string?>(nameof(Pinyin));

    /// <summary>Fallback reading for a character when the syllable count does not line up.</summary>
    public static readonly StyledProperty<Func<string, string?>?> PerCharacterReadingProperty =
        AvaloniaProperty.Register<RubyText, Func<string, string?>?>(nameof(PerCharacterReading));

    public static readonly StyledProperty<double> BaseFontSizeProperty =
        AvaloniaProperty.Register<RubyText, double>(nameof(BaseFontSize), 18);

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<RubyText, IBrush?>(nameof(Foreground), Brushes.White);

    public static readonly StyledProperty<IBrush?> PinyinForegroundProperty =
        AvaloniaProperty.Register<RubyText, IBrush?>(nameof(PinyinForeground), Brushes.Gray);

    private static readonly FontFamily DefaultFontFamily =
        FontFamily.Parse("Segoe UI, PingFang SC, Microsoft YaHei, Noto Sans CJK SC, sans-serif");

    public static readonly StyledProperty<FontFamily> FontFamilyProperty =
        AvaloniaProperty.Register<RubyText, FontFamily>(nameof(FontFamily), DefaultFontFamily);

    public static readonly StyledProperty<double> ColumnGapProperty =
        AvaloniaProperty.Register<RubyText, double>(nameof(ColumnGap), 2);

    public static readonly StyledProperty<double> LineGapProperty =
        AvaloniaProperty.Register<RubyText, double>(nameof(LineGap), 6);

    public static readonly StyledProperty<IBrush?> SelectionBrushProperty =
        AvaloniaProperty.Register<RubyText, IBrush?>(nameof(SelectionBrush), new SolidColorBrush(Color.FromArgb(0x66, 0x3D, 0x8B, 0xFF)));

    public static readonly StyledProperty<FontWeight> FontWeightProperty =
        AvaloniaProperty.Register<RubyText, FontWeight>(nameof(FontWeight), FontWeight.Normal);

    public static FontFamily DefaultFont => DefaultFontFamily;

    static RubyText()
    {
        AffectsMeasure<RubyText>(
            TextProperty, PinyinProperty, PerCharacterReadingProperty, BaseFontSizeProperty,
            FontFamilyProperty, ColumnGapProperty, LineGapProperty, FontWeightProperty);
        AffectsRender<RubyText>(ForegroundProperty, PinyinForegroundProperty, SelectionBrushProperty);
        TextProperty.Changed.AddClassHandler<RubyText>((r, _) => r.ClearSelection());
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? Pinyin
    {
        get => GetValue(PinyinProperty);
        set => SetValue(PinyinProperty, value);
    }

    public Func<string, string?>? PerCharacterReading
    {
        get => GetValue(PerCharacterReadingProperty);
        set => SetValue(PerCharacterReadingProperty, value);
    }

    public double BaseFontSize
    {
        get => GetValue(BaseFontSizeProperty);
        set => SetValue(BaseFontSizeProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public IBrush? PinyinForeground
    {
        get => GetValue(PinyinForegroundProperty);
        set => SetValue(PinyinForegroundProperty, value);
    }

    public FontFamily FontFamily
    {
        get => GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public double ColumnGap
    {
        get => GetValue(ColumnGapProperty);
        set => SetValue(ColumnGapProperty, value);
    }

    public double LineGap
    {
        get => GetValue(LineGapProperty);
        set => SetValue(LineGapProperty, value);
    }

    public IBrush? SelectionBrush
    {
        get => GetValue(SelectionBrushProperty);
        set => SetValue(SelectionBrushProperty, value);
    }

    public FontWeight FontWeight
    {
        get => GetValue(FontWeightProperty);
        set => SetValue(FontWeightProperty, value);
    }

    // ---- selection ----------------------------------------------------------------------
    //
    // Drag across the text to select part of it, like any text on Windows. In
    // ruby mode the unit is a column (one Han character, or a run of Latin text);
    // in plain mode it is a character. Only one RubyText holds a selection at a
    // time, so the window always knows what "the selection" is.

    /// <summary>The control holding the current text selection, if any.</summary>
    public static RubyText? ActiveSelection { get; private set; }

    /// <summary>Raised (on the UI thread) when any RubyText's selection changes.</summary>
    public static event Action? AnySelectionChanged;

    private int _anchor = -1;
    private int _caret = -1;
    private bool _dragging;
    private Point _pressedAt;

    /// <summary>True when a non-empty part of the text is selected.</summary>
    public bool HasSelection => _anchor >= 0 && _caret >= 0 && _anchor != _caret;

    /// <summary>The selected part of <see cref="Text"/>, or null.</summary>
    public string? SelectedText
    {
        get
        {
            if (!HasSelection) return null;
            var (a, b) = (Math.Min(_anchor, _caret), Math.Max(_anchor, _caret));
            if (ShowingRuby)
            {
                if (b > Columns.Count) return null;
                return string.Concat(Columns.Skip(a).Take(b - a).Select(c => c.Text));
            }
            var text = Text ?? string.Empty;
            if (b > text.Length) return null;
            return text[a..b];
        }
    }

    public void SelectAll()
    {
        _anchor = 0;
        _caret = ShowingRuby ? Columns.Count : (Text ?? string.Empty).Length;
        BecomeActive();
    }

    public void ClearSelection()
    {
        if (_anchor < 0 && _caret < 0) return;
        _anchor = _caret = -1;
        if (ReferenceEquals(ActiveSelection, this))
        {
            ActiveSelection = null;
            AnySelectionChanged?.Invoke();
        }
        InvalidateVisual();
    }

    /// <summary>Clears whatever text is selected anywhere.</summary>
    public static void ClearActiveSelection() => ActiveSelection?.ClearSelection();

    private void BecomeActive()
    {
        if (!ReferenceEquals(ActiveSelection, this)) ActiveSelection?.ClearSelection();
        ActiveSelection = HasSelection ? this : null;
        AnySelectionChanged?.Invoke();
        InvalidateVisual();
    }

    /// <summary>Index of the boundary nearest <paramref name="p"/> (before or after a unit).</summary>
    private int BoundaryAt(Point p)
    {
        if (ShowingRuby)
        {
            if (Columns.Count == 0) return 0;
            // The line the point is on, then the column under it.
            var best = 0;
            var bestDistance = double.MaxValue;
            for (var i = 0; i < Columns.Count; i++)
            {
                var c = Columns[i];
                var top = c.PinyinBounds.Top;
                var bottom = c.BaseBounds.Bottom;
                var dy = p.Y < top ? top - p.Y : p.Y > bottom ? p.Y - bottom : 0;
                var left = Math.Min(c.PinyinBounds.Left, c.BaseBounds.Left);
                var right = Math.Max(c.PinyinBounds.Right, c.BaseBounds.Right);
                var dx = p.X < left ? left - p.X : p.X > right ? p.X - right : 0;
                var distance = dy * 1000 + dx;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = p.X > (left + right) / 2 ? i + 1 : i;
                }
            }
            return best;
        }
        if (_plain is null) return 0;
        var hit = _plain.HitTestPoint(p);
        return Math.Clamp(hit.TextPosition + (hit.IsTrailing ? 1 : 0), 0, (Text ?? string.Empty).Length);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        _pressedAt = point.Position;
        if (e.ClickCount == 2)
        {
            SelectAll();
            e.Handled = true;
            return;
        }
        if ((e.KeyModifiers & KeyModifiers.Shift) != 0 && HasSelection && ReferenceEquals(ActiveSelection, this))
        {
            _caret = BoundaryAt(point.Position);
            BecomeActive();
            e.Handled = true;
            return;
        }
        _anchor = _caret = BoundaryAt(point.Position);
        _dragging = true;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _pressedAt.X) + Math.Abs(p.Y - _pressedAt.Y) < 4) return;
        var caret = BoundaryAt(p);
        if (caret == _caret) return;
        _caret = caret;
        BecomeActive();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);
        if (HasSelection)
        {
            // A drag selected text: don't let the row treat it as a click.
            e.Handled = true;
        }
        else
        {
            ClearSelection();
            ClearActiveSelection();
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = false;
    }

    private void DrawSelection(DrawingContext context)
    {
        if (!HasSelection || SelectionBrush is null) return;
        var (a, b) = (Math.Min(_anchor, _caret), Math.Max(_anchor, _caret));
        if (ShowingRuby)
        {
            for (var i = a; i < b && i < Columns.Count; i++)
            {
                var c = Columns[i];
                var left = Math.Min(c.PinyinBounds.Left, c.BaseBounds.Left) - ColumnGap / 2;
                var right = Math.Max(c.PinyinBounds.Right, c.BaseBounds.Right) + ColumnGap / 2;
                context.FillRectangle(SelectionBrush, new Rect(left, c.PinyinBounds.Top, right - left, c.BaseBounds.Bottom - c.PinyinBounds.Top));
            }
            return;
        }
        if (_plain is null) return;
        foreach (var rect in _plain.HitTestTextRange(a, b - a)) context.FillRectangle(SelectionBrush, rect);
    }

    /// <summary>The laid-out columns; empty when it fell back to plain text.</summary>
    public IReadOnlyList<RubyTextColumn> Columns { get; private set; } = Array.Empty<RubyTextColumn>();

    /// <summary>True when at least one column carries a syllable.</summary>
    public bool ShowingRuby { get; private set; }

    private readonly List<PieceBox> _boxes = new();
    private TextLayout? _plain;
    private double _plainWidth = double.NaN;

    private sealed record PieceBox(
        string Text, string? Pinyin,
        double BaseWidth, double BaseHeight,
        double PinyinWidth, double PinyinHeight,
        double ColumnWidth);

    protected override Size MeasureOverride(Size availableSize)
    {
        MeasurePieces();
        var width = availableSize.Width;
        if (double.IsNaN(width) || width <= 0) width = 600;
        var size = ArrangeInto(width);
        return new Size(size.Width, size.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        MeasurePieces();
        var width = double.IsPositiveInfinity(finalSize.Width) ? 600 : finalSize.Width;
        var size = ArrangeInto(width);
        return new Size(finalSize.Width, size.Height);
    }

    private void MeasurePieces()
    {
        var text = Text ?? string.Empty;
        if (string.IsNullOrEmpty(text))
        {
            _boxes.Clear();
            ShowingRuby = false;
            _plain = null;
            return;
        }

        var reading = PerCharacterReading;
        // Whole words first (银行 yín háng), then the per-character table.
        var pinyin = Pinyin ?? (reading is null ? null : PinyinWords.Line(text, reading));
        var pieces = PinyinRuby.Rows(text, pinyin, reading);
        ShowingRuby = PinyinRuby.Usable(pieces);
        _boxes.Clear();
        _plain = null;

        if (!ShowingRuby) return;

        var typeface = new Typeface(FontFamily, FontStyle.Normal, FontWeight);
        var baseSize = Math.Max(1, BaseFontSize);
        var pinyinSize = Math.Max(8, Math.Round(baseSize * 0.55, 1));
        var baseHeight = MeasureText("国", typeface, baseSize).Height;
        var pinyinHeight = MeasureText("ni", typeface, pinyinSize).Height;

        foreach (var piece in pieces)
        {
            var baseText = MeasureText(piece.Text, typeface, baseSize);
            var pinyinText = piece.Pinyin is null ? null : MeasureText(piece.Pinyin, typeface, pinyinSize);
            var columnWidth = Math.Ceiling(Math.Max(baseText.Width, pinyinText?.Width ?? 0));
            _boxes.Add(new PieceBox(
                piece.Text,
                piece.Pinyin,
                baseText.Width,
                baseText.Height,
                pinyinText?.Width ?? 0,
                pinyinText?.Height ?? 0,
                columnWidth));
        }
    }

    private Size ArrangeInto(double width)
    {
        if (!ShowingRuby || _boxes.Count == 0)
        {
            return ArrangePlain(width);
        }

        var metrics = _boxes.Select(b => new RubyColumnMetrics(b.ColumnWidth, b.PinyinHeight + b.BaseHeight)).ToList();
        var lines = RubyLayout.Flow(metrics, width, ColumnGap);
        var typeface = new Typeface(FontFamily, FontStyle.Normal, FontWeight);
        var baseSize = Math.Max(1, BaseFontSize);
        var pinyinSize = Math.Max(8, Math.Round(baseSize * 0.55, 1));
        var pinyinBand = _boxes.Max(b => b.PinyinHeight);

        var columns = new List<RubyTextColumn>(_boxes.Count);
        var y = 0.0;
        var widest = 0.0;

        foreach (var line in lines)
        {
            var x = 0.0;
            for (var i = line.Start; i < line.Start + line.Count; i++)
            {
                var box = _boxes[i];
                var pinyinX = x + (box.ColumnWidth - box.PinyinWidth) / 2;
                var baseX = x + (box.ColumnWidth - box.BaseWidth) / 2;
                var pinyinBounds = new Rect(pinyinX, y, box.PinyinWidth, pinyinBand);
                var baseBounds = new Rect(baseX, y + pinyinBand, box.BaseWidth, box.BaseHeight);
                columns.Add(new RubyTextColumn(box.Text, box.Pinyin, pinyinBounds, baseBounds));
                x += box.ColumnWidth + ColumnGap;
            }

            widest = Math.Max(widest, line.Width);
            y += line.Height + LineGap;
        }

        Columns = columns;
        var height = Math.Max(0, y - (lines.Count > 0 ? LineGap : 0));
        return new Size(widest, height);
    }

    private Size ArrangePlain(double width)
    {
        Columns = Array.Empty<RubyTextColumn>();
        var text = Text ?? string.Empty;
        if (text.Length == 0)
        {
            _plain = null;
            return new Size(0, 0);
        }

        var layoutWidth = double.IsPositiveInfinity(width) || width <= 0 ? 600 : width;
        if (_plain is null || Math.Abs(_plainWidth - layoutWidth) > 0.5)
        {
            _plain = new TextLayout(
                text,
                new Typeface(FontFamily, FontStyle.Normal, FontWeight),
                Math.Max(1, BaseFontSize),
                Foreground ?? Brushes.White,
                maxWidth: layoutWidth,
                textWrapping: TextWrapping.Wrap);
            _plainWidth = layoutWidth;
        }

        return new Size(_plain.Width, _plain.Height);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        // Hit-testable everywhere, not only on the glyphs, so a drag can start between characters.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        DrawSelection(context);
        if (!ShowingRuby)
        {
            _plain?.Draw(context, new Point(0, 0));
            return;
        }

        var typeface = new Typeface(FontFamily, FontStyle.Normal, FontWeight);
        var baseSize = Math.Max(1, BaseFontSize);
        var pinyinSize = Math.Max(8, Math.Round(baseSize * 0.55, 1));
        var baseBrush = Foreground ?? Brushes.White;
        var pinyinBrush = PinyinForeground ?? Brushes.Gray;

        foreach (var column in Columns)
        {
            if (column.Pinyin is { Length: > 0 })
            {
                var pinyinText = new FormattedText(
                    column.Pinyin, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    typeface, pinyinSize, pinyinBrush);
                context.DrawText(pinyinText, new Point(column.PinyinBounds.X, column.PinyinBounds.Y));
            }

            var baseText = new FormattedText(
                column.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                typeface, baseSize, baseBrush);
            context.DrawText(baseText, new Point(column.BaseBounds.X, column.BaseBounds.Y));
        }
    }

    private static FormattedText MeasureText(string text, Typeface typeface, double size) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, null);
}
