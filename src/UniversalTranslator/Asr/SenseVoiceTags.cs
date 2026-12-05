using UniversalTranslator.Core;

namespace UniversalTranslator.Asr;

/// <summary>
/// Splits the SenseVoice output. The model prefixes (or, on some builds,
/// suffixed) its sentence with bookkeeping tags such as
/// <c>&lt;|zh|&gt;&lt;|NEUTRAL|&gt;&lt;|Speech|&gt;&lt;|woitn|&gt;</c>; only the
/// text belongs in the transcript and only the language tag is useful to us.
/// </summary>
public static class SenseVoiceTags
{
    private static readonly HashSet<string> KnownLanguages = new(StringComparer.OrdinalIgnoreCase)
    {
        "zh", "en", "ja", "ko", "yue",
    };

    public static (string Text, string? Language) Split(string? raw)
    {
        var text = (raw ?? string.Empty).Trim();
        string? language = null;

        // Peel any run of leading <|tag|> groups.
        while (text.StartsWith("<|", StringComparison.Ordinal))
        {
            var end = text.IndexOf("|>", 2, StringComparison.Ordinal);
            if (end < 0) break;
            language ??= AsLanguage(text[2..end]);
            text = text[(end + 2)..].TrimStart();
        }

        // Strip anything that survives inline (older builds emitted tags mid-text).
        text = RemoveTags(text);
        return (text.Trim(), language);
    }

    /// <summary>Only the five SenseVoice languages count; <c>NEUTRAL</c>/<c>BGM</c> do not.</summary>
    private static string? AsLanguage(string tag)
    {
        var code = LanguageTags.FromModel(tag);
        return code is not null && KnownLanguages.Contains(code) ? code : null;
    }

    private static string RemoveTags(string text)
    {
        var start = text.IndexOf("<|", StringComparison.Ordinal);
        if (start < 0) return text;

        var builder = new System.Text.StringBuilder(text.Length);
        var index = 0;
        while (start >= 0)
        {
            builder.Append(text, index, start - index);
            var end = text.IndexOf("|>", start + 2, StringComparison.Ordinal);
            if (end < 0) return builder.Append(text, start, text.Length - start).ToString();
            index = end + 2;
            start = text.IndexOf("<|", index, StringComparison.Ordinal);
        }
        return builder.Append(text, index, text.Length - index).ToString();
    }
}
