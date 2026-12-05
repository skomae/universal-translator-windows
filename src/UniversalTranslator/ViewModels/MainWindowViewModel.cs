using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using UniversalTranslator.Audio;
using UniversalTranslator.Core;
using UniversalTranslator.Translation;

namespace UniversalTranslator.ViewModels;

/// <summary>
/// Drives the single window: hold a recording, run it through the pipeline on a
/// worker thread, append the turn. No VAD, no ruby, no continuous mode (M3).
/// </summary>
public sealed class MainWindowViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly AppOptions _options;
    private readonly MicRecorder _recorder = new();

    private TranslationPipeline? _pipeline;
    private string _status;
    private bool _isRecording;
    private bool _isBusy;
    private bool _disposed;

    public MainWindowViewModel(AppOptions options)
    {
        _options = options;
        _status = MissingModelHint() ?? "Ready. Press Record, speak, then press Stop.";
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

    public string RecordButtonText => IsRecording ? "Stop" : IsBusy ? "Working…" : "Record";

    public bool CanRecord => !IsBusy;

    /// <summary>Record/stop toggle, called from the button.</summary>
    public async Task ToggleRecordingAsync()
    {
        if (_disposed || IsBusy) return;
        if (IsRecording) await StopAndProcessAsync();
        else StartRecording();
    }

    private void StartRecording()
    {
        try
        {
            _recorder.Start();
            IsRecording = true;
            Status = "Recording… press Stop when you finish the sentence.";
        }
        catch (Exception ex)
        {
            Status = "Microphone unavailable: " + ex.Message;
        }
    }

    private async Task StopAndProcessAsync()
    {
        float[] samples;
        try
        {
            samples = await _recorder.StopAsync();
        }
        catch (Exception ex)
        {
            IsRecording = false;
            Status = "Could not stop the recorder: " + ex.Message;
            return;
        }

        IsRecording = false;

        if (samples.Length < MicRecorder.SampleRate / 2)
        {
            Status = "That clip was too short — record at least half a second.";
            return;
        }

        IsBusy = true;
        Status = "Transcribing…";
        try
        {
            var pipeline = _pipeline ??= new TranslationPipeline(_options);
            var turn = await Task.Run(() => pipeline.Process(samples));
            Turns.Add(ToViewModel(turn));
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

    private static TurnViewModel ToViewModel(TurnResult turn)
    {
        var language = turn.Language is null ? "Unknown" : LanguageTags.DisplayName(turn.Language);
        var meta = turn.Note is null
            ? $"{language} · {turn.Engine}"
            : $"{language} · {turn.Engine} · {turn.Note}";
        return new TurnViewModel(turn.Source, turn.Translation, meta);
    }

    /// <summary>Startup message when the ASR model has not been fetched yet.</summary>
    private string? MissingModelHint()
    {
        if (Directory.Exists(_options.AsrModelDir)) return null;
        return $"SenseVoice model missing at {_options.AsrModelDir}. Run native/fetch_models.sh (or .ps1).";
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
        _recorder.Dispose();
        _pipeline?.Dispose();
    }
}
