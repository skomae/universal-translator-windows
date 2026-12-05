namespace UniversalTranslator.Core;

/// <summary>
/// Cuts two clips that met at a language switch back into two phrases.
///
/// One clip ends with the first words of the new language heard as the old one. Joining the
/// pair and listening again in halves puts each side back into its own language. The cut is
/// guessed from a couple of syllables at the new language's pace, then moved to the quietest
/// moment nearby — people usually pause when they change language.
///
/// Each half keeps the language its own transcription reports when that language is a close
/// neighbour of the one asked for (Spanish/Portuguese, Serbian/Croatian, Czech/Slovak…):
/// the model hearing Portuguese where Spanish was expected is information, not noise.
///
/// Port of <c>com.voicepad.app.conversation.SwitchRecut</c>. The transcription callback is a
/// plain delegate so this stays pure logic.
/// </summary>
public sealed class SwitchRecut
{
    /// <summary>What one half was heard as: its text, and the language the model itself named.</summary>
    public sealed record Hearing(string Text, string? Language = null);

    /// <summary>The two phrases, their languages, and where the cut landed.</summary>
    public sealed record SplitResult(
        string LeftText,
        string RightText,
        string LeftLanguage,
        string RightLanguage,
        int Cut,
        bool Quiet);

    private readonly Func<float[], string?, Hearing?> _transcribe;

    public SwitchRecut(Func<float[], string?, Hearing?> transcribe) => _transcribe = transcribe;

    /// <summary>
    /// <paramref name="union"/> is the two clips joined; <paramref name="join"/> is where they
    /// met, in samples. <paramref name="syllables"/> and <paramref name="newDurationSeconds"/>
    /// describe the second clip: its speaking pace sets how long the absorbed words are.
    /// </summary>
    public SplitResult? Split(
        float[] union,
        int join,
        string previousLanguage,
        string newLanguage,
        int syllables,
        float newDurationSeconds,
        int sampleRate = 16_000)
    {
        if (union.Length < sampleRate / 2 || join <= 0 || join >= union.Length) return null;

        var unionSeconds = union.Length / (float)sampleRate;
        var pace = newDurationSeconds / Math.Max(1, syllables);
        var absorbed = Math.Clamp(pace * 4, 0.3f, 1.4f);
        var estimate = (join / (float)sampleRate - absorbed) / unionSeconds;

        var cut = LanguageCut.Find(union, estimate, sampleRate);
        if (cut == null) return null;
        if (cut.Index <= 0 || cut.Index >= union.Length) return null;

        var left = _transcribe(union[..cut.Index], previousLanguage);
        if (left == null) return null;
        var right = _transcribe(union[cut.Index..], newLanguage);
        if (right == null) return null;

        var leftText = left.Text.Trim();
        var rightText = right.Text.Trim();
        if (leftText.Length == 0 || rightText.Length == 0) return null;

        var leftLanguage = Settle(previousLanguage, left.Language);
        var rightLanguage = Settle(newLanguage, right.Language);
        if (!Fits(leftText, leftLanguage) || !Fits(rightText, rightLanguage)) return null;

        return new SplitResult(leftText, rightText, leftLanguage, rightLanguage, cut.Index, cut.Quiet);
    }

    /// <summary>Keep the language asked for, unless the model named a close neighbour instead.</summary>
    private static string Settle(string requested, string? heard)
    {
        if (heard == null || heard == requested) return requested;
        return ConfusableLanguages.Siblings(requested, heard) ? heard : requested;
    }

    /// <summary>The text is allowed to be script-less (numbers, names); a wrong script is not.</summary>
    private static bool Fits(string text, string language)
    {
        var script = ConversationDetect.ByScript(text);
        return script == null || script == language;
    }
}
