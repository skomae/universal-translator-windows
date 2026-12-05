using UniversalTranslator.Asr;
using UniversalTranslator.Core;

namespace UniversalTranslator.Translation;

/// <summary>One finished transcript turn: what was said and what it means in English.</summary>
public sealed record TurnResult(
    string Source,
    string? Translation,
    string? Language,
    string Engine,
    string? Note = null);

/// <summary>
/// record → transcribe (SenseVoice) → translate to English (Bergamot) → turn.
/// Synchronous on purpose: the view model runs it on a worker thread.
/// </summary>
public sealed class TranslationPipeline : IDisposable
{
    private readonly AppOptions _options;
    private SenseVoiceRecognizer? _recognizer;
    private BergamotTranslator? _translator;
    private bool _disposed;

    public TranslationPipeline(AppOptions options) => _options = options;

    public TurnResult Process(float[] samples)
    {
        var asr = EnsureRecognizer().Transcribe(samples);
        if (string.IsNullOrWhiteSpace(asr.Text))
        {
            return new TurnResult(string.Empty, null, asr.Language, "SenseVoice", "No speech detected in that clip.");
        }

        // The model's own tag wins when the binding surfaces one; otherwise the
        // script guess stands in for it (see ScriptLanguageHint). Han without kana
        // is treated as Chinese either way.
        var language = LanguageTags.Decide(asr.Language, ScriptLanguageHint.Guess(asr.Text), asr.Text);
        if (language is null)
        {
            return new TurnResult(asr.Text, null, null, "SenseVoice", "Could not determine the spoken language.");
        }

        if (LanguageTags.IsEnglish(language))
        {
            return new TurnResult(asr.Text, null, language, "SenseVoice");
        }

        // Bergamot only carries zh↔en; yue is normalised to zh inside the resolver.
        if (EngineResolver.ResolveEngine(language, "en", TranslationEngine.Auto, bergamotAvailable: true)
            != TranslationEngine.Auto)
        {
            var name = LanguageTags.DisplayName(language);
            return new TurnResult(asr.Text, null, language, "SenseVoice",
                $"No offline {name} → English engine in M2 (Bergamot covers zh↔en only).");
        }

        var translator = EnsureTranslator();
        try
        {
            var translation = translator.TranslateZhToEn(asr.Text).Trim();
            return new TurnResult(asr.Text, translation, language, "SenseVoice + Bergamot");
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            return new TurnResult(asr.Text, null, language, "SenseVoice",
                $"bergamot_translator.dll unavailable ({ex.GetType().Name}). Build native/ and copy the DLL next to the app.");
        }
        catch (Exception ex)
        {
            return new TurnResult(asr.Text, null, language, "SenseVoice", "Translation failed: " + ex.Message);
        }
    }

    private SenseVoiceRecognizer EnsureRecognizer() =>
        _recognizer ??= new SenseVoiceRecognizer(_options.AsrModelDir);

    private BergamotTranslator EnsureTranslator() =>
        _translator ??= new BergamotTranslator(_options.ZhEnConfig);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _recognizer?.Dispose();
        _translator?.Dispose();
    }
}
