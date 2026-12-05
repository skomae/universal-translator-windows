using System.Globalization;

namespace UniversalTranslator.Core;

/// <summary>
/// Language codes, names and script checks. Port of
/// <c>com.voicepad.app.transcription.LanguageTags</c>; pure logic, no Android.
/// </summary>
public static class LanguageTags
{
    /// <summary>Normalises what a speech model reports ("&lt;|zh|&gt;", "zh", "") to a code like "zh", or null.</summary>
    public static string? FromModel(string? raw)
    {
        var code = (raw ?? string.Empty).Trim();
        if (code.StartsWith("<|", StringComparison.Ordinal)) code = code[2..];
        if (code.EndsWith("|>", StringComparison.Ordinal)) code = code[..^2];
        code = code.ToLowerInvariant();
        return code.Length is >= 2 and <= 3 && code.All(char.IsLetter) && code != "und" && code != "nospeech"
            ? code
            : null;
    }

    public static bool IsEnglish(string? code) => code == "en";

    /// <summary>Human name, e.g. "Mandarin Chinese", "French", "Cantonese".</summary>
    public static string DisplayName(string code) => code switch
    {
        "zh" => "Mandarin Chinese",
        "yue" => "Cantonese",
        _ => LookupDisplayName(code),
    };

    private static string LookupDisplayName(string code)
    {
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.NeutralCultures))
        {
            if (string.Equals(culture.Name, code, StringComparison.OrdinalIgnoreCase)
                || string.Equals(culture.TwoLetterISOLanguageName, code, StringComparison.OrdinalIgnoreCase))
            {
                return string.IsNullOrWhiteSpace(culture.EnglishName) ? code : culture.EnglishName;
            }
        }

        try
        {
            var culture = CultureInfo.GetCultureInfo(code);
            if (!string.IsNullOrWhiteSpace(culture.EnglishName)) return culture.EnglishName;
        }
        catch (CultureNotFoundException)
        {
            // Kotlin's Locale.forLanguageTag falls back to an undefined locale, whose
            // display name is blank, and the code is returned instead.
        }

        return code;
    }

    public static bool ContainsHan(string text) => text.Any(UnicodeScripts.IsHan);

    public static bool ContainsKana(string text) => text.Any(UnicodeScripts.IsKana);

    /// <summary>True when the text is written in an East Asian script (Han, kana or hangul).</summary>
    public static bool IsEastAsianScript(string text) =>
        text.Any(c => UnicodeScripts.Of(c) is Script.Han or Script.Hiragana or Script.Katakana or Script.Hangul);

    /// <summary>
    /// True when katakana outnumbers hiragana and kanji combined. SenseVoice
    /// writes foreign audio it mishears as Japanese in katakana, while real
    /// Japanese always carries hiragana, so this flags the suspicious case.
    /// </summary>
    public static bool KatakanaDominant(string text)
    {
        var kata = 0;
        var hira = 0;
        var kanji = 0;
        foreach (var c in text)
        {
            switch (UnicodeScripts.Of(c))
            {
                case Script.Katakana: kata++; break;
                case Script.Hiragana: hira++; break;
                case Script.Han: kanji++; break;
            }
        }

        return kata > 0 && kata > hira + kanji;
    }

    /// <summary>True when the text has letters outside the Latin alphabet (so romanisation helps).</summary>
    public static bool HasNonLatinLetters(string text) =>
        text.Any(c => char.IsLetter(c) && UnicodeScripts.Of(c) != Script.Latin);

    /// <summary>
    /// Picks the spoken language. The speech model's own tag wins when it gave
    /// one; otherwise the text-based guess. Chinese characters without any
    /// Japanese kana are treated as Chinese, since text detectors often confuse
    /// short Chinese with Japanese.
    /// </summary>
    public static string? Decide(string? modelLanguage, string? textGuess, string text)
    {
        var model = FromModel(modelLanguage);
        var dash = textGuess?.IndexOf('-') ?? -1;
        var guess = FromModel(dash >= 0 ? textGuess![..dash] : textGuess);
        var chosen = model ?? guess;
        if (ContainsHan(text) && !ContainsKana(text) && chosen != "yue") return "zh";
        return chosen;
    }
}
