using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Tests;

/// <summary>
/// Ruby wrapping is done in the control, but the line breaking is pure so it can
/// be checked here: columns are unbreakable, gaps count against the line, and a
/// column wider than the line still gets a line of its own.
/// </summary>
public class RubyLayoutTests
{
    private static readonly IReadOnlyList<RubyColumnMetrics> FiveWide =
        Enumerable.Repeat(new RubyColumnMetrics(20, 30), 5).ToArray();

    [Fact]
    public void WideLinesKeepEveryColumnOnOneLine()
    {
        var lines = RubyLayout.Flow(FiveWide, 1000, gap: 2);

        var line = Assert.Single(lines);
        Assert.Equal(0, line.Start);
        Assert.Equal(5, line.Count);
        Assert.Equal(20 * 5 + 2 * 4, line.Width);
        Assert.Equal(30, line.Height);
    }

    [Fact]
    public void NarrowLinesWrapAndGapsBelongToTheLine()
    {
        // 20 + 2 + 20 + 2 + 20 = 64 fits in 70; a fourth column would need 86.
        var lines = RubyLayout.Flow(FiveWide, 70, gap: 2);

        Assert.Equal(2, lines.Count);
        Assert.Equal(new RubyLine(0, 3, 64, 30), lines[0]);
        Assert.Equal(new RubyLine(3, 2, 42, 30), lines[1]);
    }

    [Fact]
    public void AColumnWiderThanTheLineGetsItsOwnLineInsteadOfBeingSplit()
    {
        var columns = new[]
        {
            new RubyColumnMetrics(20, 30),
            new RubyColumnMetrics(200, 30),
            new RubyColumnMetrics(20, 30),
        };

        var lines = RubyLayout.Flow(columns, 50, gap: 2);

        Assert.Equal(3, lines.Count);
        Assert.All(lines, line => Assert.Equal(1, line.Count));
        Assert.Equal(200, lines[1].Width);
    }

    [Fact]
    public void InfiniteWidthNeverWraps()
    {
        var lines = RubyLayout.Flow(FiveWide, double.PositiveInfinity, gap: 2);
        Assert.Single(lines);
    }

    [Fact]
    public void LineHeightIsTheTallestColumnOnIt()
    {
        var columns = new[]
        {
            new RubyColumnMetrics(10, 20),
            new RubyColumnMetrics(10, 44),
            new RubyColumnMetrics(10, 20),
        };

        var lines = RubyLayout.Flow(columns, 1000, gap: 0);

        Assert.Equal(44, Assert.Single(lines).Height);
    }

    [Fact]
    public void NoColumnsMeansNoLines()
    {
        Assert.Empty(RubyLayout.Flow(Array.Empty<RubyColumnMetrics>(), 100, gap: 2));
    }
}
