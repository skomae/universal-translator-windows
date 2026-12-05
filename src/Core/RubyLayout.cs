namespace UniversalTranslator.Core;

/// <summary>How wide and tall one ruby column is (pinyin above one piece of text).</summary>
public readonly record struct RubyColumnMetrics(double Width, double Height);

/// <summary>One laid-out line: a contiguous run of columns, plus their total size.</summary>
public readonly record struct RubyLine(int Start, int Count, double Width, double Height);

/// <summary>
/// Greedy line breaking for a row of ruby columns.
///
/// Ruby has no text-layout primitive, so the renderer has to break the row
/// itself. Columns are unbreakable (a syllable must stay over its character),
/// the gap between neighbours belongs to the line, and a column wider than the
/// whole line still gets a line of its own rather than being clipped or split.
/// Kept free of Avalonia types so the wrapping can be tested without a window.
/// </summary>
public static class RubyLayout
{
    public static IReadOnlyList<RubyLine> Flow(
        IReadOnlyList<RubyColumnMetrics> columns,
        double maxWidth,
        double gap)
    {
        if (columns.Count == 0) return Array.Empty<RubyLine>();

        var noWrap = double.IsInfinity(maxWidth) || double.IsNaN(maxWidth) || maxWidth <= 0;
        var lines = new List<RubyLine>();
        var start = 0;
        var width = 0.0;
        var height = 0.0;

        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var extra = i == start ? column.Width : gap + column.Width;
            if (!noWrap && i > start && width + extra > maxWidth)
            {
                lines.Add(new RubyLine(start, i - start, width, height));
                start = i;
                width = column.Width;
                height = column.Height;
                continue;
            }

            width += extra;
            height = Math.Max(height, column.Height);
        }

        lines.Add(new RubyLine(start, columns.Count - start, width, height));
        return lines;
    }
}
