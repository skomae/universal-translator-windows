using UniversalTranslator.Asr;
using UniversalTranslator.Audio;
using UniversalTranslator.Core;

namespace UniversalTranslator.Translation;

/// <summary>One finished transcript turn: what was said and what it means in the other language.</summary>
public sealed record TurnResult(
    string Source,
    string? Translation,
    string? Language,
    string Engine,
    string? Note = null,
    string? Target = null);

/// <summary>What the recogniser heard in one utterance, already cleaned by the transcript guard.</summary>
public sealed record Heard(string Text, string? Language);

/// <summary>A translation of one turn, or why there is none.</summary>
public sealed record Translated(string? Text, string? Target, string Engine, string? Note);

/// <summary>
/// Speech → text (SenseVoice) and text → translation (Bergamot), as two steps
/// so a turn that grows across utterances is transcribed piece by piece and
/// translated once it is whole. Synchronous on purpose: one worker thread runs
/// it, which also keeps the native engines single-threaded.
/// </summary>
public sealed class TranslationPipeline : IDisposable
{
    private readonly AppOptions _options;
    private SenseVoiceRecognizer? _recognizer;
    private BergamotTranslator? _translator;
    private bool _disposed;

    public TranslationPipeline(AppOptions options) => _options = options;

    /// <summary>Loads the speech model now, so the first utterance doesn't wait for it.</summary>
    public void Warm() => EnsureRecognizer();

    /// <summary>
    /// Transcribes one utterance. <paramref name="languageOverride"/> is the
    /// long-press "it was another language" path: keep the audio, take the
    /// reader's language instead of the model's tag.
    /// </summary>
    public Heard Transcribe(float[] samples, string? languageOverride = null)
    {
        var asr = EnsureRecognizer().Transcribe(samples);
        if (string.IsNullOrWhiteSpace(asr.Text)) return new Heard(string.Empty, asr.Language);

        // Judge the transcript against the audio it came from before anything else
        // reads it: a decoder loop or runaway tail is cut here so it is never
        // translated, spoken, or saved as words nobody said.
        var seconds = samples.Length / (double)MicStream.SampleRate;
        var text = TranscriptGuard.Clean(asr.Text, seconds).Trim();
        var language = languageOverride
            ?? LanguageTags.Decide(asr.Language, ScriptLanguageHint.Guess(text), text);
        return new Heard(text, language);
    }

    /// <summary>Which language a turn in <paramref name="language"/> is translated into, or null for none.</summary>
    public static string? TargetFor(string? language, ConversationSettings settings)
    {
        if (language is null) return null;
        var pair = settings.Pair;
        if (pair.From == "*")
        {
            return LanguageTags.IsEnglish(language) ? null : pair.To;
        }
        // Two-way pair: each side is translated into the other.
        if (language is "zh" or "yue") return pair.To;
        if (language == pair.To) return pair.From;
        return pair.To;
    }

    public Translated Translate(string text, string? language, ConversationSettings settings)
    {
        settings ??= ConversationSettings.Default;
        var target = TargetFor(language, settings);
        if (language is null) return new Translated(null, null, "SenseVoice", "Could not tell which language that was.");
        if (target is null || string.IsNullOrWhiteSpace(text)) return new Translated(null, null, "SenseVoice", null);

        var resolved = EngineResolver.ResolveEngine(language, target, settings.Engine, bergamotAvailable: true);
        if (resolved == TranslationEngine.MlKit)
            return new Translated(null, target, "SenseVoice", MlKitNote(settings, language, target));

        try
        {
            var translator = EnsureTranslator();
            var translation = LanguageTags.IsEnglish(language)
                ? translator.TranslateEnToZh(text).Trim()
                : translator.TranslateZhToEn(text).Trim();
            return new Translated(translation, target, "SenseVoice + Bergamot", null);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            return new Translated(null, target, "SenseVoice",
                $"bergamot_translator.dll unavailable ({ex.GetType().Name}). It downloads on first run, or copy it next to the app.");
        }
        catch (Exception ex)
        {
            return new Translated(null, target, "SenseVoice", "Translation failed: " + ex.Message);
        }
    }

    /// <summary>Both steps for one clip; kept for re-reading a stored turn.</summary>
    public TurnResult Process(float[] samples, ConversationSettings settings, string? languageOverride = null)
    {
        var heard = Transcribe(samples, languageOverride);
        if (heard.Text.Length == 0)
            return new TurnResult(string.Empty, null, heard.Language, "SenseVoice", "No speech detected in that clip.");
        var t = Translate(heard.Text, heard.Language, settings);
        return new TurnResult(heard.Text, t.Text, heard.Language, t.Engine, t.Note, t.Target);
    }

    private static string MlKitNote(ConversationSettings settings, string language, string target)
    {
        if (settings.Engine == TranslationEngine.MlKit)
            return "ML Kit is not available on Windows. Choose Auto or Bergamot in settings.";
        var from = LanguageTags.DisplayName(language);
        var to = LanguageTags.DisplayName(target);
        return $"No offline {from} to {to} engine yet (Bergamot covers Chinese and English).";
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
