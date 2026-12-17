namespace UniversalTranslator.Core;

/// <summary>
/// Decides which language a transcript should be translated into, or null when
/// it is already in the language the reader wants. The Chinese-English pair is
/// two-way: Chinese goes to English, and English goes back to Chinese with
/// pinyin over the result. Pure logic so tests can drive it without audio.
/// </summary>
public static class TranslationDirection
{
    /// <summary>
    /// The language to translate <paramref name="language"/> into for this pair,
    /// or null when no translation is wanted.
    /// </summary>
    public static string? Destination(LanguagePair pair, string language)
    {
        var target = pair.To;

        // Two-way pair (Chinese-English): the pair's own two languages translate
        // into each other, in whichever direction the speech came from.
        if (pair.OfflineTwoWay && string.Equals(language, pair.From, StringComparison.Ordinal))
            return target;
        if (pair.OfflineTwoWay && string.Equals(language, target, StringComparison.Ordinal))
            return pair.From;

        // One-way pair: anything that is not already the target translates into it.
        if (!string.Equals(language, target, StringComparison.Ordinal)
            && !(LanguageTags.IsEnglish(language) && LanguageTags.IsEnglish(target)))
            return target;

        return null;
    }
}