using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Threading;
using UniversalTranslator.Audio;
using UniversalTranslator.Core;
using UniversalTranslator.Storage;
using UniversalTranslator.Translation;

namespace UniversalTranslator.ViewModels;

/// <summary>
/// Drives the single window: hold the button to record, run the clip through
/// the pipeline on a worker thread, append the turn. The hold bar drains on
/// <see cref="HoldFraction"/>; the long-press sheet re-reads one turn or pins
/// the Chinese English pair; settings and first-run state persist.
/// </summary>
public sealed class MainWindowViewModel : INotifyPropertyChanged, IDisposable
{
    /// <summary>How long the hold bar takes to drain, and the longest one hold can record.</summary>
    public const int MaxHoldMilliseconds = 20_000;

    private readonly AppOptions _options;
    private readonly AppSettingsStore? _store;
    private readonly Func<long> _clock;
    private readonly MicRecorder _recorder = new();
    private readonly LanguageOption[] _sheetLanguages = LanguageOption.All.ToArray();

    private TranslationPipeline? _pipeline;
    private UserSettings _settings;
    private string _status;
    private bool _isRecording;
    private bool _isBusy;
    private bool _disposed;
    private long _holdStarted;
    private double _holdFraction = 1;

    private TurnViewModel? _sheetTurn;
    private bool _isSheetOpen;
    private LanguageOption? _selectedSheetLanguage;
    private CancellationTokenSource? _downloadCts;

    // Always-listening mode: a level watcher ends each line when the speaker
    // pauses, the clip goes through the same pipeline as a hold, and listening
    // resumes right after.
    private const int AlwaysOnTickMilliseconds = 120;
    private readonly UtteranceSegmenter _segmenter = new();
    private DispatcherTimer? _alwaysTimer;
    private bool _isAlwaysOn;
    private bool _alwaysClipRunning;
    private bool _alwaysFinishing;
    private int _faintRunTicks;

    public MainWindowViewModel(
        AppOptions options,
        UserSettings? settings = null,
        AppSettingsStore? store = null,
        Func<long>? clock = null)
    {
        _options = options;
        _store = store;
        _settings = settings ?? UserSettings.FirstRun;
        _clock = clock ?? (() => Environment.TickCount64);
        _status = MissingModelHint() ?? "Ready. Hold the button and speak.";

        SheetLanguages = _sheetLanguages;

        // Auto-download missing assets on first run (fires on a background
        // thread; progress reports flow through the Status property).
        var root = _options.ModelsRoot;
        if (AssetDownloader.IsMissing(root))
            _ = DownloadAssetsAsync(root);
    }

    public ObservableCollection<TurnViewModel> Turns { get; } = new();

    public string Status
    {
        get => _status;
        private set => SetField(ref _status, value);
    }

