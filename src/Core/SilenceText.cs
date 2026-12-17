namespace UniversalTranslator.Core;

/// <summary>
/// What the model says when it heard nothing.
///
/// Asked to transcribe silence, a speech model does not return nothing: it returns
/// ".", "。 。 。", "Yeah." or "Thank you." — the things Parakeet and Whisper emit for
/// noise, measured on real recordings. A segment that is only those must not be
/// appended to the conversation.
///
/// Three answers, because the call sites ask different questions:
///
/// - <see cref="IsSubstantive"/> — one model answer: words, or noise? The second
///   opinion on a "no speech" turn.
/// - <see cref="IsOnlyFillers"/> — a whole line's text: nothing but the model's
///   answers to noise? The gate that keeps a line out of the conversation.
/// - <see cref="IsSpeechSegment"/> — audio the level watcher already flagged: looser
///   than <see cref="IsSubstantive"/>, so "Hi." and "No." stay.
///
/// Pure managed logic; the fixtures in the voicepad-core repo pin every case.
/// Port of <c>voicepad-core/core/src/silence_text.rs</c>.
/// </summary>
public static class SilenceText
{
    /// <summary>
    /// Trimmed from both ends of a piece before the filler lookup, and the split points
    /// for a whole line. The apostrophe is deliberately absent: it is part of a word
    /// ("let's"), not a separator.
    /// </summary>
    private static readonly char[] Punctuation =
    {
        '.', ',', '!', '?', ';', ':', '…', '，', '。', '！', '？', '、',
    };

    /// <summary>
    /// What the model says when there is nothing to hear. The Android and splort lists
    /// plus the extras the Mac heard from Parakeet as whole notes ("Mm-hmm.", "Mm.",
    /// "Huh."): the longer list wins because it was measured.
    /// </summary>
    private static readonly string[] Fillers =
    {
        "yeah", "yes", "thank you", "thanks", "okay", "ok", "bye", "you", "your",
        "hmm", "uh", "um", "oh", "ah", "mm-hmm", "mm hmm", "mhm", "mm", "hm",
        "uh-huh", "uh huh", "huh", "啊", "嗯", "哎", "哦", "呃",
    };

    /// <summary>The filler list itself, sorted and lower case, so a debug screen can show it.</summary>
    public static IReadOnlyList<string> FillersList
    {
        get
        {
            var sorted = Fillers.ToArray();
            Array.Sort(sorted, StringComparer.Ordinal);
            return sorted;
        }
    }

    /// <summary>
    /// Whether <paramref name="text"/> is one of the model's answers to silence, as a
    /// whole. Trims whitespace and punctuation from both ends, lowercases, and asks the
    /// list. Internal spaces are kept as written ("mm hmm" is an entry, "mm  hmm" is not).
    /// </summary>
    private static bool IsFiller(string text)
    {
        var trimmed = text.Trim().ToLowerInvariant();
        var cleaned = trimmed.Trim(Punctuation);
        return Array.IndexOf(Fillers, cleaned) >= 0;
    }

    /// <summary>
    /// One model answer: is it words, or what the model says when it heard nothing?
    ///
    /// At least two letters, and three unless there is Hanzi among them: two Hanzi carry
    /// a word ("你好"), two Latin letters usually do not ("ok"). Then it must not be a
    /// filler, and not a line made only of fillers ("Thank you. Yeah."). Letters are
    /// counted with <see cref="char.IsLetter"/> (Latin, kana and Hangul); Hanzi
    /// (U+4E00–U+9FFF) are counted separately.
    /// </summary>
    public static bool IsSubstantive(string text)
    {
        text ??= string.Empty;
        var letters = 0;
        var hanzi = 0;
        foreach (var c in text)
        {
            if (char.IsLetter(c)) letters++;
            if (IsHanzi(c)) hanzi++;
        }

        if (letters < 2 || (letters < 3 && hanzi == 0)) return false;
        return !IsFiller(text) && !IsOnlyFillers(text);
    }

    /// <summary>
    /// A whole line's text: nothing but the model's answers to noise? True when it holds
    /// no letters at all (".", "-"), or when every piece between the punctuation above is
    /// a filler however many there are ("Thank you.", "Yeah. Yeah.", "Mm-hmm, okay.").
    /// Unlike <see cref="IsSubstantive"/> it keeps short real words: "No." and "Hi." are
    /// not only fillers, because this decides whether an always-on line is kept.
    /// </summary>
    public static bool IsOnlyFillers(string text)
    {
        text ??= string.Empty;
        var trimmed = text.Trim();
        if (!trimmed.Any(char.IsLetter)) return true;

        return trimmed
            .ToLowerInvariant()
            .Split(Punctuation)
            .Select(p => p.Trim())
            .Where(p => p.Length > 0)
            .All(p => Array.IndexOf(Fillers, p) >= 0);
    }

    /// <summary>
    /// A level-watcher-flagged segment committed into the conversation: worth appending?
    ///
    /// Looser than <see cref="IsSubstantive"/>: a segment is audio the watcher already
    /// called speech, so a short real word ("Hi.", "Go.", "No.", "I") stays, while the
    /// model's exact answers to silence (".", "Yeah.", "Thank you.", "Mm-hmm.") are dropped.
    /// </summary>
    public static bool IsSpeechSegment(string text)
    {
        text ??= string.Empty;
        var trimmed = text.Trim();
        if (trimmed.Length == 0 || !trimmed.Any(char.IsLetter)) return false;
        return !IsFiller(trimmed);
    }

    /// <summary>U+4E00–U+9FFF only, as every existing copy counts it: kana and Hangul are letters.</summary>
    private static bool IsHanzi(char c) => c is >= '\u4E00' and <= '\u9FFF';
}