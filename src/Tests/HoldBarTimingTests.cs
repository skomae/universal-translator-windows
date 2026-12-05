using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Tests;

/// <summary>The hold bar drains left to right, so the wait reads as a countdown.</summary>
public class HoldBarTimingTests
{
    [Fact]
    public void StartsFull()
    {
        Assert.Equal(1, HoldBarTiming.Fraction(startedAtMs: 1000, totalMs: 2000, nowMs: 1000));
    }

    [Fact]
    public void HalvesAtTheMidpointAndEmptiesAtTheEnd()
    {
        Assert.Equal(0.5, HoldBarTiming.Fraction(1000, 2000, 2000));
        Assert.Equal(0, HoldBarTiming.Fraction(1000, 2000, 3000));
    }

    [Fact]
    public void ClampsBeforeTheStartAndAfterTheEnd()
    {
        Assert.Equal(1, HoldBarTiming.Fraction(1000, 2000, 0));
        Assert.Equal(0, HoldBarTiming.Fraction(1000, 2000, 9000));
    }

    [Fact]
    public void AWholeSecondOfAHoldLeavesAFifthOfATwentySecondBar()
    {
        Assert.Equal(0.95, HoldBarTiming.Fraction(0, 20_000, 1_000), precision: 6);
    }

    [Fact]
    public void NoDurationMeansAnEmptyBar()
    {
        Assert.Equal(0, HoldBarTiming.Fraction(0, 0, 0));
        Assert.Equal(0, HoldBarTiming.Fraction(0, -5, 0));
    }

    [Fact]
    public void FinishesExactlyWhenTheDurationRunsOut()
    {
        Assert.False(HoldBarTiming.Finished(1000, 2000, 2999));
        Assert.True(HoldBarTiming.Finished(1000, 2000, 3000));
        Assert.True(HoldBarTiming.Finished(1000, 2000, 3001));
    }
}
