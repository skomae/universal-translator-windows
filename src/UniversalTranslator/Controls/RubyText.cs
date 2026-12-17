using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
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

    public static FontFamily DefaultFont => DefaultFontFamily;

    static RubyText()
    {
        AffectsMeasure<RubyText>(
            TextProperty, PinyinProperty, PerCharacterReadingProperty, BaseFontSizeProperty,
            FontFamilyProperty, ColumnGapProperty, LineGapProperty);
        AffectsRender<RubyText>(ForegroundProperty, PinyinForegroundProperty);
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

    /// <summary>The laid-out columns; empty when it fell back to plain text.</summary>
    public IReadOnlyList<RubyTextColumn> Columns { get; private set; } = Array.Empty<RubyTextColumn>();

    /// <summary>True when at least one column carries a syllable.</summary>
    public bool ShowingRuby { get; private set; }

    // ---- text selection ---------------------------------------------------------
    // Dragging over the ruby selects: the press decides the band (pinyin above
    // the characters, or the characters themselves) and the drag spans columns.
    // Ctrl+C copies the selection. A stationary press is left unhandled so the
    // turn's own long-press/right-click still works.

    private static readonly IBrush SelectionHighlight =
        new SolidColorBrush(Color.Parse("#664C8FE8"));

    private const double DragThreshold = 6;

    private Point _pressPoint;
    private int _anchorColumn = -1;
    private bool _selectPinyin;
    private bool _selecting;
    private int _selStart = -1;
    private int _selEnd = -1;

    public RubyText()
    {
        Focusable = true;
        IsTabStop = false;
    }

    /// <summary>Copies the selected pinyin syllables or characters. True when something was copied.</summary>
    public bool CopySelection()
    {
        var text = SelectionText();
        if (string.IsNullOrEmpty(text)) return false;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return false;
        _ = clipboard.SetTextAsync(text);
        return true;
    }

    private string SelectionText()
    {
        if (_selStart < 0 || _selEnd < 0 || Columns.Count == 0) return string.Empty;
        var start = Math.Max(0, Math.Min(_selStart, _selEnd));
        var end = Math.Min(Columns.Count - 1, Math.Max(_selStart, _selEnd));
        var parts = new List<string>(end - start + 1);
        for (var i = start; i <= end; i++)
        {
            var piece = _selectPinyin ? Columns[i].Pinyin : Columns[i].Text;
            if (!string.IsNullOrWhiteSpace(piece)) parts.Add(piece.Trim());
        }
        return _selectPinyin ? string.Join(" ", parts) : string.Concat(parts);
    }

    private (int Column, bool PinyinBand)? HitTestColumn(Point p)
    {
        for (var i = 0; i < Columns.Count; i++)
        {
            var c = Columns[i];
            var left = Math.Min(c.PinyinBounds.X, c.BaseBounds.X) - 1;
            var right = Math.Max(c.PinyinBounds.Right, c.BaseBounds.Right) + 1;
            if (p.X < left || p.X > right) continue;
            if (p.Y < c.PinyinBounds.Y - 2 || p.Y > c.BaseBounds.Bottom + 2) continue;
            return (i, p.Y < c.PinyinBounds.Bottom);
        }
        return null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return; // right button belongs to the turn
        var hit = HitTestColumn(e.GetPosition(this));
        if (hit is null) return; // beside the columns; let the turn handle it

        _pressPoint = e.GetPosition(this);
        _anchorColumn = hit.Value.Column;
        _selectPinyin = hit.Value.PinyinBand;
        _selStart = _selEnd = -1;
        _ = Focus();
        // Deliberately not handled: a stationary press is still a long-press for the turn sheet.
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_anchorColumn < 0) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _anchorColumn = -1;
            return;
        }

        var pos = e.GetPosition(this);
        if (!_selecting)
        {
            var dx = pos.X - _pressPoint.X;
            var dy = pos.Y - _pressPoint.Y;
            if (Math.Sqrt(dx * dx + dy * dy) < DragThreshold) return; // hand wobble, not a drag
            _selecting = true;
            _selStart = _selEnd = _anchorColumn;
            e.Pointer.Capture(this);
        }

        e.Handled = true;
        var hit = HitTestColumn(pos);
        if (hit is not null)
        {
            var end = Math.Clamp(hit.Value.Column, 0, Columns.Count - 1);
            if (end != _selEnd)
            {
                _selEnd = end;
                InvalidateVisual();
            }
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_selecting)
        {
            _selecting = false;
            _anchorColumn = -1;
            e.Pointer.Capture(null);
            e.Handled = true; // this release finished a selection drag
        }
        else
        {
            _anchorColumn = -1; // plain click; the turn's own handlers deal with it
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_selecting)
        {
            _selecting = false;
            _anchorColumn = -1;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;

        if (e.Key == Key.C && CopySelection()) e.Handled = true;
        else if (e.Key == Key.A && Columns.Count > 0)
        {
            _selectPinyin = false;
            _selStart = 0;
            _selEnd = Columns.Count - 1;
            InvalidateVisual();
            e.Handled = true;
        }
    }

    private void RenderSelection(DrawingContext context)
    {
        if (_selStart < 0 || _selEnd < 0 || Columns.Count == 0) return;
        var start = Math.Max(0, Math.Min(_selStart, _selEnd));
        var end = Math.Min(Columns.Count - 1, Math.Max(_selStart, _selEnd));
        for (var i = start; i <= end; i++)
        {
            var c = Columns[i];
            var x = Math.Min(c.PinyinBounds.X, c.BaseBounds.X) - 1;
            var width = Math.Max(c.PinyinBounds.Right, c.BaseBounds.Right) - x + 1;
            var rect = _selectPinyin
                ? new Rect(x, c.PinyinBounds.Y, width, c.PinyinBounds.Height)
                : new Rect(x, c.BaseBounds.Y, width, c.BaseBounds.Height);
            context.FillRectangle(SelectionHighlight, rect);
        }
    }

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

        var pieces = PinyinRuby.Rows(text, Pinyin, PerCharacterReading);
        ShowingRuby = PinyinRuby.Usable(pieces);
        _boxes.Clear();
        _plain = null;

        if (!ShowingRuby) return;

        var typeface = new Typeface(FontFamily);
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
        var typeface = new Typeface(FontFamily);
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
        if (columns.Count == 0)
        {
            _selStart = _selEnd = -1;
            _anchorColumn = -1;
        }
        else
        {
            if (_selStart >= 0) _selStart = Math.Min(_selStart, columns.Count - 1);
            if (_selEnd >= 0) _selEnd = Math.Min(_selEnd, columns.Count - 1);
        }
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
                new Typeface(FontFamily),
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
        if (!ShowingRuby)
        {
            _plain?.Draw(context, new Point(0, 0));
            return;
        }

        RenderSelection(context);
        var typeface = new Typeface(FontFamily);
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
