using System.ComponentModel;
using System.Runtime.CompilerServices;
using UniversalTranslator.Asr;
using UniversalTranslator.Core;
using UniversalTranslator.Translation;

namespace UniversalTranslator.ViewModels;

/// <summary>
/// One turn on screen: what was said, its translation, and its state (live,
/// held for a thinking pause, translating). Turns grow in place while the
/// speaker carries on, as on Android.
/// </summary>
public sealed class TurnViewModel : INotifyPropertyChanged
{
    private string _source = string.Empty;
    private string _translation = string.Empty;
    private string? _note;
    private string _engine = "SenseVoice";
    private string? _language;
    private string? _target;
    private bool _isLive;
    private bool _isHeld;
    private bool _isTranslating;
    private bool _isSelected;
    private bool _isPinned;
    private double _holdRemaining;

    public TurnViewModel(long id, int session)
    {
        Id = id;
        Session = session;
    }

    /// <summary>Builds a finished turn (re-read results, history view).</summary>
    public TurnViewModel(TurnResult turn, float[]? samples = null) : this(0, 0)
    {
        Samples = samples;
        Update(turn);
    }

    public long Id { get; }

    /// <summary>Which listening session (saved conversation) it belongs to.</summary>
    public int Session { get; }

    /// <summary>The saved conversation's id, once known.</summary>
    public string? ConversationId { get; set; }

    /// <summary>Position in its session, in samples, for merging and saving.</summary>
    public long Start { get; set; }

    public long End { get; set; }

    /// <summary>The audio, kept for "it was another language" while the app is open.</summary>
    public float[]? Samples { get; set; }

    /// <summary>When the hold began (ms tick), while held.</summary>
    public long HeldSince { get; set; }

    /// <summary>Bumped on every text change, so a translation that comes back stale is dropped.</summary>
    public int Revision { get; private set; }

    public string Source
    {
        get => _source;
        set
        {
            if (!SetField(ref _source, value ?? string.Empty)) return;
            Revision++;
            Changed(nameof(EnglishSide), nameof(ChineseSide), nameof(OtherSide), nameof(Headline), nameof(Subline), nameof(HasSubline));
        }
    }

    public string Translation
    {
        get => _translation;
        set
        {
            if (!SetField(ref _translation, value ?? string.Empty)) return;
            Changed(nameof(HasTranslation), nameof(EnglishSide), nameof(ChineseSide), nameof(OtherSide), nameof(Headline), nameof(Subline), nameof(HasSubline));
        }
    }

    public bool HasTranslation => !string.IsNullOrWhiteSpace(Translation);

    public string? Language
    {
        get => _language;
        set
        {
            if (!SetField(ref _language, value)) return;
            Changed(nameof(HeardLabel), nameof(Reading), nameof(SourceReading), nameof(SublineReading), nameof(Meta),
                nameof(EnglishSide), nameof(ChineseSide), nameof(OtherSide), nameof(OtherReading), nameof(Headline), nameof(Subline), nameof(HasSubline), nameof(HeadlineReading));
        }
    }

    /// <summary>The language <see cref="Translation"/> is in.</summary>
    public string? Target
    {
        get => _target;
        set
        {
            if (!SetField(ref _target, value)) return;
            Changed(nameof(TranslationReading), nameof(EnglishSide), nameof(ChineseSide), nameof(OtherSide), nameof(OtherReading), nameof(Headline), nameof(Subline), nameof(HeadlineReading), nameof(SublineReading));
        }
    }

    public string? Note
    {
        get => _note;
        set { if (SetField(ref _note, value)) Changed(nameof(Meta)); }
    }

    public string Engine
    {
        get => _engine;
        set { if (SetField(ref _engine, value)) Changed(nameof(Meta)); }
    }

    /// <summary>Speech still in progress: the text may change.</summary>
    public bool IsLive
    {
        get => _isLive;
        set { if (SetField(ref _isLive, value)) Changed(nameof(Meta), nameof(Suffix), nameof(Opacity)); }
    }