    public bool IsRecording
    {
        get => _isRecording;
        private set
        {
            if (!SetField(ref _isRecording, value)) return;
            OnPropertyChanged(nameof(RecordButtonText));
            OnPropertyChanged(nameof(CanRecord));
            OnPropertyChanged(nameof(CanToggleAlwaysOn));
            OnPropertyChanged(nameof(HoldVisible));
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetField(ref _isBusy, value)) return;
            OnPropertyChanged(nameof(RecordButtonText));
            OnPropertyChanged(nameof(CanRecord));
        }
    }

    public string RecordButtonText =>
        IsRecording ? "Listening - release to stop" : IsBusy ? "Working..." : "Hold to talk";

    public bool CanRecord => !IsBusy && !IsAlwaysOn;

    // ---- always listening ------------------------------------------------------

    /// <summary>
    /// Hands-free mode: the microphone stays open, each line ends when the
    /// speaker pauses, and the clip goes through the same pipeline as a hold.
    /// Bounces back to false when a hold is running or the microphone fails.
    /// </summary>
    public bool IsAlwaysOn
    {
        get => _isAlwaysOn;
        set
        {
            if (value && (IsRecording || _disposed))
            {
                OnPropertyChanged(nameof(IsAlwaysOn));
                return;
            }
            if (!SetField(ref _isAlwaysOn, value)) return;
            NotifyAlwaysOnDependents();

            if (value)
            {
                if (!StartAlwaysClip())
                {
                    _isAlwaysOn = false;
                    NotifyAlwaysOnDependents();
                    return;
                }
                ResetSegmentation();
                _alwaysTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(AlwaysOnTickMilliseconds),
                };
                _alwaysTimer.Tick += OnAlwaysTick;
                _alwaysTimer.Start();
                Status = "Always listening. Speak naturally - each line ends when you pause.";
            }
            else
            {
                _alwaysTimer?.Stop();
                _alwaysTimer = null;
                var clipRunning = _alwaysClipRunning;
                _alwaysClipRunning = false;
                Status = "Always listening off.";
                if (clipRunning) _ = FinishAlwaysUtteranceAsync();
            }
        }
    }

    public string AlwaysOnLabel => IsAlwaysOn ? "\U0001F3A4 Listening" : "\U0001F3A4 Always";

    public bool CanToggleAlwaysOn => !_disposed && !IsRecording;

    private void NotifyAlwaysOnDependents()
    {
        OnPropertyChanged(nameof(AlwaysOnLabel));
        OnPropertyChanged(nameof(CanToggleAlwaysOn));
        OnPropertyChanged(nameof(CanRecord));
        OnPropertyChanged(nameof(RecordButtonText));
    }

    private void ResetSegmentation()
    {
        _segmenter.ResetUtterance();
        _faintRunTicks = 0;
    }

    private bool StartAlwaysClip()
    {
        try
        {
            _recorder.Start();
            _alwaysClipRunning = true;
            return true;
        }
        catch (Exception ex)
        {
            Status = "Microphone unavailable: " + ex.Message;
            return false;
        }
    }

    private async void OnAlwaysTick(object? sender, EventArgs e)
    {
        if (!IsAlwaysOn || _disposed)
        {
            _alwaysTimer?.Stop();
            return;
        }
        if (_alwaysFinishing || IsBusy) return;

        if (!_alwaysClipRunning)
        {
            if (!StartAlwaysClip())
            {
                IsAlwaysOn = false;
                return;
            }
            ResetSegmentation();
            return;
        }

        var peak = _recorder.CurrentPeak;
        var loud = peak >= UtteranceSegmenter.SpeechThreshold;
        _faintRunTicks = loud ? _faintRunTicks + 1 : 0;
        if (loud)
        {
            // A short sound at the room's own level does not hold the line open once
            // something has been said (voicepad-core room_noise). Before the first word,
            // and while the room is still unknown, every sound counts.
            var roomDb = _recorder.RoomLevelDb();
            var runSeconds = _faintRunTicks * AlwaysOnTickMilliseconds / 1000.0;
            if (roomDb is not null &&
                !RoomNoise.CountsAsTalking(_segmenter.IsSpeaking, runSeconds, _recorder.CurrentLevelDb, roomDb))
            {
                peak = 0f;
            }
        }

        var result = _segmenter.Feed(peak);
        if (result is UtteranceSegmenter.Event.UtteranceEnd or UtteranceSegmenter.Event.MaxLength)
        {
            if (result == UtteranceSegmenter.Event.MaxLength) Status = "That line ran long - cutting it here.";
            await FinishAlwaysUtteranceAsync();
        }
        else if (result == UtteranceSegmenter.Event.UtteranceStart)
        {
            Status = "Listening...";
        }
    }

    /// <summary>Stops the current always-on clip, transcribes it if it carried speech, and listens again.</summary>
    private async Task FinishAlwaysUtteranceAsync()
    {
        _alwaysFinishing = true;
        _alwaysClipRunning = false;

        float[] samples;
        try
        {
            samples = await _recorder.StopAsync();
        }
        catch (Exception ex)
        {
            Status = "Could not stop the recorder: " + ex.Message;
            samples = Array.Empty<float>();
        }

        var worthIt = _segmenter.WorthProcessing && samples.Length >= MicRecorder.SampleRate / 2;
        ResetSegmentation();

        if (worthIt) await ProcessAsync(samples, isAutoSegment: true);

        if (IsAlwaysOn && !_disposed)
        {
            if (StartAlwaysClip()) ResetSegmentation();
            else IsAlwaysOn = false;
        }
        _alwaysFinishing = false;
    }

    /// <summary>1 at the start of the hold, 0 when it runs out (see HoldBarTiming).</summary>
    public double HoldFraction
    {
        get => _holdFraction;
        private set => SetField(ref _holdFraction, value);
    }

    public bool HoldVisible => IsRecording;

    // ---- settings and first run -------------------------------------------------

    public UserSettings Settings
    {
        get => _settings;
        private set
        {
            if (!SetField(ref _settings, value)) return;
            OnPropertyChanged(nameof(PairLabel));
            OnPropertyChanged(nameof(EngineLabel));
            OnPropertyChanged(nameof(SettingsSummary));
            OnPropertyChanged(nameof(IsOnboardingVisible));
        }
    }

    public ConversationSettings Conversation => Settings.Conversation;

    public string PairLabel => Settings.Conversation.Pair.Label;

    public string EngineLabel => EngineOption.LabelFor(Settings.Conversation.Engine);

    public string SettingsSummary => $"{PairLabel} - {EngineLabel}";

    public bool IsOnboardingVisible => !Settings.Onboarded;

    public IReadOnlyList<LanguagePair> Pairs => LanguagePairs.All;

    public void ApplySettings(ConversationSettings conversation)
    {
        Settings = Settings with { Conversation = conversation };
        Persist();
        Status = $"Settings saved: {SettingsSummary}.";
    }

    /// <summary>Leaves the first-run view, keeping the pair the reader picked.</summary>
    public void CompleteOnboarding(string pairId)
    {
        Settings = Settings with
        {
            Onboarded = true,
            Conversation = Settings.Conversation.With(pairId: pairId),
        };
        Persist();
        Status = "Ready. Hold the button and speak, then release when the sentence is done.";
    }

    private void Persist() => _store?.Save(Settings);

    // ---- hold to talk -----------------------------------------------------------

    public void BeginHold()
    {
        Diag.Log($"BeginHold: enter disposed={_disposed} busy={IsBusy} recording={IsRecording}");
        if (_disposed || IsBusy || IsRecording) return;

        try
        {
            _recorder.Start();
        }
        catch (Exception ex)
        {
            Diag.Log($"BeginHold: recorder.Start threw: {ex}");
            Status = "Microphone unavailable: " + ex.Message;
            return;
        }

        Diag.Log("BeginHold: recorder started OK");
        IsRecording = true;
        _holdStarted = _clock();
        HoldFraction = 1;
        Status = "Listening. Release the button when you finish the sentence.";
    }

    /// <summary>Called by the view's timer; false when the hold has drained and should stop.</summary>
    public bool TickHold()
    {
        if (!IsRecording) return false;
        HoldFraction = HoldBarTiming.Fraction(_holdStarted, MaxHoldMilliseconds, _clock());
        return !HoldBarTiming.Finished(_holdStarted, MaxHoldMilliseconds, _clock());
    }

    public async Task EndHoldAsync()
    {
        if (!IsRecording) return;

        IsRecording = false;
        HoldFraction = 0;

        float[] samples;
        try
        {
            samples = await _recorder.StopAsync();
        }
        catch (Exception ex)
        {
            Status = "Could not stop the recorder: " + ex.Message;
            return;
        }

        if (samples.Length < MicRecorder.SampleRate / 2)
        {
            Status = "That clip was too short - hold the button and speak a full sentence.";
            return;
        }

        await ProcessAsync(samples);
    }

    private async Task ProcessAsync(float[] samples, bool isAutoSegment = false)
    {
        IsBusy = true;
        Status = "Transcribing...";
        try
        {
            var pipeline = _pipeline ??= new TranslationPipeline(_options);
            var settings = Settings.Conversation;
            var turn = await Task.Run(() => pipeline.Process(samples, settings));
            // An always-on line is audio the level watcher already flagged, so the
            // model's exact answers to silence (".", "Yeah.", "Thank you.") are dropped
            // instead of becoming a turn (voicepad-core silence_text). A hold is the
            // reader's own explicit action, so it keeps whatever the model heard.
            if (isAutoSegment && !SilenceText.IsSpeechSegment(turn.Source))
            {
                Status = "Heard nothing but noise - the line was dropped.";
                return;
            }

            Turns.Add(new TurnViewModel(turn, samples));
            Status = turn.Note ?? "Done.";
        }
        catch (FileNotFoundException ex)
        {
            Status = ex.Message;
        }
        catch (Exception ex)
        {
            Status = "Failed: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ---- long-press sheet -------------------------------------------------------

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
        OnPropertyChanged(nameof(SheetSource));
        OnPropertyChanged(nameof(SheetHeard));
        OnPropertyChanged(nameof(SheetCanPin));
        OnPropertyChanged(nameof(SheetPinNote));
        OnPropertyChanged(nameof(SheetPinLabel));
        IsSheetOpen = true;
    }

    public void CloseTurnSheet()
    {
        IsSheetOpen = false;
        _sheetTurn = null;
    }

    /// <summary>
    /// "It was another language": reuse the turn's audio, force the reader's
    /// language, and translate again. Best effort: without the stored clip
    /// there is nothing to re-read.
    /// </summary>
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

        IsBusy = true;
        Status = $"Reading the line again as {choice.Label}...";
        try
        {
            var pipeline = _pipeline ??= new TranslationPipeline(_options);
            var settings = Settings.Conversation;
            var samples = turn.Samples;
            var result = await Task.Run(() => pipeline.Process(samples, settings, choice.Code));
            turn.Update(result);
            Status = result.Note ?? $"Re-read as {choice.Label}.";
        }
        catch (FileNotFoundException ex)
        {
            Status = ex.Message;
        }
        catch (Exception ex)
        {
            Status = "Could not re-read that line: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>"Keep this conversation in X and English": pin the pair for what follows.</summary>
    public void PinPair()
    {
        var turn = _sheetTurn;
        CloseTurnSheet();
        if (turn is null) return;

        if (!SheetCanPinFor(turn))
        {
            Status = "Pinning is only available for Chinese in this build.";
            return;
        }

        ApplySettings(Settings.Conversation.With(pairId: LanguagePairs.ChineseEnglishId));
        Status = "Keeping this conversation in Chinese and English.";
    }

    private static bool SheetCanPinFor(TurnViewModel turn) => turn.Language is "zh" or "yue";

    /// <summary>Startup message when assets have not been fetched yet.</summary>
    private string? MissingModelHint()
    {
        if (!AssetDownloader.IsMissing(_options.ModelsRoot, checkDll: false))
            return null;
        var hints = new List<string>();
        if (!File.Exists(Path.Combine(_options.BergamotDir, "model.enzh.intgemm.alphas.bin")))
            hints.Add("Bergamot models");
        if (!Directory.Exists(_options.AsrModelDir) ||
            !File.Exists(Path.Combine(_options.AsrModelDir, "model.int8.onnx")))
            hints.Add("SenseVoice ASR (~1 GB)");
        return hints.Count > 0
            ? $"Downloading assets: {string.Join(", ", hints)}. The app will be ready when downloads finish."
            : null;
    }

    /// <summary>
    /// Download missing translation models + native DLL in the background.
    /// Progress flows through the Status property so the user sees it in the UI.
    /// </summary>
    private async Task DownloadAssetsAsync(string root)
    {
        var progress = new Progress<AssetDownloader.ProgressInfo>(p =>
        {
            switch (p.Stage)
            {
                case "bergamot-models":
                    Status = $"Downloading Bergamot models...";
                    break;
                case "sensevoice":
                    Status = $"Downloading SenseVoice ASR (~1 GB)...";
                    break;
                case "downloading":
                    var mb = p.Downloaded / (1024.0 * 1024.0);
                    var total = p.Total.HasValue ? $" / {p.Total / (1024.0 * 1024.0):F0} MB" : "";
                    Status = $"Downloading {p.File} ({mb:F0} MB{total})";
                    break;
                case "dll":
                    Status = "Downloading bergamot_translator.dll...";
                    break;
                case "done":
                    Status = "All assets downloaded. Ready. Hold the button and speak.";
                    break;
            }
        });

        _downloadCts = new CancellationTokenSource();
        try
        {
            await AssetDownloader.RunAsync(root, progress, ct: _downloadCts.Token);
        }
        catch (OperationCanceledException)
        {
            Status = "Download was cancelled.";
        }
        catch (Exception ex)
        {
            Status = $"Download failed: {ex.Message}";
        }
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

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _downloadCts?.Cancel();
        _downloadCts?.Dispose();
        _alwaysTimer?.Stop();
        _alwaysTimer = null;
        _recorder.Dispose();
        _pipeline?.Dispose();
    }
}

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
