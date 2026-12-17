using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>
/// The backlog rules under the shared measurement: the age counts from where the oldest
/// waiting utterance ENDED — how long it has been waiting — not from where it began,
/// which would inflate the backlog by the utterance's own length. Supersedes the 1:1
/// port of data/BacklogTest.kt, which measured from the start.
/// </summary>
public class BacklogTests
{
    private const int Rate = 16_000;

    private static long S(long seconds) => seconds * Rate;

    [Fact]
    public void NothingWaitingIsNotBehind()
    {
        Assert.Equal(0L, Backlog.BehindSeconds(S(60), oldestWaitingEnd: null, sampleRate: Rate));
    }

    [Fact]
    public void AWhisperBatchIsNotBehind()
    {
        // Whisper deliberately waits for fifteen seconds before it decodes: an
        // utterance that ended 15 s ago is not backlog.
        Assert.Equal(0L, Backlog.BehindSeconds(S(30), oldestWaitingEnd: S(15), sampleRate: Rate));
    }

    [Fact]
    public void AStalledRecogniserReportsHowFarBehindItIs()
    {
        // The oldest waiting utterance ended at 0 and nothing has come back for 34 s.
        Assert.Equal(34L, Backlog.BehindSeconds(S(34), oldestWaitingEnd: 0, sampleRate: Rate));
    }

    [Fact]
    public void TheNoticeStartsAtTheThreshold()
    {
        Assert.Equal(Backlog.NoticeSeconds,
            Backlog.BehindSeconds(S(25), oldestWaitingEnd: S(25 - Backlog.NoticeSeconds), sampleRate: Rate));
    }

    [Fact]
    public void ANegotiableNoticeThreshold()
    {
        // Below the default 20 s, but over a custom 3 s notice: still backlog.
        Assert.Equal(5L, Backlog.BehindSeconds(S(30), oldestWaitingEnd: S(25), sampleRate: Rate, noticeSeconds: 3));
    }

    [Fact]
    public void ARecordingThatHasNotPassedTheWaitIsNotBehind()
    {
        Assert.Equal(0L, Backlog.BehindSeconds(S(10), oldestWaitingEnd: S(20), sampleRate: Rate));
    }

    [Fact]
    public void NoSampleRateMeansNothingToReport()
    {
        Assert.Equal(0L, Backlog.BehindSeconds(S(60), oldestWaitingEnd: 0, sampleRate: 0));
    }

    [Fact]
    public void ExtremePositionsDoNotOverflow()
    {
        // Positions come from a device across an FFI boundary in the shared core; the
        // Windows port keeps the same no-panic promise.
        Assert.Equal(0L, Backlog.BehindSeconds(long.MinValue, long.MaxValue, sampleRate: 1));
    }

    [Fact]
    public void TheOldestOfTheWaitingUtterancesIsTheOneThatCounts()
    {
        // Two channels: the older end decides, the newer one is irrelevant.
        Assert.Equal(S(10), Backlog.OldestWaiting(null, new List<long> { S(30), S(10), S(50) }));
    }

    [Fact]
    public void TheUtteranceACallIsStalledOnStaysTheOldestWaitingOne()
    {
        // #109's rule: the span leaves the pending queue before the model call, so
        // without the in-flight position the count would freeze at zero for exactly
        // the stall the notice exists to show.
        Assert.Equal(S(5), Backlog.OldestWaiting(S(5), new List<long> { S(40) }));
        // ...and the age keeps rising while the call is stuck:
        var oldest = Backlog.OldestWaiting(S(5), new List<long>());
        Assert.Equal(25L, Backlog.BehindSeconds(S(30), oldest, sampleRate: Rate));
        Assert.Equal(45L, Backlog.BehindSeconds(S(50), oldest, sampleRate: Rate));
    }

    [Fact]
    public void NothingInFlightAndNothingPendingMeansNothingWaits()
    {
        Assert.Null(Backlog.OldestWaiting(null, new List<long>()));
    }

    [Fact]
    public void TenQuietMinutesAreSettled()
    {
        // Quiet needs no text: ten quiet minutes are not "a model ten minutes behind".
        Assert.Equal(698_000L, Backlog.SettledUpTo(100_000, 700_000, idle: true, sampleRate: 1_000));
    }

    [Fact]
    public void BusyOrBadRateKeepsWhatIsCommitted()
    {
        Assert.Equal(100L, Backlog.SettledUpTo(100, 999, idle: false, sampleRate: Rate));
        Assert.Equal(100L, Backlog.SettledUpTo(100, 999, idle: true, sampleRate: 0));
    }

    [Fact]
    public void CommittedBeyondDetectionWins()
    {
        Assert.Equal(S(30), Backlog.SettledUpTo(S(30), S(10), idle: true, sampleRate: Rate));
    }
}