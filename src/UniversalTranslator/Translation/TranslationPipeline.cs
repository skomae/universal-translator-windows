using UniversalTranslator.Asr;
using UniversalTranslator.Audio;
using UniversalTranslator.Core;

namespace UniversalTranslator.Translation;

/// <summary>One finished transcript turn: what was said and what it means in the pair's other language.</summary>
public sealed record TurnResult(
    string Source,
    string? Translation,
    string? Language,
    string Engine,
    string? Note = null,
    string? TranslationLanguage = null);

/// <summary>
/// record → transcribe (SenseVoice) → translate (Bergamot) → turn.
/// Synchronous on purpose: the view model runs it on a worker thread.
/// The language pair and engine come from <see cref="ConversationSettings"/>;
/// a re-read can force the recognised language to redo one turn.
/// </summary>
public sealed class TranslationPipeline : IDisposable
{
    private readonly AppOptions _options;
    private SenseVoiceRecognizer? _recognizer;
    private BergamotTranslator? _translator;
    private bool _disposed;

    public TranslationPipeline(AppOptions options) => _options = options;

    public TurnResult Process(float[] samples) =>
        Process(samples, ConversationSettings.Default, languageOverride: null);

    /// <summary>
    /// <paramref name="languageOverride"/> is the long-press "it was another
    /// language" path: keep the audio, take the reader's language instead of the
    /// model's tag, and translate again.
    /// </summary>
    public TurnResult Process(
        float[] samples,
        ConversationSettings settings,
        string? languageOverride = null)
    {
        settings ??= ConversationSettings.Default;
        var asr = EnsureRecognizer().Transcribe(samples);
        if (string.IsNullOrWhiteSpace(asr.Text))
        {
            return new TurnResult(string.Empty, null, asr.Language, "SenseVoice", "No speech detected in that clip.");
        }

        // Judge the transcript against the audio it came from before anything else
        // reads it: a decoder loop or runaway tail is cut here so it is never
        // translated, spoken, or saved as words the user never said.
        var seconds = samples.Length / (double)MicRecorder.SampleRate;
        var text = TranscriptGuard.Clean(asr.Text, seconds);

        // The model's own tag wins when the binding surfaces one; otherwise the
        // script guess stands in for it (see ScriptLanguageHint). Han without kana
        // is treated as Chinese either way.
        var language = languageOverride
            ?? LanguageTags.Decide(asr.Language, ScriptLanguageHint.Guess(text), text);
        if (language is null)
        {
            return new TurnResult(text, null, null, "SenseVoice", "Could not determine the spoken language.");
        }

        // Where this turn should be translated, if anywhere. The Chinese-English
        // pair is two-way: English speech goes back to Chinese (with pinyin over
        // the result), Chinese speech goes to English.
        var destination = TranslationDirection.Destination(settings.Pair, language);
        if (destination is null)
        {
            return new TurnResult(text, null, language, "SenseVoice");
        }

        var resolved = EngineResolver.ResolveEngine(
            language, destination, settings.Engine, bergamotAvailable: true);
        if (resolved == TranslationEngine.MlKit)
        {
            return new TurnResult(text, null, language, "SenseVoice", MlKitNote(settings, language, destination));
        }

        var translator = EnsureTranslator();
        try
        {
            var translation = string.Equals(destination, "zh", StringComparison.Ordinal)
                ? translator.TranslateEnToZh(text).Trim()
                : translator.TranslateZhToEn(text).Trim();
            return new TurnResult(text, translation, language, "SenseVoice + Bergamot",
                TranslationLanguage: destination);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            return new TurnResult(text, null, language, "SenseVoice",
                $"bergamot_translator.dll unavailable ({ex.GetType().Name}). Build native/ and copy the DLL next to the app.");
        }
        catch (Exception ex)
        {
            return new TurnResult(text, null, language, "SenseVoice", "Translation failed: " + ex.Message);
        }
    }

    private static string MlKitNote(ConversationSettings settings, string language, string target)
    {
        if (settings.Engine == TranslationEngine.MlKit)
        {
            return "ML Kit is not available on Windows. Choose Auto or Bergamot in settings.";
        }

        var from = LanguageTags.DisplayName(language);
        var to = LanguageTags.DisplayName(target);
        return $"No offline {from} to {to} engine in this build (Bergamot covers Chinese and English only).";
    }

    private SenseVoiceRecognizer EnsureRecognizer() =>
        _recognizer ??= new SenseVoiceRecognizer(_options.AsrModelDir);

    private BergamotTranslator EnsureTranslator() =>
        _translator ??= new BergamotTranslator(_options.ZhEnConfig, _options.EnZhConfig);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _recognizer?.Dispose();
        _translator?.Dispose();
    }
}
