using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace UniversalTranslator.Audio;

/// <summary>Plays a saved recording, whole or one turn of it. One at a time.</summary>
public sealed class RecordingPlayer : IDisposable
{
    private WaveOutEvent? _output;
    private AudioFileReader? _reader;

    public bool IsPlaying => _output?.PlaybackState == PlaybackState.Playing;

    public event Action? Finished;

    /// <param name="fromMs">Where to start; 0 for the beginning.</param>
    /// <param name="toMs">Where to stop; null for the end.</param>
    public void Play(string path, long fromMs = 0, long? toMs = null)
    {
        Stop();
        _reader = new AudioFileReader(path);
        // A little air either side of a turn, so the first and last syllables aren't clipped.
        var start = TimeSpan.FromMilliseconds(Math.Max(0, fromMs - 250));
        if (start < _reader.TotalTime) _reader.CurrentTime = start;
        ISampleProvider source = _reader;
        if (toMs is { } end && end > fromMs)
        {
            source = new OffsetSampleProvider(_reader) { Take = TimeSpan.FromMilliseconds(end - fromMs + 500) };
        }
        _output = new WaveOutEvent();
        _output.PlaybackStopped += (_, _) => Finished?.Invoke();
        _output.Init(source);
        _output.Play();
    }

    public void Stop()
    {
        var output = _output;
        _output = null;
        output?.Stop();
        output?.Dispose();
        _reader?.Dispose();
        _reader = null;
    }

    public void Dispose() => Stop();
}
