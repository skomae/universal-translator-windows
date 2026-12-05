namespace UniversalTranslator.Core;

/// <summary>
/// Where to cut a stretch of audio that holds two languages.
///
/// A clip cut in the wrong place has the tail of the old phrase and the head of the new one
/// heard as a single language. Re-listening to it split in two puts each half back into its
/// own language, and the cut does not have to be exact: a word on the wrong side is still
/// translated sensibly.
///
/// The guess comes from the two clips we already have — the switch is a couple of words into
/// the new clip's speaking rate — and it is corrected to the quietest moment near it, which
/// is usually the pause people take when they change language.
///
/// Port of <c>com.voicepad.app.conversation.LanguageCut</c>.
/// </summary>
public static class LanguageCut
{
    /// <summary>A cut at <see cref="Index"/> (samples into the buffer), and how quiet it was there.</summary>
    public sealed record Split(int Index, bool Quiet);

    /// <summary>
    /// The best place to cut <paramref name="samples"/> between languages, given
    /// <paramref name="estimate"/> (0..1, as a fraction of the buffer) and the sample rate.
    /// </summary>
    public static Split? Find(float[] samples, float estimate, int sampleRate = 16_000)
    {
        var frame = Math.Max(1, sampleRate / 100); // 10 ms
        if (samples.Length < frame * 6) return null;

        var frames = samples.Length / frame;
        var rms = new float[frames];
        for (var i = 0; i < frames; i++)
        {
            var sum = 0f;
            var from = i * frame;
            for (var j = from; j < from + frame; j++) sum += samples[j] * samples[j];
            rms[i] = MathF.Sqrt(sum / frame);
        }

        var sorted = (float[])rms.Clone();
        Array.Sort(sorted);
        var loud = MathF.Max(sorted[frames * 3 / 4], 1e-4f);
        var target = (int)(Math.Clamp(estimate, 0.15f, 0.85f) * frames);
        var window = Math.Max(2, sampleRate * 6 / 10 / frame);

        var best = -1;
        var bestScore = float.MaxValue;
        var start = Math.Max(1, target - window);
        var end = Math.Min(frames - 1, target + window);
        for (var i = start; i <= end; i++)
        {
            // A quiet frame close to the guess beats a quieter one far from it.
            var score = rms[i] / loud + (float)Math.Abs(i - target) / window * 0.35f;
            if (score < bestScore)
            {
                bestScore = score;
                best = i;
            }
        }

        if (best <= 0) return null;
        var quiet = rms[best] < loud * 0.35f;

        // Cut in the middle of the quiet stretch, so neither half loses its edge.
        var left = best;
        while (left > 1 && rms[left - 1] < loud * 0.5f) left--;
        var right = best;
        while (right < frames - 1 && rms[right + 1] < loud * 0.5f) right++;

        return new Split((left + right) / 2 * frame, quiet);
    }

    private const string Vowels = "aeiouyàáâäãåèéêëìíîïòóôöõøùúûüýÿæœаеёиоуыэюя";

    /// <summary>
    /// Rough syllable count, only ever used to guess how long a couple of words take:
    /// vowel groups for Latin and Cyrillic, one per character for scripts that write
    /// a syllable at a time.
    /// </summary>
    public static int Syllables(string text)
    {
        var count = 0;
        var inVowel = false;
        foreach (var ch in text)
        {
            if (ch is >= '\u4E00' and <= '\u9FFF' or >= '\u3040' and <= '\u30FF' or >= '\uAC00' and <= '\uD7AF')
            {
                count++;
                inVowel = false;
            }
            else if (char.IsLetter(ch) && Vowels.Contains(char.ToLowerInvariant(ch)))
            {
                if (!inVowel) count++;
                inVowel = true;
            }
            else
            {
                inVowel = false;
            }
        }

        return Math.Max(1, count);
    }
}

/// <summary>
/// Languages close enough that a model hearing one as its neighbour is a plausible confusion
/// rather than an error worth overriding. Port of <c>ConfusableLanguages</c>.
/// </summary>
public static class ConfusableLanguages
{
    private static readonly string[][] Families =
    {
        new[] { "es", "pt" },
        new[] { "sr", "hr", "bs" },
        new[] { "cs", "sk" },
        new[] { "ru", "uk", "be" },
        new[] { "da", "nb", "nn", "sv" },
        new[] { "id", "ms" },
        new[] { "hi", "ne", "mr" },
        new[] { "zh", "yue" },
    };

    /// <summary>True when <paramref name="a"/> and <paramref name="b"/> are two languages that are easy to mistake for each other.</summary>
    public static bool Siblings(string a, string b) =>
        a != b && Families.Any(group => group.Contains(a) && group.Contains(b));
}

/// <summary>
/// Picks the language an utterance was spoken in when the conversation has no fixed pair.
/// Port of the script half of <c>ConversationDetect</c> (the part <c>SwitchRecut</c> uses),
/// plus the full detector, since it is pure logic too.
/// </summary>
public static class ConversationDetect
{
    private const string Default = "en";

    /// <summary>The spoken language of <paramref name="text"/>, given the model tag, detector candidates and expected language.</summary>
    public static string Language(
        string? modelLanguage,
        IEnumerable<(string Code, float Confidence)> candidates,
        string text,
        string? expected)
    {
        // 1. The writing system: kana, Hangul, Han, Greek… can't be anything else.
        var script = ByScript(text);
        if (script != null) return script;

        // 2. What the speech model heard it as.
        var model = LanguageTags.FromModel(modelLanguage);
        if (model != null) return model;

        // 3. The text detector's most confident guess.
        string? bestCode = null;
        var bestConfidence = float.NegativeInfinity;
        foreach (var (code, confidence) in candidates)
        {
            var dash = code.IndexOf('-');
            var normalised = LanguageTags.FromModel(dash >= 0 ? code[..dash] : code);
            if (normalised != null && confidence > bestConfidence)
            {
                bestCode = normalised;
                bestConfidence = confidence;
            }
        }

        if (bestCode != null) return bestCode;

        // 4. What the other person is expected to speak, else English.
        return expected != null ? LanguageTags.FromModel(expected) ?? Default : Default;
    }

    /// <summary>The language the letters of <paramref name="text"/> must be, or null for Latin/unknown scripts.</summary>
    public static string? ByScript(string text)
    {
        var han = false;
        var kana = false;
        var hangul = false;
        var greek = false;
        var hebrew = false;
        var thai = false;
        foreach (var ch in text)
        {
            if (!char.IsLetter(ch)) continue;
            switch (UnicodeScripts.Of(ch))
            {
                case Script.Han: han = true; break;
                case Script.Hiragana:
                case Script.Katakana: kana = true; break;
                case Script.Hangul: hangul = true; break;
                case Script.Greek: greek = true; break;
                case Script.Hebrew: hebrew = true; break;
                case Script.Thai: thai = true; break;
            }
        }

        // Kana wins over Han: Japanese writes Chinese characters with them.
        if (kana) return "ja";
        if (hangul) return "ko";
        // Chinese characters without kana are Chinese (text detectors often say Japanese).
        if (han) return "zh";
        // Cyrillic, Arabic and Devanagari are shared by many languages: the model's own
        // tag is better than a guess here.
        if (greek) return "el";
        if (hebrew) return "he";
        if (thai) return "th";
        return null;
    }
}
