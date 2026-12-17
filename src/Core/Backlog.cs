namespace UniversalTranslator.Core;

/// <summary>
/// How far behind the recogniser is — the one number that tells a quiet room from a
/// stalled model.
///
/// Audio is captured whether or not the model keeps up, and a line is finished before
/// a word is transcribed, so a slow model costs time rather than content. What it does
/// cost is trust: the preview simply stops growing, and nothing on screen says whether
/// the pause is a quiet room or a model that is twenty seconds behind.
///
/// The measure is the age of the oldest finished utterance still waiting for a model
/// call: audio that is captured, has speech in it, and has no text yet. Anything below
/// <see cref="NoticeSeconds"/> is noise, not backlog — Whisper deliberately batches up
/// to fifteen seconds before it decodes, and the app must not call that "behind".
///
/// The age must keep counting while a model call stalls: the utterance being
/// transcribed stays the oldest waiting one until its call returns, so the notice rises
/// for exactly as long as the model is stuck instead of freezing at zero.
///
/// The shared rule measures from where the oldest waiting utterance *ended* — how long
/// it has been waiting — not from where it began, which would inflate the backlog by
/// the utterance's own length. Positions are sample counts at the capture rate.
///
/// The Windows app is hold-to-talk plus discrete always-on clips (the microphone is
/// stopped while a clip is processed), so nothing in the app consumes this yet — it
/// exists for parity with the shared core and for a future continuous-recording mode.
/// Port of the backlog family from <c>voicepad-core/core/src/split_timing.rs</c>
/// (behind_seconds, oldest_waiting, settled_up_to). The should_split / plan_pass half
/// of that module needs continuous capture and a final pass, neither of which this
/// build has.
/// </summary>
public static class Backlog
{
    /// <summary>Waiting time that means the model is not keeping up, in seconds.</summary>
    public const long NoticeSeconds = 20;

    /// <summary>
    /// Seconds of finished speech waiting for a model call, or 0 while the recogniser
    /// is keeping up. <paramref name="oldestWaitingEnd"/> is the position (in samples)
    /// where the oldest waiting utterance ended, or null when nothing waits.
    /// </summary>
    public static long BehindSeconds(
        long recordedUpTo,
        long? oldestWaitingEnd,
        int sampleRate,
        long noticeSeconds = NoticeSeconds)
    {
        if (oldestWaitingEnd is null || sampleRate <= 0) return 0;
        if (recordedUpTo <= oldestWaitingEnd.Value) return 0;
        var seconds = (recordedUpTo - oldestWaitingEnd.Value) / sampleRate;
        return seconds < noticeSeconds ? 0 : seconds;
    }

    /// <summary>
    /// Where the oldest speech still waiting for a model call ended, counting a call in
    /// flight as waiting: while a call runs, the utterance it is inside has left the
    /// pending queue, and a stalled call is exactly what this number exists to show.
    /// Null when nothing waits.
    /// </summary>
    public static long? OldestWaiting(long? inFlightEnd, IEnumerable<long> pendingEnds)
    {
        long? oldest = inFlightEnd;
        foreach (var end in pendingEnds)
        {
            if (oldest is null || end < oldest.Value) oldest = end;
        }

        return oldest;
    }

    /// <summary>
    /// The position up to which nothing is left to transcribe.
    ///
    /// Quiet needs no text, so it counts as done: otherwise ten quiet minutes look like
    /// a model ten minutes behind. The detector also confirms speech a moment after it
    /// starts, so the last two seconds are not counted as settled.
    /// </summary>
    public static long SettledUpTo(long committedUpTo, long detectedUpTo, bool idle, int sampleRate)
    {
        if (!idle || sampleRate <= 0) return committedUpTo;
        return Math.Max(committedUpTo, detectedUpTo - 2L * sampleRate);
    }
}