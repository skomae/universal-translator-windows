using SherpaOnnx;
using UniversalTranslator.Audio;

namespace UniversalTranslator.Asr;

/// <summary>One utterance the detector found: its first sample (counted from the start of the stream) and its audio.</summary>
public sealed record Utterance(long Start, float[] Samples)
{
    public long End => Start + Samples.Length;
}

/// <summary>
/// Finds speech in a stream of 16 kHz audio with the Silero voice-activity
/// detector, the same settings as Android's <c>SpeechDetector</c>: a quarter
/// second of silence ends an utterance, and speech longer than 20 s without a
/// pause is split at its quietest point. Not thread-safe: one per stream.
/// </summary>
public sealed class SpeechDetector : IDisposable
{
    private const int Window = 512;

    private readonly VoiceActivityDetector _vad;
    private float[] _leftover = Array.Empty<float>();

    public SpeechDetector(string modelPath)
    {
        if (!File.Exists(modelPath))
            throw new FileNotFoundException($"Voice detector model not found at {modelPath}.", modelPath);

        var config = new VadModelConfig();
        config.SileroVad.Model = modelPath;
        config.SileroVad.Threshold = 0.5f;
        config.SileroVad.MinSilenceDuration = 0.25f;
        config.SileroVad.MinSpeechDuration = 0.25f;
        config.SileroVad.MaxSpeechDuration = 20f;
        config.SileroVad.WindowSize = Window;
        config.SampleRate = MicStream.SampleRate;
        config.NumThreads = 1;
        config.Debug = 0;
        _vad = new VoiceActivityDetector(config, 60);
    }

    /// <summary>True while the detector is inside speech that hasn't ended yet.</summary>
    public bool InSpeech => _vad.IsSpeechDetected();

    /// <summary>
    /// Accepts any amount of audio, passed on in exact 512-sample windows
    /// (larger blocks shift and merge utterances, found on Android).
    /// </summary>
    public List<Utterance> Feed(float[] samples)
    {
        var all = _leftover.Length == 0 ? samples : Concat(_leftover, samples);
        var whole = all.Length / Window * Window;
        var window = new float[Window];
        for (var at = 0; at < whole; at += Window)
        {
            Array.Copy(all, at, window, 0, Window);
            _vad.AcceptWaveform(window);
        }
        _leftover = all[whole..];
        return Drain();
    }

    /// <summary>Ends the stream, returning any utterance still open.</summary>
    public List<Utterance> Flush()
    {
        if (_leftover.Length > 0) _vad.AcceptWaveform(_leftover);
        _leftover = Array.Empty<float>();
        _vad.Flush();
        var result = Drain();
        _vad.Reset();
        return result;
    }

    private List<Utterance> Drain()
    {
        var result = new List<Utterance>();
        while (!_vad.IsEmpty())
        {
            var segment = _vad.Front();
            result.Add(new Utterance(segment.Start, segment.Samples));
            _vad.Pop();
        }
        return result;
    }

    private static float[] Concat(float[] a, float[] b)
    {
        var r = new float[a.Length + b.Length];
        a.CopyTo(r, 0);
        b.CopyTo(r, a.Length);
        return r;
    }

    public void Dispose() => _vad.Dispose();
}
