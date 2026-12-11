namespace UniversalTranslator.Core;

/// <summary>
/// How far behind the recogniser is, for the one number the UI needs to break a
/// silent failure.
///
/// Audio is captured whether or not the model keeps up, and a note is saved before
/// a word is transcribed, so a slow model costs time rather than content. What it
/// does cost is trust: the preview simply stops growing, and nothing on screen says
/// whether the pause is a quiet room or a model that is twenty seconds behind. That
/// is the failure the app is built to refuse — "I thought it was translating".
///
/// The measure is the age of the oldest finished utterance still waiting for a model
/// call: audio that is captured, has speech in it, and has no text yet. Anything
/// below <see cref="NoticeSeconds"/> is noise, not backlog — Whisper deliberately batches up to
/// fifteen seconds before it decodes, and the app must not call that "behind".
///
/// The age must keep counting while a model call stalls: the utterance being
/// transcribed stays the oldest waiting one until its call returns, so the notice
/// rises for exactly as long as the model is stuck instead of freezing at zero.
///
/// Port of <c>com.voicepad.app.data.Backlog</c>. The Windows app is hold-to-talk
/// (one clip at a time, no continuous/VAD backlog), so nothing in the app consumes
/// this yet — it exists for parity and for a future continuous-recording mode.
/// </summary>
public static class Backlog
{
    /// <summary>Waiting time that means the model is not keeping up, in seconds.</summary>
    public const int NoticeSeconds = 20;

    /// <summary>
    /// Seconds of finished speech waiting for a model call, or 0 while the
    /// recogniser is keeping up. <paramref name="oldestPendingStart"/> is the position
    /// (in samples) where the oldest waiting utterance begins, or null when nothing waits.
    /// </summary>
    public static int BehindSeconds(int audioEnd, int? oldestPendingStart, int sampleRate)
    {
        if (oldestPendingStart is null || sampleRate <= 0) return 0;
        var waiting = audioEnd - oldestPendingStart.Value;
        if (waiting <= 0) return 0;
        var seconds = waiting / sampleRate;
        return seconds < NoticeSeconds ? 0 : seconds;
    }

    /// <summary>
    /// The oldest position still waiting for a model call: the utterance a call
    /// is stalled on — it leaves the pending queue before the call and only
    /// comes back when the call returns, so without it the count would freeze
    /// at zero for exactly the stall it exists to show — or the head of any
    /// channel's pending queue, whichever is older. Null when nothing waits.
    /// </summary>
    public static int? OldestWaiting(int? inFlightStart, IReadOnlyList<int?> pendingHeads)
    {
        int? oldest = inFlightStart;
        foreach (var head in pendingHeads)
        {
            if (head is null) continue;
            if (oldest is null || head.Value < oldest.Value) oldest = head.Value;
        }

        return oldest;
    }
}
