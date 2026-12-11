using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>1:1 port of <c>data/BacklogTest.kt</c>.</summary>
public class BacklogTests
{
    private const int Rate = 16_000;

    private static int S(int n) => n * Rate;

    [Fact]
    public void NothingWaitingIsNotBehind()
    {
        Assert.Equal(0, Backlog.BehindSeconds(S(60), oldestPendingStart: null, sampleRate: Rate));
    }

    [Fact]
    public void AWhisperBatchIsNotBehind()
    {
        // Whisper deliberately waits for fifteen seconds before it decodes.
        Assert.Equal(0, Backlog.BehindSeconds(S(30), oldestPendingStart: S(15), sampleRate: Rate));
    }

    [Fact]
    public void AStalledRecogniserReportsHowFarBehindItIs()
    {
        Assert.Equal(34, Backlog.BehindSeconds(S(34), oldestPendingStart: 0, sampleRate: Rate));
    }

    [Fact]
    public void TheNoticeStartsAtTheThreshold()
    {
        Assert.Equal(Backlog.NoticeSeconds, Backlog.BehindSeconds(S(25), oldestPendingStart: S(25 - Backlog.NoticeSeconds), sampleRate: Rate));
    }

    [Fact]
    public void AnEndBeforeTheUtteranceStartedIsNotBehind()
    {
        Assert.Equal(0, Backlog.BehindSeconds(S(10), oldestPendingStart: S(20), sampleRate: Rate));
    }

    [Fact]
    public void NoSampleRateMeansNothingToReport()
    {
        Assert.Equal(0, Backlog.BehindSeconds(S(60), oldestPendingStart: 0, sampleRate: 0));
    }

    [Fact]
    public void TheOldestOfTheWaitingUtterancesIsTheOneThatCounts()
    {
        // Two channels: the older head decides, the newer one is irrelevant.
        Assert.Equal(S(10), Backlog.OldestWaiting(inFlightStart: null, pendingHeads: new List<int?> { S(30), S(10), S(50) }));
    }

    [Fact]
    public void TheUtteranceACallIsStalledOnStaysTheOldestWaitingOne()
    {
        // #109's rule: the span leaves the pending queue before the model call,
        // so without the in-flight position the count would freeze at zero for
        // exactly the stall the notice exists to show.
        Assert.Equal(S(5), Backlog.OldestWaiting(inFlightStart: S(5), pendingHeads: new List<int?> { S(40) }));
        // ...and the age keeps rising while the call is stuck:
        var oldest = Backlog.OldestWaiting(inFlightStart: S(5), pendingHeads: new List<int?>());
        Assert.Equal(25, Backlog.BehindSeconds(S(30), oldest, sampleRate: Rate));
        Assert.Equal(45, Backlog.BehindSeconds(S(50), oldest, sampleRate: Rate));
    }

    [Fact]
    public void NothingInFlightAndNothingPendingMeansNothingWaits()
    {
        Assert.Null(Backlog.OldestWaiting(inFlightStart: null, pendingHeads: new List<int?> { null, null }));
        Assert.Null(Backlog.OldestWaiting(inFlightStart: null, pendingHeads: new List<int?>()));
    }
}
