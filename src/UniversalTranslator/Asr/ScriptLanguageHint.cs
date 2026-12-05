using UniversalTranslator.Core;

namespace UniversalTranslator.Asr;

/// <summary>
/// SenseVoice knows the spoken language, but sherpa-onnx 2.0.3 pulls the
/// <c>&lt;|zh|&gt;</c> tag out of the text into a result field the .NET binding
/// does not expose, so the app has to guess. The spoken languages the model
/// covers each have a distinct script, so the guess is script-based — and it is
/// exactly the "textGuess" argument <see cref="LanguageTags.Decide"/> already takes.
/// </summary>
public static class ScriptLanguageHint
{
    public static string? Guess(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var kana = false;
        var han = false;
        var hangul = false;
        var latin = false;
        foreach (var c in text)
        {
            switch (UnicodeScripts.Of(c))
            {
                case Script.Katakana:
                case Script.Hiragana:
                    kana = true;
                    break;
                case Script.Han:
                    han = true;
                    break;
                case Script.Hangul:
                    hangul = true;
                    break;
                case Script.Latin:
                    latin = true;
                    break;
            }
        }

        if (hangul) return "ko";
        if (kana) return "ja"; // kana beats Han: Japanese mixes kanji into every sentence
        if (han) return "zh";
        return latin ? "en" : null;
    }
}
