using System.Collections.Concurrent;
using UniversalTranslator.Asr;
using UniversalTranslator.Audio;
using UniversalTranslator.Core;
using UniversalTranslator.Storage;
using UniversalTranslator.Translation;

namespace UniversalTranslator.Listening;

/// <summary>A finished utterance, transcribed. Positions are samples since the session began.</summary>
public sealed record HeardUtterance(int Session, long Start, long End, float[] Samples, Heard Heard);

/// <summary>
/// Hands-free listening, the Windows side of Android's conversation loop:
///
/// <code>
/// mic (capture thread) → audio queue → detector thread (Silero VAD, WAV, session cut)
///                                    → work queue → worker thread (SenseVoice, Bergamot)
/// </code>
///
/// The detector never waits for the recogniser, so speech is always found on
/// time; if the recogniser falls behind, the gap shows as "N s behind" instead
/// of audio being dropped. While someone is mid-sentence, the in-progress
/// speech is re-transcribed about once a second when the worker is idle, so
/// words appear while they are still talking.
///
/// Every event is raised on a background thread; the view model marshals.
/// </summary>
public sealed class ListeningEngine : IDisposable
{
    private const int Rate = MicStream.SampleRate;

    /// <summary>Re-transcribe speech in progress at most this often.</summary>
    private const int PartialEveryMs = 900;

    /// <summary>Audio kept from before the detector says "speech", for the live line.</summary>
    private const int PreRollSamples = Rate / 2;

    /// <summary>A live line is not worth drawing for less speech than this.</summary>
    private const int MinPartialSamples = Rate * 6 / 10;

    private readonly AppOptions _options;
    private readonly HistoryStore? _history;
    private readonly IAudioSource _mic;
    private readonly BlockingCollection<float[]> _audio = new(new ConcurrentQueue<float[]>());
    private readonly BlockingCollection<Func<Task>> _work = new(new ConcurrentQueue<Func<Task>>());
    private readonly Thread _detectorThread;
    private readonly Thread _workerThread;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _stop = new();

    private TranslationPipeline? _pipeline;
    private SpeechDetector? _detector;
    private Exception? _detectorError;

    // Detector-thread state.
    private long _streamSamples;           // samples fed to the detector since it was created
    private long _detectorBase;            // stream position where the detector last restarted counting
    private long _sessionStartSample;      // stream position where the current session began
    private long _lastSpeechEndSample;
    private bool _sessionHasSpeech;
    private int _session;
    private SessionAudioWriter? _wav;
    private string? _sessionId;
    private long _sessionStartedAtMs;
    private readonly List<float> _live = new();
    private bool _wasInSpeech;
    private long _lastPartialMs;
    private int _pendingUtteranceSamples; // audio queued for the worker, for "behind"
    private volatile bool _partialQueued;
    private volatile bool _muted;
    private string? _deviceId;

    public ListeningEngine(AppOptions options, HistoryStore? history = null, IAudioSource? source = null)
    {
        _options = options;
        _history = history;
        _mic = source ?? new MicStream();
        _mic.Chunk += chunk => { try { _audio.Add(chunk); } catch (InvalidOperationException) { /* shutting down */ } };
        _mic.Stopped += OnMicStopped;
        _detectorThread = new Thread(DetectorLoop) { IsBackground = true, Name = "UT detector" };
        _workerThread = new Thread(WorkerLoop) { IsBackground = true, Name = "UT worker" };
        _detectorThread.Start();
        _workerThread.Start();
    }

    // ---- events ---------------------------------------------------------------------

    /// <summary>Microphone level, 0..1, about 30 times a second while listening.</summary>
    public event Action<float>? Level;

    /// <summary>Speech started or stopped.</summary>
    public event Action<bool>? Speaking;

    /// <summary>Text for the speech still in progress (may be replaced by the next one).</summary>
    public event Action<int, Heard>? Partial;

    /// <summary>A finished utterance, in order.</summary>
    public event Action<HeardUtterance>? Utterance;

    /// <summary>A new session began: its number, id and start time.</summary>
    public event Action<int, string, long>? SessionStarted;

    /// <summary>A session ended (pause, long silence, memory ceiling): its number, id, length and audio file.</summary>
    public event Action<int, string, double, string?>? SessionEnded;

    /// <summary>Something the reader should know: model missing, microphone gone…</summary>
    public event Action<string>? Problem;

    // ---- state ------------------------------------------------------------------------

    public bool IsListening { get; private set; }

    public string? DeviceName => _mic.DeviceName;

    /// <summary>Seconds of speech waiting for the recogniser.</summary>
    public double BehindSeconds => Volatile.Read(ref _pendingUtteranceSamples) / (double)Rate;

    /// <summary>The pipeline, shared with re-reads so the native engines stay on one thread.</summary>
    public TranslationPipeline Pipeline => _pipeline ??= new TranslationPipeline(_options);