    /// <summary>Held open for a thinking pause: sounds unfinished, not translated yet.</summary>
    public bool IsHeld
    {
        get => _isHeld;
        set { if (SetField(ref _isHeld, value)) Changed(nameof(Meta), nameof(Suffix)); }
    }

    public bool IsTranslating
    {
        get => _isTranslating;
        set { if (SetField(ref _isTranslating, value)) Changed(nameof(Meta), nameof(Suffix)); }
    }

    /// <summary>1 → 0 while held: drawn as the draining bar under the turn.</summary>
    public double HoldRemaining
    {
        get => _holdRemaining;
        set => SetField(ref _holdRemaining, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    public bool IsPinned
    {
        get => _isPinned;
        set { if (SetField(ref _isPinned, value)) Changed(nameof(PinGlyph)); }
    }

    public string PinGlyph => IsPinned ? "★" : "☆";

    public double Opacity => IsLive ? 0.75 : 1.0;

    // ---- what each layout shows ----------------------------------------------------

    /// <summary>The English side: the original when spoken in English, else the English translation.</summary>
    public string? EnglishSide =>
        Language == "en" ? Source : Target == "en" && HasTranslation ? Translation : null;

    /// <summary>The Chinese side: the original when spoken in Chinese, else a Chinese translation.</summary>
    public string? ChineseSide =>
        Language is "zh" or "yue" ? Source : Target is "zh" or "yue" && HasTranslation ? Translation : null;

    /// <summary>The non-English side (whatever language), for the left/top half.</summary>
    public string? OtherSide => Language != "en" ? Source : HasTranslation ? Translation : null;

    public Func<string, string?>? OtherReading => Language != "en" ? SourceReading : TranslationReading;

    /// <summary>Subtitles: the line to read big — English when there is any, else the original.</summary>
    public string Headline => HeadlineIsSource ? Source : Translation;

    private bool HeadlineIsSource => Language == "en" || !HasTranslation;

    public Func<string, string?>? HeadlineReading => HeadlineIsSource ? SourceReading : TranslationReading;

    /// <summary>Subtitles: the other side, small underneath.</summary>
    public string Subline => HeadlineIsSource ? Translation : Source;

    public Func<string, string?>? SublineReading => HeadlineIsSource ? TranslationReading : SourceReading;

    public bool HasSubline => !string.IsNullOrWhiteSpace(Subline);

    /// <summary>Language as the reader sees it in the long-press sheet.</summary>
    public string HeardLabel => Language is null ? "Unknown" : LanguageTags.DisplayName(Language);

    /// <summary>Per-character pinyin for Chinese text; other languages keep their own script.</summary>
    public Func<string, string?>? SourceReading => Language is "zh" ? PinyinCatalog.Reading : null;

    public Func<string, string?>? TranslationReading => Target is "zh" ? PinyinCatalog.Reading : null;

    /// <summary>Kept for the existing bindings.</summary>
    public Func<string, string?>? Reading => SourceReading;

    public string Suffix =>
        IsLive ? " · speaking…" : IsHeld ? " · thinking…" : IsTranslating ? " · translating…" : string.Empty;

    public string Meta
    {
        get
        {
            var language = Language is null ? "Unknown" : LanguageTags.DisplayName(Language);
            var text = Note is null ? $"{language} · {Engine}" : $"{language} · {Engine} · {Note}";
            return text + Suffix;
        }
    }

    public void Update(TurnResult turn)
    {
        Source = string.IsNullOrWhiteSpace(turn.Source) ? "(silence)" : turn.Source;
        Translation = turn.Translation ?? string.Empty;
        Language = turn.Language;
        Target = turn.Target;
        Engine = turn.Engine;
        Note = turn.Note;
    }

    public CopyFormats.Line ToCopyLine() => new(Source, Language, HasTranslation ? Translation : null, Target);

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void Changed(params string[] names)
    {
        foreach (var n in names) OnPropertyChanged(n);
    }

    private void OnPropertyChanged(string? name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
