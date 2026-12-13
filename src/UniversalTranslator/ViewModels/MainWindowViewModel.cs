using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Threading;
using UniversalTranslator.Asr;
using UniversalTranslator.Audio;
using UniversalTranslator.Core;
using UniversalTranslator.Core.History;
using UniversalTranslator.Listening;
using UniversalTranslator.Storage;
using UniversalTranslator.Translation;

namespace UniversalTranslator.ViewModels;

/// <summary>
/// Drives the conversation window, the Windows side of Android's
/// <c>ConversationController</c>: listens hands-free, folds utterances into
/// turns (<see cref="Turns"/>), holds unfinished ones for a thinking pause,
/// translates each finished turn, saves every listening session to history,
/// and answers copy, pin, re-read and layout commands.
/// </summary>
public sealed class MainWindowViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly AppOptions _options;
    private readonly AppSettingsStore? _store;
    private readonly HistoryStore? _history;
    private readonly Action<Action> _post;
    private readonly LanguageOption[] _sheetLanguages = LanguageOption.All.ToArray();

    private ListeningEngine? _engine;
    private readonly IAudioSource? _source;
    private UserSettings _settings;
    private string _status;
    private bool _isListening;
    private bool _isSpeaking;
    private double _level;
    private double _behind;
    private bool _disposed;
    private bool _assetsReady;
    private long _nextTurnId = 1;
    private TurnViewModel? _live;
    private int _session;
    private string? _conversationId;
    private long _conversationStartedAt;
    private TurnViewModel? _anchor;

    private TurnViewModel? _sheetTurn;
    private bool _isSheetOpen;
    private LanguageOption? _selectedSheetLanguage;
    private CancellationTokenSource? _downloadCts;

    public MainWindowViewModel(
        AppOptions options,
        UserSettings? settings = null,
        AppSettingsStore? store = null,
        HistoryStore? history = null,
        Action<Action>? post = null,
        IAudioSource? source = null)
    {
        _source = source;
        _options = options;
        _store = store;
        _history = history;
        _post = post ?? (a => Dispatcher.UIThread.Post(a));
        _settings = (settings ?? UserSettings.FirstRun).Normalized();
        _status = MissingModelHint() ?? "Ready.";
        SheetLanguages = _sheetLanguages;

        _assetsReady = !AssetDownloader.IsMissing(_options.ModelsRoot, checkDll: OperatingSystem.IsWindows());
        if (!_assetsReady) _ = DownloadAssetsAsync(_options.ModelsRoot);

        if (_history is not null)
        {
            // Retention runs at launch, before anything new is recorded.
            try { _history.ApplyRetention(_settings.RetentionHours, activeId: null); } catch { /* never block startup */ }
        }
    }

    /// <summary>Called once the window is up: opening the app is listening (Android's first promise).</summary>
    public void OnShown()
    {
        if (Settings.Onboarded && Settings.ListensOnOpen && _assetsReady) StartListening();
    }

    public ObservableCollection<TurnViewModel> Turns { get; } = new();

    public string Status
    {
        get => _status;
        private set => SetField(ref _status, value);
    }

    // ---- listening -------------------------------------------------------------------

    public bool IsListening
    {
        get => _isListening;
        private set
        {
            if (!SetField(ref _isListening, value)) return;
            Changed(nameof(MicLabel), nameof(MicGlyph), nameof(EmptyHint));
        }
    }

    public bool IsSpeaking
    {
        get => _isSpeaking;
        private set => SetField(ref _isSpeaking, value);
    }

    /// <summary>0..1, for the level ring round the microphone.</summary>
    public double Level
    {
        get => _level;
        private set { if (SetField(ref _level, value)) Changed(nameof(MicScale)); }
    }

    /// <summary>The ring round the microphone grows with the voice.</summary>
    public double MicScale => 1 + Level * 0.35;

    public string MicGlyph => IsListening ? "🎙" : "⏸";

    public string MicLabel => IsListening ? "Listening — click or press Space to pause" : "Paused — click or press Space to listen";

    public string EmptyHint => IsListening ? "Listening. Just talk." : "Paused. Press Space or click the microphone to listen.";

    public bool IsEmpty => Turns.Count == 0;

    public void ToggleListening()
    {
        if (IsListening) PauseListening();
        else StartListening();
    }

    public void StartListening()
    {
        if (_disposed || IsListening) return;
        if (!_assetsReady)
        {
            Status = "The models are still downloading; listening starts when they're ready.";
            return;
        }
        var engine = EnsureEngine();
        engine.Start(Settings.MicrophoneId);
        IsListening = engine.IsListening;
        if (IsListening) Status = $"Listening with {engine.DeviceName ?? "the default microphone"}.";
    }

    public void PauseListening()
    {
        if (!IsListening) return;
        _engine?.Pause();
        IsListening = false;
        IsSpeaking = false;
        Level = 0;
        FinishLive();
        Status = "Paused.";
    }

    private ListeningEngine EnsureEngine()
    {
        if (_engine is not null) return _engine;
        var engine = new ListeningEngine(_options, _history, _source);
        engine.Level += l => _post(() => Level = Level * 0.5 + l * 0.5);
        engine.Speaking += s => _post(() => IsSpeaking = s);
        engine.Partial += (session, heard) => _post(() => OnPartial(session, heard));
        engine.Utterance += u => _post(() => OnUtterance(u));
        engine.SessionStarted += (session, id, at) => _post(() => OnSessionStarted(session, id, at));
        engine.SessionEnded += (session, id, seconds, audio) => _post(() => OnSessionEnded(session, id, seconds, audio));
        engine.Problem += message => _post(() => Status = message);
        return _engine = engine;
    }

    /// <summary>The view's 100 ms timer: drains held turns and refreshes "behind".</summary>
    public void Tick()
    {
        var now = Environment.TickCount64;
        foreach (var turn in Turns.Where(t => t.IsHeld).ToList())
        {
            var left = ThinkingPause.Remaining(turn.HeldSince, Settings.ThinkingPause, now);
            turn.HoldRemaining = left;
            if (left <= 0) Release(turn);
        }

        var behind = _engine?.BehindSeconds ?? 0;
        if (Math.Abs(behind - _behind) > 0.5)
        {
            _behind = behind;
            Changed(nameof(BehindLabel));
        }
    }

    public string BehindLabel => _behind >= 3 ? $"Listening · {Math.Round(_behind)} s behind" : string.Empty;

    // ---- turns -----------------------------------------------------------------------

    private void OnSessionStarted(int session, string id, long startedAt)
    {
        _session = session;
        _conversationId = id;
        _conversationStartedAt = startedAt;
    }

    private void OnSessionEnded(int session, string id, double seconds, string? audio)
    {
        foreach (var t in Turns.Where(t => t.Session == session && t.IsHeld).ToList()) Release(t);
        if (_history is null) return;
        var turns = Turns.Where(t => t.Session == session && !t.IsLive).ToList();
        if (turns.Count == 0 && _history.Get(id) is null)
        {
            // Nothing said: no empty conversation, and no recording of a quiet room.
            try { File.Delete(_history.AudioPath(id)); } catch { /* best effort */ }
            return;
        }
        SaveConversation(session, id, seconds, audio);
    }

    private void OnPartial(int session, Heard heard)
    {
        if (!IsListening || session != _session) return;
        if (_live is null)
        {
            _live = new TurnViewModel(_nextTurnId++, session) { IsLive = true, Language = heard.Language };
            _live.Source = heard.Text;
            Turns.Add(_live);
            Changed(nameof(IsEmpty));
        }
        _live.Language = heard.Language;
        _live.Source = heard.Text;
    }

    private void FinishLive()
    {
        if (_live is null) return;
        Turns.Remove(_live);
        _live = null;
        Changed(nameof(IsEmpty));
    }

    private void OnUtterance(HeardUtterance u)
    {
        FinishLive();
        var language = u.Heard.Language ?? "und";
        var previous = Turns.LastOrDefault(t => !t.IsLive);
        var prevInfo = previous is null || previous.Language is null
            ? (Core.Turns.Previous?)null
            : new Core.Turns.Previous(previous.Session, previous.Language, previous.Source, previous.End);
        var gap = ThinkingPause.MaxGapSeconds(previous?.IsHeld == true, Settings.ThinkingPause);

        TurnViewModel turn;
        if (previous is not null && Core.Turns.Continues(prevInfo, u.Session, language, u.Start, MicStream.SampleRate, gap))
        {
            turn = previous;
            turn.Source = Core.Turns.Join(turn.Source, u.Heard.Text);
            turn.End = u.End;
            turn.Samples = Concat(turn.Samples, u.Samples);
        }
        else
        {
            // A new turn: whatever was held before it is finished now.
            if (previous is { IsHeld: true }) Release(previous);
            turn = new TurnViewModel(_nextTurnId++, u.Session)
            {
                Start = u.Start,
                End = u.End,
                Samples = u.Samples,
                ConversationId = _conversationId,
                Language = u.Heard.Language,
            };
            turn.Source = u.Heard.Text;
            Turns.Add(turn);
            Changed(nameof(IsEmpty));
        }

        if (Settings.ThinkingPause > 0 && Core.Turns.LooksUnfinished(turn.Source))
        {
            turn.IsHeld = true;
            turn.HeldSince = Environment.TickCount64;
            turn.HoldRemaining = 1;
            turn.IsTranslating = false;
        }
        else
        {
            Release(turn);
        }
    }

    /// <summary>A turn is done (or its pause ran out): translate it and save.</summary>
    private void Release(TurnViewModel turn)
    {
        turn.IsHeld = false;
        turn.HoldRemaining = 0;
        Translate(turn);
    }

    private void Translate(TurnViewModel turn)
    {
        var engine = _engine;
        if (engine is null) return;
        var revision = turn.Revision;
        var text = turn.Source;
        var language = turn.Language;
        var settings = Settings.Conversation;
        turn.IsTranslating = TranslationPipeline.TargetFor(language, settings) is not null;
        engine.Run(() => engine.Pipeline.Translate(text, language, settings)).ContinueWith(task =>
        {
            _post(() =>
            {
                if (turn.Revision != revision) return; // grew meanwhile; its own translation follows
                turn.IsTranslating = false;
                if (task.IsFaulted)
                {
                    turn.Note = "Translation failed: " + task.Exception?.GetBaseException().Message;
                }
                else
                {
                    var t = task.Result;
                    turn.Translation = t.Text ?? string.Empty;
                    turn.Target = t.Target;
                    turn.Engine = t.Engine;
                    turn.Note = t.Note;
                }
                SaveConversation(turn.Session, turn.ConversationId);
            });
        }, TaskScheduler.Default);
    }

    /// <summary>Saves the session's turns as they stand, so a crash never loses a finished turn.</summary>
    private void SaveConversation(int session, string? id, double? seconds = null, string? audio = null)
    {
        if (_history is null || id is null) return;
        var turns = Turns.Where(t => t.Session == session && !t.IsLive).ToList();
        var existing = _history.Get(id);
        var created = existing?.CreatedAt ?? (_conversationId == id ? _conversationStartedAt : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var saved = turns.Select(t => new SavedTurn(
            t.Source, t.Language, t.HasTranslation ? t.Translation : null, t.Target,
            t.Language == "zh" ? CopyFormats.ReadingLine(t.Source, PinyinCatalog.Reading) : null,
            t.Start * 1000 / MicStream.SampleRate, t.End * 1000 / MicStream.SampleRate)).ToList();
        if (existing is not null && turns.Count == 0) saved = existing.Turns.ToList(); // cleared from screen, keep what's saved
        var conversation = (existing ?? new Conversation(id, created, 0, null, saved)) with
        {
            Turns = saved,
            DurationSeconds = seconds ?? existing?.DurationSeconds ?? (turns.LastOrDefault()?.End ?? 0) / (double)MicStream.SampleRate,
            AudioFileName = audio ?? existing?.AudioFileName ?? (seconds is null ? id + ".wav" : null),
        };
        try { _history.Save(conversation); }
        catch (Exception ex) { Status = "Couldn't save the conversation: " + ex.Message; }
    }

    /// <summary>Clears the screen; what's saved in history stays.</summary>
    public void ClearScreen()
    {
        foreach (var t in Turns.Where(t => t.IsHeld).ToList()) Release(t);
        Turns.Clear();
        _live = null;
        _anchor = null;
        RubyTextSelection.Clear();
        Changed(nameof(IsEmpty), nameof(HasSelection));
    }

    // ---- selection and copy ------------------------------------------------------------

    public bool HasSelection => Turns.Any(t => t.IsSelected);

    /// <summary>Click selects one; Ctrl toggles; Shift extends from the last click.</summary>
    public void Select(TurnViewModel turn, bool toggle, bool extend)
    {
        if (extend && _anchor is not null && Turns.Contains(_anchor))
        {
            var a = Turns.IndexOf(_anchor);
            var b = Turns.IndexOf(turn);
            var (lo, hi) = (Math.Min(a, b), Math.Max(a, b));
            for (var i = 0; i < Turns.Count; i++) Turns[i].IsSelected = (i >= lo && i <= hi) || (toggle && Turns[i].IsSelected);
        }
        else if (toggle)
        {
            turn.IsSelected = !turn.IsSelected;
            _anchor = turn;
        }
        else
        {
            foreach (var t in Turns) t.IsSelected = ReferenceEquals(t, turn);
            _anchor = turn;
        }
        Changed(nameof(HasSelection));
    }

    public void SelectAll()
    {
        foreach (var t in Turns) t.IsSelected = !t.IsLive;
        Changed(nameof(HasSelection));
    }

    public void ClearSelection()
    {
        foreach (var t in Turns) t.IsSelected = false;
        _anchor = null;
        Changed(nameof(HasSelection));
    }

    /// <summary>What a copy command works on: the selected turns, else the one that was right-clicked.</summary>
    public IReadOnlyList<TurnViewModel> CopyTargets(TurnViewModel? clicked)
    {
        var selected = Turns.Where(t => t.IsSelected).ToList();
        if (clicked is not null && !clicked.IsSelected) return new[] { clicked };
        return selected.Count > 0 ? selected : clicked is null ? Array.Empty<TurnViewModel>() : new[] { clicked };
    }

    /// <summary>Builds the clipboard payload for one of the three copy commands.</summary>
    public ClipboardPayload? BuildCopy(CopyKind kind, TurnViewModel? clicked, string? selectedText, TurnViewModel? selectedIn)
    {
        // Text dragged over inside one line wins over whole lines.
        if (!string.IsNullOrEmpty(selectedText) && selectedIn is not null)
        {
            var isChinese = LanguageTags.ContainsHan(selectedText);
            var isLatin = !LanguageTags.IsEastAsianScript(selectedText);
            switch (kind)
            {
                case CopyKind.AsShown:
                    return new ClipboardPayload(selectedText, null);
                case CopyKind.Chinese when isChinese:
                    return new ClipboardPayload(selectedText, null);
                case CopyKind.English when isLatin && selectedIn.EnglishSide is not null:
                    return new ClipboardPayload(selectedText, null);
                case CopyKind.Pinyin when isChinese:
                    return new ClipboardPayload(
                        CopyFormats.PinyinPlain(selectedText, PinyinCatalog.Reading),
                        CopyFormats.PinyinHtml(selectedText, PinyinCatalog.Reading));
            }
            // Otherwise the other side of that line, whole.
            clicked = selectedIn;
        }

        var targets = CopyTargets(clicked);
        if (targets.Count == 0) return null;
        var lines = targets.Select(t => t.ToCopyLine()).ToList();
        string text;
        string? html = null;
        switch (kind)
        {
            case CopyKind.Chinese:
                text = CopyFormats.Chinese(lines);
                break;
            case CopyKind.English:
                text = CopyFormats.English(lines);
                break;
            case CopyKind.Pinyin:
                text = CopyFormats.PinyinPlain(lines, PinyinCatalog.Reading);
                html = CopyFormats.PinyinHtml(lines, PinyinCatalog.Reading);
                break;
            default:
                text = string.Join(Environment.NewLine + Environment.NewLine,
                    targets.Select(t => t.HasTranslation ? t.Source + Environment.NewLine + t.Translation : t.Source));
                break;
        }
        if (string.IsNullOrEmpty(text))
        {
            Status = kind switch
            {
                CopyKind.Chinese => "Nothing in Chinese to copy in those lines.",
                CopyKind.English => "Nothing in English to copy in those lines.",
                CopyKind.Pinyin => "No Chinese in those lines to put pinyin over.",
                _ => "Nothing to copy.",
            };
            return null;
        }
        return new ClipboardPayload(text, string.IsNullOrEmpty(html) ? null : html);
    }

    public void ReportCopied(CopyKind kind, int lines) => Status = kind switch
    {
        CopyKind.Chinese => "Copied the Chinese.",
        CopyKind.English => "Copied the English.",
        CopyKind.Pinyin => "Copied with pinyin over the characters (paste into Word or OneNote to keep it above).",
        _ => lines == 1 ? "Copied." : $"Copied {lines} lines.",
    };

    // ---- pins --------------------------------------------------------------------------

    /// <summary>Pins or unpins one phrase. A pin keeps its own copy of the text, as on Android.</summary>
    public void TogglePhrasePin(TurnViewModel turn)
    {
        if (_history is null || turn.IsLive) return;
        var index = IndexInConversation(turn);
        var translation = turn.HasTranslation ? turn.Translation : null;
        var existing = _history.FindPin(turn.Source, translation);
        if (existing is not null)
        {
            _history.RemovePin(existing.Id);
            turn.IsPinned = false;
            Status = "Unpinned.";
            return;
        }
        _history.AddPin(new PhrasePin(
            HistoryStore.NewId(), turn.ConversationId, index, turn.Source, turn.Language,
            translation, turn.Target,
            PhrasePin.RomanizationFor(turn.Source, translation, PinyinCatalog.Reading),
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        turn.IsPinned = true;
        Status = "Pinned. Find it under History → Pins.";
    }

    public bool IsConversationPinned => _conversationId is not null && _history?.Get(_conversationId)?.Pinned == true;

    /// <summary>Pins the conversation on screen, so it stays at the top of history.</summary>
    public void ToggleConversationPin()
    {
        if (_history is null) return;
        var id = _conversationId ?? Turns.LastOrDefault()?.ConversationId;
        if (id is null || _history.Get(id) is null)
        {
            Status = "Say something first: there is no conversation to pin yet.";
            return;
        }
        var pinned = _history.Get(id)!.Pinned;
        _history.SetPinned(id, !pinned);
        Changed(nameof(IsConversationPinned));
        Status = pinned ? "Conversation unpinned." : "Conversation pinned to the top of history.";
    }

    private int? IndexInConversation(TurnViewModel turn)
    {
        var same = Turns.Where(t => t.Session == turn.Session && !t.IsLive).ToList();
        var i = same.IndexOf(turn);
        return i < 0 ? null : i;
    }

    // ---- settings, display and first run ---------------------------------------------------

    public UserSettings Settings
    {
        get => _settings;
        private set
        {
            if (!SetField(ref _settings, value)) return;
            Changed(nameof(PairLabel), nameof(EngineLabel), nameof(SettingsSummary), nameof(IsOnboardingVisible),
                nameof(Display), nameof(TextSize), nameof(SmallTextSize), nameof(Layout), nameof(LayoutLabel),
                nameof(IsSubtitle), nameof(IsTranscript), nameof(IsSideBySide), nameof(IsFaceToFace), nameof(Theme));
        }
    }

    public ConversationSettings Conversation => Settings.Conversation;

    public DisplaySettings Display => Settings.DisplayOrDefault;

    public double TextSize => Display.TextSize;

    public double SmallTextSize => Math.Max(12, Math.Round(Display.TextSize * 0.6));

    public ConversationLayout Layout => Display.Layout;

    public string LayoutLabel => DisplaySettings.Label(Layout);

    public bool IsSubtitle => Layout == ConversationLayout.Subtitle;

    public bool IsTranscript => Layout == ConversationLayout.Transcript;

    public bool IsSideBySide => Layout == ConversationLayout.SideBySide;

    public bool IsFaceToFace => Layout == ConversationLayout.FaceToFace;

    public AppTheme Theme => Display.Theme;

    public string PairLabel => Settings.Conversation.Pair.Label;

    public string EngineLabel => EngineOption.LabelFor(Settings.Conversation.Engine);

    public string SettingsSummary => $"{PairLabel} · {EngineLabel}";

    public bool IsOnboardingVisible => !Settings.Onboarded;

    public IReadOnlyList<LanguagePair> Pairs => LanguagePairs.All;

    public void ApplySettings(UserSettings settings)
    {
        var micChanged = settings.MicrophoneId != Settings.MicrophoneId;
        Settings = settings.Normalized();
        Persist();
        Status = $"Settings saved: {SettingsSummary}.";
        if (micChanged && IsListening)
        {
            PauseListening();
            StartListening();
        }
    }

    public void ApplySettings(ConversationSettings conversation) =>
        ApplySettings(Settings with { Conversation = conversation });

    public void ChangeDisplay(Func<DisplaySettings, DisplaySettings> change)
    {
        Settings = Settings with { Display = change(Display).Normalized() };
        Persist();
    }

    public void NextLayout()
    {
        ChangeDisplay(d => d.NextLayout());
        Status = LayoutLabel + ": " + DisplaySettings.Hint(Layout);
    }

    public void Bigger() => ChangeDisplay(d => d.Bigger());

    public void Smaller() => ChangeDisplay(d => d.Smaller());

    public void ResetTextSize() => ChangeDisplay(d => d with { TextSize = DisplaySettings.DefaultTextSize });

    /// <summary>Leaves the first-run view, keeping the pair the reader picked, and starts listening.</summary>
    public void CompleteOnboarding(string pairId)
    {
        Settings = Settings with
        {
            Onboarded = true,
            Conversation = Settings.Conversation.With(pairId: pairId),
        };
        Persist();
        Status = "Ready.";
        StartListening();
    }

    private void Persist() => _store?.Save(Settings);

    // ---- long-press sheet ------------------------------------------------------------------

    public bool IsSheetOpen
    {
        get => _isSheetOpen;
        private set => SetField(ref _isSheetOpen, value);
    }

    public string SheetSource => _sheetTurn?.Source ?? string.Empty;

    public string SheetHeard => _sheetTurn is null ? string.Empty : "Heard as " + _sheetTurn.HeardLabel;

    public IReadOnlyList<LanguageOption> SheetLanguages { get; }

    public LanguageOption? SelectedSheetLanguage
    {
        get => _selectedSheetLanguage;
        set => SetField(ref _selectedSheetLanguage, value);
    }

    /// <summary>Only Chinese can pin the offline pair in this build.</summary>
    public bool SheetCanPin => _sheetTurn?.Language is "zh" or "yue";

    public string SheetPinNote => SheetCanPin
        ? "From here on, both directions between Chinese and English, instead of anything into English."
        : "Pinning a pair is available for Chinese in this build.";

    public string SheetPinLabel => "Keep this conversation in Chinese and English";

    public void OpenTurnSheet(TurnViewModel turn)
    {
        _sheetTurn = turn;
        SelectedSheetLanguage = LanguageOption.For(turn.Language);
        Changed(nameof(SheetSource), nameof(SheetHeard), nameof(SheetCanPin), nameof(SheetPinNote), nameof(SheetPinLabel));
        IsSheetOpen = true;
    }

    public void CloseTurnSheet()
    {
        IsSheetOpen = false;
        _sheetTurn = null;
    }

    /// <summary>"It was another language": re-read the turn's audio as the chosen language, and translate again.</summary>
    public async Task ReReadAsync()
    {
        var turn = _sheetTurn;
        var choice = SelectedSheetLanguage;
        CloseTurnSheet();
        if (turn is null || choice is null) return;
        if (turn.Samples is null || turn.Samples.Length == 0)
        {
            Status = "That line's audio is no longer available, so it cannot be read again.";
            return;
        }

        Status = $"Reading the line again as {choice.Label}…";
        try
        {
            var engine = EnsureEngine();
            var settings = Settings.Conversation;
            var samples = turn.Samples;
            var result = await engine.Run(() => engine.Pipeline.Process(samples, settings, choice.Code));
            turn.Update(result);
            Status = result.Note ?? $"Re-read as {choice.Label}.";
            SaveConversation(turn.Session, turn.ConversationId);
        }
        catch (Exception ex)
        {
            Status = "Could not re-read that line: " + ex.Message;
        }
    }

    /// <summary>"Keep this conversation in X and English": pin the pair for what follows.</summary>
    public void PinPair()
    {
        var turn = _sheetTurn;
        CloseTurnSheet();
        if (turn is null) return;
        if (turn.Language is not ("zh" or "yue"))
        {
            Status = "Pinning is only available for Chinese in this build.";
            return;
        }
        ApplySettings(Settings.Conversation.With(pairId: LanguagePairs.ChineseEnglishId));
        Status = "Keeping this conversation in Chinese and English.";
    }

    // ---- assets ----------------------------------------------------------------------------

    private string? MissingModelHint()
    {
        if (!AssetDownloader.IsMissing(_options.ModelsRoot, checkDll: false)) return null;
        return "Downloading the speech and translation models (one time, a few hundred MB). Listening starts when they're ready.";
    }

    private async Task DownloadAssetsAsync(string root)
    {
        var progress = new Progress<AssetDownloader.ProgressInfo>(p =>
        {
            switch (p.Stage)
            {
                case "downloading":
                    var mb = p.Downloaded / (1024.0 * 1024.0);
                    var total = p.Total.HasValue ? $" of {p.Total / (1024.0 * 1024.0):F0} MB" : " MB";
                    Status = $"Downloading {p.File}: {mb:F0}{total}. One-time setup; after this it works offline.";
                    break;
                case "done":
                    Status = "All models are ready.";
                    break;
            }
        });

        _downloadCts = new CancellationTokenSource();
        try
        {
            await AssetDownloader.RunAsync(root, progress, ct: _downloadCts.Token);
            _assetsReady = true;
            if (Settings.Onboarded && Settings.ListensOnOpen) StartListening();
        }
        catch (OperationCanceledException)
        {
            Status = "Download was cancelled.";
        }
        catch (Exception ex)
        {
            Status = $"Download failed: {ex.Message}. Restart the app to try again, or copy a models folder next to it.";
        }
    }

    // ---- plumbing --------------------------------------------------------------------------

    private static float[]? Concat(float[]? a, float[] b)
    {
        if (a is null || a.Length == 0) return b;
        // Keep at most two minutes per turn for re-reads; older audio is in the saved WAV.
        if (a.Length + b.Length > MicStream.SampleRate * 120) return b;
        var r = new float[a.Length + b.Length];
        a.CopyTo(r, 0);
        b.CopyTo(r, a.Length);
        return r;
    }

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

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _downloadCts?.Cancel();
        _downloadCts?.Dispose();
        foreach (var t in Turns.Where(t => t.IsHeld).ToList()) t.IsHeld = false;
        _engine?.Dispose();
        // The engine's last SessionEnded was posted; save directly in case the loop is gone.
        if (_conversationId is not null && Turns.Any(t => t.ConversationId == _conversationId))
            SaveConversation(_session, _conversationId);
    }
}

public enum CopyKind { AsShown, Chinese, English, Pinyin }

/// <summary>Plain text for every app, plus an HTML fragment (ruby) for apps that take rich text.</summary>
public sealed record ClipboardPayload(string Text, string? HtmlFragment);

/// <summary>The engine toggle offers Auto and Bergamot only; ML Kit was dropped on Windows.</summary>
public sealed record EngineOption(TranslationEngine Engine, string Label)
{
    public static IReadOnlyList<EngineOption> All { get; } = new[]
    {
        new EngineOption(TranslationEngine.Auto, "Auto (offline first)"),
        new EngineOption(TranslationEngine.Bergamot, "Bergamot (Chinese and English only)"),
    };

    public static string LabelFor(TranslationEngine engine) =>
        All.FirstOrDefault(o => o.Engine == engine)?.Label ?? "Auto (offline first)";
}

/// <summary>Lets the view model clear a text selection without knowing about controls.</summary>
public static class RubyTextSelection
{
    public static Action Clear { get; set; } = () => { };
}