    // ---- control -----------------------------------------------------------------------

    public void Start(string? deviceId = null)
    {
        lock (_gate)
        {
            if (IsListening) return;
            _deviceId = deviceId;
            if (!File.Exists(_options.VadModelPath))
            {
                Problem?.Invoke("The voice detector model is missing; it downloads with the other models.");
                return;
            }
            try
            {
                _mic.Start(deviceId);
            }
            catch (Exception ex)
            {
                Problem?.Invoke("Microphone unavailable: " + ex.Message);
                return;
            }
            IsListening = true;
        }
        // Load the speech model while the first words are spoken.
        Enqueue(() => { try { Pipeline.Warm(); } catch (Exception ex) { Problem?.Invoke(Describe(ex)); } return Task.CompletedTask; });
    }

    /// <summary>Stops listening; the speech in progress is finished and the session saved.</summary>
    public void Pause()
    {
        lock (_gate)
        {
            if (!IsListening) return;
            IsListening = false;
            _mic.Stop();
        }
        if (!_audio.IsAddingCompleted) _audio.Add(EndOfSession);
    }

    /// <summary>While the app is speaking, the microphone ignores what it hears (its own voice).</summary>
    public void Mute(bool muted) => _muted = muted;

    /// <summary>Runs <paramref name="job"/> on the worker thread, in order with the utterances.</summary>
    public Task<T> Run<T>(Func<T> job)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(() =>
        {
            try { done.SetResult(job()); }
            catch (Exception ex) { done.SetException(ex); }
            return Task.CompletedTask;
        });
        return done.Task;
    }

    private void Enqueue(Func<Task> job)
    {
        if (!_work.IsAddingCompleted) _work.Add(job);
    }

    private void OnMicStopped(Exception? error)
    {
        bool restart;
        lock (_gate)
        {
            restart = IsListening;
        }
        if (!restart) return;
        // The device went away (headset unplugged). Finish what was heard, then
        // carry on with Windows' default microphone instead of recording silence.
        Problem?.Invoke("The microphone disconnected; switching to the default one.");
        try
        {
            Thread.Sleep(300);
            _mic.Start(null);
            Problem?.Invoke($"Listening with {_mic.DeviceName ?? "the default microphone"}.");
        }
        catch (Exception ex)
        {
            lock (_gate) IsListening = false;
            if (!_audio.IsAddingCompleted) _audio.Add(EndOfSession);
            Problem?.Invoke("No microphone is available: " + ex.Message);
        }
    }

    private static readonly float[] EndOfSession = Array.Empty<float>();

    // ---- detector thread ---------------------------------------------------------------

    private void DetectorLoop()
    {
        try
        {
            foreach (var chunk in _audio.GetConsumingEnumerable(_stop.Token))
            {
                try
                {
                    if (ReferenceEquals(chunk, EndOfSession)) { EndSession(); continue; }
                    Detect(chunk);
                }
                catch (Exception ex)
                {
                    if (_detectorError is null) Problem?.Invoke(Describe(ex));
                    _detectorError = ex;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Detect(float[] chunk)
    {
        var detector = _detector ??= new SpeechDetector(_options.VadModelPath);
        if (_sessionId is null) BeginSession();

        if (_muted) chunk = new float[chunk.Length];

        _wav?.Write(chunk);
        Level?.Invoke(Rms(chunk));

        var utterances = detector.Feed(chunk);
        _streamSamples += chunk.Length;

        var inSpeech = detector.InSpeech;
        if (inSpeech != _wasInSpeech)
        {
            _wasInSpeech = inSpeech;
            Speaking?.Invoke(inSpeech);
        }

        // Keep the speech in progress (plus a little before it) for the live line.
        _live.AddRange(chunk);
        if (!inSpeech && _live.Count > PreRollSamples) _live.RemoveRange(0, _live.Count - PreRollSamples);

        foreach (var u in utterances) Deliver(u);
        if (utterances.Count > 0 && !inSpeech) _live.Clear();

        MaybePartial(inSpeech);
        MaybeCut(inSpeech);
    }

    private void Deliver(Utterance u)
    {
        _sessionHasSpeech = true;
        _lastSpeechEndSample = _detectorBase + u.End;
        var session = _session;
        var start = _detectorBase + u.Start - _sessionStartSample;
        var end = _detectorBase + u.End - _sessionStartSample;
        var samples = u.Samples;
        Interlocked.Add(ref _pendingUtteranceSamples, samples.Length);
        Enqueue(() =>
        {
            try
            {
                var heard = Pipeline.Transcribe(samples);
                if (heard.Text.Length > 0) Utterance?.Invoke(new HeardUtterance(session, start, end, samples, heard));
            }
            catch (Exception ex)
            {
                Problem?.Invoke(Describe(ex));
            }
            finally
            {
                Interlocked.Add(ref _pendingUtteranceSamples, -samples.Length);
            }
            return Task.CompletedTask;
        });
    }

    private void MaybePartial(bool inSpeech)
    {
        if (!inSpeech || _partialQueued || _work.Count > 0) return;
        var now = Environment.TickCount64;
        if (now - _lastPartialMs < PartialEveryMs || _live.Count < MinPartialSamples) return;
        _lastPartialMs = now;
        _partialQueued = true;
        var samples = _live.ToArray();
        var session = _session;
        Enqueue(() =>
        {
            try
            {
                // A final utterance queued meanwhile makes this one stale.
                if (_work.Count == 0)
                {
                    var heard = Pipeline.Transcribe(samples);
                    if (heard.Text.Length > 0) Partial?.Invoke(session, heard);
                }
            }
            catch
            {
                // The final pass reports problems; a live line just stays as it was.
            }
            finally
            {
                _partialQueued = false;
            }
            return Task.CompletedTask;
        });
    }

    private void MaybeCut(bool inSpeech)
    {
        var quiet = (_streamSamples - _lastSpeechEndSample) / (double)Rate;
        var session = (_streamSamples - _sessionStartSample) / (double)Rate;
        var buffered = (_live.Count + Volatile.Read(ref _pendingUtteranceSamples)) / (double)Rate;
        var busy = inSpeech || BehindSeconds > 0;
        if (SessionCut.ShouldCut(quiet, session, buffered, busy, _sessionHasSpeech))
        {
            EndSession();
        }
    }

    private void BeginSession()
    {
        _session++;
        _sessionId = HistoryStore.NewId();
        _sessionStartSample = _streamSamples;
        _lastSpeechEndSample = _streamSamples;
        _sessionHasSpeech = false;
        _sessionStartedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        try
        {
            _wav = _history is null ? null : new SessionAudioWriter(_history.AudioPath(_sessionId));
        }
        catch (Exception ex)
        {
            _wav = null;
            Problem?.Invoke("Recording can't be saved: " + ex.Message);
        }
        SessionStarted?.Invoke(_session, _sessionId, _sessionStartedAtMs);
    }

    private void EndSession()
    {
        if (_detector is not null)
        {
            foreach (var u in _detector.Flush()) Deliver(u);
            // Flush resets the detector, which counts from zero again.
            _detectorBase = _streamSamples;
        }
        _live.Clear();
        if (_wasInSpeech)
        {
            _wasInSpeech = false;
            Speaking?.Invoke(false);
        }
        if (_sessionId is null) return;

        var id = _sessionId;
        var session = _session;
        var seconds = (_streamSamples - _sessionStartSample) / (double)Rate;
        var hasSpeech = _sessionHasSpeech;
        string? audio = null;
        try
        {
            _wav?.Dispose();
            if (_wav is not null && hasSpeech) audio = Path.GetFileName(_wav.Path);
            else if (_wav is not null) TryDelete(_wav.Path);
        }
        catch
        {
            // A recording that can't be closed is still a transcript.
        }
        _wav = null;
        _sessionId = null;
        // After the worker has transcribed what this session still owes.
        Enqueue(() => { SessionEnded?.Invoke(session, id, seconds, audio); return Task.CompletedTask; });
    }

    // ---- worker thread -----------------------------------------------------------------

    private void WorkerLoop()
    {
        try
        {
            foreach (var job in _work.GetConsumingEnumerable(_stop.Token))
            {
                try { job().GetAwaiter().GetResult(); }
                catch (Exception ex) { Problem?.Invoke(Describe(ex)); }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    // ---- helpers -----------------------------------------------------------------------

    private static float Rms(float[] chunk)
    {
        if (chunk.Length == 0) return 0;
        double sum = 0;
        foreach (var s in chunk) sum += s * s;
        var rms = Math.Sqrt(sum / chunk.Length);
        // Speech sits around 0.02–0.2 RMS; spread it over 0..1 on a log scale.
        var db = 20 * Math.Log10(Math.Max(rms, 1e-5));
        return (float)Math.Clamp((db + 60) / 50, 0, 1);
    }

    private static string Describe(Exception ex) => ex switch
    {
        FileNotFoundException f => f.Message,
        DllNotFoundException => "A speech library is missing: " + ex.Message,
        _ => ex.Message,
    };

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* best effort */ }
    }

    public void Dispose()
    {
        try { Pause(); } catch { /* shutting down */ }
        // Let the detector finish the session and the worker save it, briefly.
        _audio.CompleteAdding();
        _detectorThread.Join(TimeSpan.FromSeconds(2));
        _work.CompleteAdding();
        _workerThread.Join(TimeSpan.FromSeconds(5));
        _stop.Cancel();
        _mic.Dispose();
        _detector?.Dispose();
        _wav?.Dispose();
        _pipeline?.Dispose();
    }
}
