namespace UniversalTranslator.Core;

/// <summary>
/// When new speech continues the turn before it, when a turn sounds
/// unfinished, and how two pieces of text join. Port of the pure parts of
/// <c>com.voicepad.app.conversation.Turns</c>.
/// </summary>
public static class Turns
{
    /// <summary>Speech after a pause shorter than this continues the same turn.</summary>
    public const double MaxGapSeconds = 2.0;

    /// <summary>Beyond this, a new turn starts anyway, so the newest words stay near the bottom.</summary>
    public const int MaxTurnChars = 240;

    /// <summary>What a turn needs to know about the turn before it.</summary>
    public readonly record struct Previous(int Session, string Language, string Text, long End);

    /// <summary>
    /// Whether new speech in <paramref name="language"/> starting at sample
    /// <paramref name="start"/> continues <paramref name="previous"/>.
    /// <paramref name="maxGapSeconds"/> is longer for a turn held open for a thinking pause.
    /// </summary>
    public static bool Continues(
        Previous? previous, int session, string language, long start, int sampleRate,
        double maxGapSeconds = MaxGapSeconds)
    {
        if (previous is not { } p) return false;
        return p.Session == session
            && p.Language == language
            && start - p.End <= maxGapSeconds * sampleRate
            && p.Text.Length < MaxTurnChars;
    }

    private const string SentenceEnd = ".?!。？！";
    private const string Closers = "\"'”’」』）)";

    /// <summary>Words a sentence rarely ends on: the speaker is probably looking for what comes next.</summary>
    private static readonly HashSet<string> TrailingOff = new(StringComparer.Ordinal)
    {
        "and", "but", "or", "so", "because", "um", "uh", "er", "like", "the", "a", "an", "to", "of", "with", "that", "if", "when",
        "y", "o", "pero", "porque", "que", "de", "et", "ou", "mais", "parce", "und", "oder", "aber", "weil",
    };

    private static readonly string[] TrailingOffCjk =
    {
        "然后", "就是", "那个", "这个", "因为", "所以", "但是", "而且", "还有", "嗯", "呃", "えっと", "あの", "그리고", "그래서",
    };

    /// <summary>
    /// Whether <paramref name="text"/> sounds like its speaker isn't done: no
    /// sentence-ending punctuation, an ellipsis, or a last word that leads
    /// somewhere ("and", "because", 然后). Such a turn is held open for a
    /// thinking pause instead of being translated as a fragment.
    /// </summary>
    public static bool LooksUnfinished(string text)
    {
        var t = text.Trim().TrimEnd(Closers.ToCharArray());
        if (t.Length == 0) return false;
        if (t.EndsWith("...", StringComparison.Ordinal) || t.EndsWith('…') || t.EndsWith("。。", StringComparison.Ordinal)) return true;
        if (!SentenceEnd.Contains(t[^1]))
        {
            // A short reply without punctuation ("ok", "好的") is complete; a longer run of words isn't.
            var han = t.Count(IsCjk);
            return han > 0 ? han >= 5 : t.Split(' ').Count(w => !string.IsNullOrWhiteSpace(w)) >= 3;
        }

        var body = t.TrimEnd().TrimEnd(SentenceEnd.ToCharArray()).TrimEnd();
        while (body.Length > 0 && (SentenceEnd.Contains(body[^1]) || char.IsWhiteSpace(body[^1]))) body = body[..^1];
        if (TrailingOffCjk.Any(w => body.EndsWith(w, StringComparison.Ordinal))) return true;
        // A lone "So." or "And." is a complete (if short) answer only when it's all there is.
        var words = body.Split(new[] { ' ', ',', '，', '、' }, StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 1 && TrailingOff.Contains(words[^1].ToLowerInvariant());
    }

    /// <summary>Joins two pieces of text: with a space, except between Chinese or Japanese characters.</summary>
    public static string Join(string a, string b)
    {
        if (a.Length == 0) return b;
        if (b.Length == 0) return a;
        return IsCjk(a[^1]) || IsCjk(b[0]) ? a + b : a + " " + b;
    }

    private static bool IsCjk(char c) =>
        UnicodeScripts.IsHan(c) || UnicodeScripts.IsKana(c) || "，。？！：；、「」".Contains(c);
}

/// <summary>
/// When a listening session has run long enough to end and begin another, so
/// the audio held in memory can't grow without bound. Port of
/// <c>com.voicepad.app.conversation.SessionCut</c>.
/// </summary>
public static class SessionCut
{
    /// <summary>A break in speech this long ends the session (and begins another).</summary>
    public const int IdleSeconds = 45;

    /// <summary>... but only once the session has run this long, so short chats stay one session.</summary>
    public const int MinSessionSeconds = 5 * 60;

    /// <summary>Audio held in memory for one session; past this a cut happens even mid-sentence.</summary>
    public const int MaxBufferedSeconds = 10 * 60;

    public static bool ShouldCut(
        double quietSeconds, double sessionSeconds, double bufferedSeconds, bool busy, bool hasSpeech)
    {
        if (bufferedSeconds >= MaxBufferedSeconds) return true;
        if (busy || !hasSpeech) return false;
        return quietSeconds >= IdleSeconds && sessionSeconds >= MinSessionSeconds;
    }
}

/// <summary>
/// Thinking pause: how long an unfinished turn is held open before it is
/// translated anyway. Android offers Off / 3 / 5 / 8 s, default 5.
/// </summary>
public static class ThinkingPause
{
    public static IReadOnlyList<int> Choices { get; } = new[] { 0, 3, 5, 8 };

    public const int DefaultSeconds = 5;

    /// <summary>1 when the hold starts, 0 when it runs out.</summary>
    public static double Remaining(long heldSinceMs, int seconds, long nowMs)
    {
        if (seconds <= 0) return 0;
        var left = 1.0 - (nowMs - heldSinceMs) / (seconds * 1000.0);
        return Math.Clamp(left, 0, 1);
    }

    /// <summary>
    /// The gap that still continues a held turn: the pause itself, so a speaker
    /// who comes back inside it carries on the same turn.
    /// </summary>
    public static double MaxGapSeconds(bool held, int seconds) =>
        held ? Math.Max(Turns.MaxGapSeconds, seconds) : Turns.MaxGapSeconds;
}
