using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace UniversalTranslator.Audio;

/// <summary>
/// One-shot microphone recorder: start, speak, stop and get back 16 kHz mono
/// float samples ready for the ASR model. Deliberately simpler than the Android
/// app's continuous VAD recorder (M3 material).
/// </summary>
public sealed class MicRecorder : IDisposable
{
    /// <summary>What SenseVoice/its front-end expects.</summary>
    public const int SampleRate = 16000;

    private readonly List<float> _samples = new();
    private readonly object _gate = new();

    private WasapiCapture? _capture;
    private WaveFormat? _captureFormat;
    private bool _disposed;

    public bool IsRecording { get; private set; }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsRecording) return;

        lock (_gate) _samples.Clear();

        var capture = new WasapiCapture();
        // Shared-mode WASAPI runs with AutoConvertPcm | SrcDefaultQuality, so we can
        // ask for exactly the format the recognizer wants and skip resampling.
        capture.WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 1);
        try
        {
            StartCapture(capture);
        }
        catch (Exception)
        {
            // Some drivers refuse an unconvertible format. Capture in the device's
            // mix format instead and resample ourselves.
            capture.DataAvailable -= OnDataAvailable;
            capture.Dispose();
            capture = new WasapiCapture();
            StartCapture(capture);
        }

        _capture = capture;
        IsRecording = true;
    }

    private void StartCapture(WasapiCapture capture)
    {
        _captureFormat = capture.WaveFormat; // set before the capture thread can fire
        capture.DataAvailable += OnDataAvailable;
        capture.StartRecording();
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        var format = _captureFormat;
        if (format is null || e.BytesRecorded == 0) return;

        var chunk = Decode(e.Buffer, e.BytesRecorded, format);
        lock (_gate) _samples.AddRange(chunk);
    }

    /// <summary>Stops capture and returns the whole recording as 16 kHz mono floats.</summary>
    public async Task<float[]> StopAsync()
    {
        var capture = _capture;
        _capture = null;
        IsRecording = false;
        if (capture is null) return Array.Empty<float>();

        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        capture.RecordingStopped += (_, _) => stopped.TrySetResult();
        try
        {
            capture.StopRecording();
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The device stopped responding; keep whatever audio already arrived.
        }
        finally
        {
            capture.DataAvailable -= OnDataAvailable;
            capture.Dispose();
        }

        lock (_gate)
        {
            var result = _samples.ToArray();
            _samples.Clear();
            return result;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _capture?.StopRecording(); } catch { /* teardown is best-effort */ }
        _capture?.Dispose();
        _capture = null;
        IsRecording = false;
    }

    /// <summary>Bytes (mix format) → mono floats at <see cref="SampleRate"/>.</summary>
    private static float[] Decode(byte[] buffer, int byteCount, WaveFormat format)
    {
        var channels = Math.Max(1, format.Channels);
        var bytesPerSample = Math.Max(1, format.BitsPerSample / 8);
        var frameBytes = channels * bytesPerSample;
        var frames = byteCount / frameBytes;
        if (frames == 0) return Array.Empty<float>();

        var mono = new float[frames];
        var isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat;
        for (var frame = 0; frame < frames; frame++)
        {
            var sum = 0f;
            for (var channel = 0; channel < channels; channel++)
            {
                var offset = (frame * channels + channel) * bytesPerSample;
                sum += isFloat
                    ? BitConverter.ToSingle(buffer, offset)
                    : BitConverter.ToInt16(buffer, offset) / 32768f;
            }
            mono[frame] = sum / channels;
        }

        return format.SampleRate == SampleRate ? mono : Resample(mono, format.SampleRate, SampleRate);
    }

    /// <summary>Linear-interpolation resample; only used by the mix-format fallback.</summary>
    private static float[] Resample(float[] input, int fromRate, int toRate)
    {
        if (input.Length == 0 || fromRate <= 0 || fromRate == toRate) return input;

        var count = (int)Math.Round(input.Length * (double)toRate / fromRate);
        if (count <= 0) return Array.Empty<float>();

        var output = new float[count];
        var step = (double)fromRate / toRate;
        for (var i = 0; i < count; i++)
        {
            var position = i * step;
            var left = (int)position;
            if (left >= input.Length) left = input.Length - 1;
            var right = Math.Min(left + 1, input.Length - 1);
            var fraction = position - left;
            output[i] = (float)(input[left] * (1 - fraction) + input[right] * fraction);
        }
        return output;
    }
}
