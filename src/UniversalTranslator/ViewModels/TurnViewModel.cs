using System.ComponentModel;
using System.Runtime.CompilerServices;
using UniversalTranslator.Asr;
using UniversalTranslator.Core;
using UniversalTranslator.Translation;

namespace UniversalTranslator.ViewModels;

/// <summary>
/// One row in the transcript: the source line with its pinyin ruby, the
/// translation, and a small meta line. Source and translation can change in
/// place when the long-press sheet re-reads the turn in another language.
/// </summary>
public sealed class TurnViewModel : INotifyPropertyChanged
{
    private string _source;
    private string _translation;
    private string _meta;
    private string? _language;
    private string? _translationLanguage;

    public TurnViewModel(TurnResult turn, float[]? samples = null)
    {
        _source = Clean(turn.Source);
        _translation = turn.Translation ?? string.Empty;
        _meta = MetaFor(turn);
        _language = turn.Language;
        _translationLanguage = turn.TranslationLanguage;
        Samples = samples;
    }

    /// <summary>The audio, kept so the long-press sheet can re-read this turn.</summary>
    public float[]? Samples { get; }

    public string Source
    {
        get => _source;
        private set => SetField(ref _source, value);
    }

    public string Translation
    {
        get => _translation;
        private set
        {
            if (!SetField(ref _translation, value)) return;
            OnPropertyChanged(nameof(HasTranslation));
        }
    }

    public bool HasTranslation => !string.IsNullOrWhiteSpace(Translation);

    public string Meta
    {
        get => _meta;
        private set => SetField(ref _meta, value);
    }

    public string? Language
    {
        get => _language;
        private set
        {
            if (!SetField(ref _language, value)) return;
            OnPropertyChanged(nameof(HeardLabel));
            OnPropertyChanged(nameof(Reading));
            OnPropertyChanged(nameof(SourceHasRuby));
            OnPropertyChanged(nameof(SourceNoRuby));
        }
    }

    /// <summary>Language of the translation, when there is one (drives its ruby).</summary>
    public string? TranslationLanguage
    {
        get => _translationLanguage;
        private set
        {
            if (!SetField(ref _translationLanguage, value)) return;
            OnPropertyChanged(nameof(TranslationReading));
            OnPropertyChanged(nameof(TranslationHasRuby));
            OnPropertyChanged(nameof(TranslationNoRuby));
        }
    }

    /// <summary>Language as the reader sees it in the long-press sheet.</summary>
    public string HeardLabel => Language is null ? "Unknown" : LanguageTags.DisplayName(Language);

    /// <summary>
    /// Per-character pinyin for the ruby, only for Chinese. Other languages
    /// keep their own script without a Latin guide above it.
    /// </summary>
    public Func<string, string?>? Reading =>
        Language is "zh" ? PinyinCatalog.Reading : null;

    /// <summary>Pinyin for the translation's ruby, when the translation is Chinese.</summary>
    public Func<string, string?>? TranslationReading =>
        TranslationLanguage is "zh" ? PinyinCatalog.Reading : null;

    /// <summary>The source line is Chinese: render it as ruby (and make it selectable).</summary>
    public bool SourceHasRuby => Language is "zh";

    /// <summary>The source line is not Chinese: render it as plain selectable text.</summary>
    public bool SourceNoRuby => Language is not "zh";

    /// <summary>The translation is Chinese: render it as ruby.</summary>
    public bool TranslationHasRuby => HasTranslation && TranslationLanguage is "zh";

    /// <summary>The translation exists but is not Chinese: plain selectable text.</summary>
    public bool TranslationNoRuby => HasTranslation && TranslationLanguage is not "zh";

    public void Update(TurnResult turn)
    {
        Source = Clean(turn.Source);
        Translation = turn.Translation ?? string.Empty;
        Meta = MetaFor(turn);
        Language = turn.Language;
        TranslationLanguage = turn.TranslationLanguage;
    }

    private static string Clean(string source) =>
        string.IsNullOrWhiteSpace(source) ? "(silence)" : source;

    private static string MetaFor(TurnResult turn)
    {
        var language = turn.Language is null ? "Unknown" : LanguageTags.DisplayName(turn.Language);
        return turn.Note is null
            ? $"{language} - {turn.Engine}"
            : $"{language} - {turn.Engine} - {turn.Note}";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged(string? name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
