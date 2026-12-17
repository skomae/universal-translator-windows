using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Tests;

/// <summary>
/// The always-listening segmenter turns peak levels into line boundaries:
/// noise never starts a line, speech does, a pause ends it, and a clip that
/// never pauses is cut. Blips too short to be worth transcribing are dropped.
/// </summary>
public class UtteranceSegmenterTests
{
    [Fact]
    public void QuietNoiseNeverStartsALine()
    {
        var segmenter = new UtteranceSegmenter();
        for (var i = 0; i < 50; i++)
            Assert.Equal(UtteranceSegmenter.Event.None, segmenter.Feed(0.001f));
        Assert.False(segmenter.IsSpeaking);
        Assert.False(segmenter.WorthProcessing);
    }

    [Fact]
    public void ASingleLoudTickDoesNotStartALine()
    {
        var segmenter = new UtteranceSegmenter();
        Assert.Equal(UtteranceSegmenter.Event.None, segmenter.Feed(0.5f));
        Assert.False(segmenter.IsSpeaking);
    }

    [Fact]
    public void SustainedSpeechStartsALine()
    {
        var segmenter = new UtteranceSegmenter();
        segmenter.Feed(0.5f);
        Assert.Equal(UtteranceSegmenter.Event.UtteranceStart, segmenter.Feed(0.5f));
        Assert.True(segmenter.IsSpeaking);
    }

    [Fact]
    public void APauseEndsTheLine()
    {
        var segmenter = new UtteranceSegmenter();
        segmenter.Feed(0.5f);
        segmenter.Feed(0.5f); // line started
        for (var i = 0; i < UtteranceSegmenter.SilenceEndTicks - 1; i++)
            Assert.Equal(UtteranceSegmenter.Event.None, segmenter.Feed(0.0f));
        Assert.Equal(UtteranceSegmenter.Event.UtteranceEnd, segmenter.Feed(0.0f));
        Assert.False(segmenter.IsSpeaking);
    }

    [Fact]
    public void ASpeechBlipIsNotWorthProcessing()
    {
        var segmenter = new UtteranceSegmenter();
        segmenter.Feed(0.5f);
        segmenter.Feed(0.5f); // started on two ticks
        for (var i = 0; i < UtteranceSegmenter.SilenceEndTicks; i++)
            segmenter.Feed(0.0f);
        Assert.False(segmenter.WorthProcessing);
    }

    [Fact]
    public void ALoudLineIsWorthProcessing()
    {
        var segmenter = new UtteranceSegmenter();
        for (var i = 0; i < UtteranceSegmenter.MinSpeechTicks; i++)
            segmenter.Feed(0.5f);
        Assert.True(segmenter.WorthProcessing);
    }

    [Fact]
    public void ANeverPausingLineIsCutAtMaxLength()
    {
        var segmenter = new UtteranceSegmenter();
        for (var i = 0; i < UtteranceSegmenter.MaxSpeechTicks - 1; i++)
            segmenter.Feed(0.5f);
        Assert.Equal(UtteranceSegmenter.Event.MaxLength, segmenter.Feed(0.5f));
    }

    [Fact]
    public void ResetForgetsTheLine()
    {
        var segmenter = new UtteranceSegmenter();
        for (var i = 0; i < UtteranceSegmenter.MinSpeechTicks; i++)
            segmenter.Feed(0.5f);
        segmenter.ResetUtterance();
        Assert.Equal(0, segmenter.TotalSpeechTicks);
        Assert.False(segmenter.IsSpeaking);
        Assert.False(segmenter.WorthProcessing);
    }
}