using System.Text.RegularExpressions;

namespace UniversalTranslator.Core;

/// <summary>
/// Catches a transcript that ran away.
///
/// Asked for five seconds of audio, a model can return two hundred words: a decoder
/// loop ("all all all…", "some use of some use of…") that keeps emitting until a
/// token or time limit stops it. Nothing downstream checks the text against the audio,
/// so the loop is committed into a turn as words the user never said — translated,
/// read aloud, mirrored to the glasses and saved into the note — and the bogus word
/// count then also defeats any "no speech" check, which looks at length.
///
/// Two rules. Both are deliberately conservative, because dropping a real word is
/// worse than keeping a wrong one:
///
/// - **Rate**: keep only as many words as the fastest plausible speaker could have
///   produced in that much audio, and drop the tail. Fast talkers reach about five
///   words per second; six and a half leaves room for the model splitting one word
///   into two, plus a fixed margin so a short fast utterance is never touched.
/// - **Loop**: a phrase of four or more words repeated immediately after itself is
///   kept once. Shorter repeats are real speech ("no no no"), so they are left alone.
///
/// Text without spaces — Chinese — is never counted: there is no word count to judge
/// it by, and a wrong guess there would cut real characters. The rule runs on the
/// source transcript, before any romanisation: pinyin is an annotation layer added
/// afterwards, and judging it by word rate would be meaningless.
///
/// Pure managed logic, so the rules can be tested without a model.
/// Port of <c>com.voicepad.app.data.TranscriptGuard</c>.
/// </summary>
public static class TranscriptGuard
{
    /// <summary>Words per second of audio no human reaches; see the class comment.</summary>
    public const double MaxWordsPerSecond = 6.5;

    /// <summary>Slack on top of the rate, so ordinary speech is never cut.</summary>
    public const int WordMargin = 6;

    /// <summary>Shortest repeated phrase that is a loop rather than speech ("no no no").</summary>
    public const int MinRepeatedWords = 4;

    /// <summary>Longest repeated phrase the loop rule looks for.</summary>
    public const int MaxRepeatedWords = 12;

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    /// <summary>The most words <paramref name="seconds"/> of audio can plausibly hold.</summary>
    public static int MaxWords(double seconds) =>
        (int)(Math.Max(0.0, seconds) * MaxWordsPerSecond) + WordMargin;

    /// <summary>
    /// <paramref name="text"/> as it should be kept: loops collapsed, runaway tail cut, and
    /// anything else returned exactly as it arrived (including its own whitespace).
    ///
    /// Text without spaces — Chinese, Japanese — is left alone: there is no word
    /// count to judge it by, and a wrong guess there would cut real characters.
    /// </summary>
    public static string Clean(string text, double seconds)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;

        var words = new List<string>();
        foreach (var token in Whitespace.Split(text.Trim()))
        {
            if (token.Length > 0) words.Add(token);
        }

        if (words.Count < MinRepeatedWords) return text;

        var collapsed = CollapseLoops(words);
        var kept = collapsed.Count > MaxWords(seconds)
            ? collapsed.GetRange(0, MaxWords(seconds))
            : collapsed;
        if (kept.Count == words.Count) return text;
        return string.Join(" ", kept);
    }

    /// <summary>
    /// Drops a phrase that repeats itself back to back, keeping the first copy and
    /// whatever follows the last. Only matches of <see cref="MinRepeatedWords"/>–<see cref="MaxRepeatedWords"/>
    /// words directly after the same words, so ordinary text is untouched.
    /// </summary>
    private static List<string> CollapseLoops(List<string> words)
    {
        var output = new List<string>(words.Count);
        var i = 0;
        while (i < words.Count)
        {
            var max = Math.Min(MaxRepeatedWords, Math.Min(output.Count, words.Count - i));
            var dropped = 0;
            for (var n = max; n >= MinRepeatedWords; n--)
            {
                if (output.Count < n) continue;
                if (MatchesTail(output, words, i, n))
                {
                    i += n;
                    dropped = n;
                    break;
                }
            }

            if (dropped == 0)
            {
                output.Add(words[i]);
                i++;
            }
        }

        return output;
    }

    /// <summary>True when the last <paramref name="n"/> words of <paramref name="output"/> equal the <paramref name="n"/> words starting at <paramref name="i"/> in <paramref name="words"/>.</summary>
    private static bool MatchesTail(List<string> output, List<string> words, int i, int n)
    {
        for (var k = 0; k < n; k++)
        {
            if (!string.Equals(output[output.Count - n + k], words[i + k], StringComparison.Ordinal))
                return false;
        }

        return true;
    }
}
