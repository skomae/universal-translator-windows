using NAudio.CoreAudioApi;
using NAudio.Wave;
using UniversalTranslator.Core;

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
    private float _currentPeak;

    // Room-level measurement for always-on segmentation (voicepad-core room_noise):
    // 50 ms blocks folded into dBFS levels, the last 30 s of them, kept across clips
    // because the room outlives a line.
    private const int RoomBlockSamples = SampleRate / 20; // 800 samples = 50 ms
    private const int MaxRoomBlocks = 600;                // 30 s
    private readonly Queue<double> _roomBlocks = new();
    private readonly List<float> _blockRemainder = new();
    private double _currentBlockDb = double.NaN;

    public bool IsRecording { get; private set; }

    /// <summary>Peak level (0-1) of the most recent audio chunk, for level watchers.</summary>
    public float CurrentPeak => _currentPeak;

    /// <summary>Samples collected so far in the current recording.</summary>
    public int SampleCount
    {
        get { lock (_gate) return _samples.Count; }
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsRecording) return;

        lock (_gate) _samples.Clear();
        _currentPeak = 0;

        try
        {
            using var en = new MMDeviceEnumerator();
            var dev = en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
            Diag.Log($"MicRecorder: default capture dev='{dev.FriendlyName}' id={dev.ID} state={dev.State} " +
                     $"mix={dev.AudioClient.MixFormat}");
        }
        catch (Exception ex)
        {
            Diag.Log($"MicRecorder: device probe failed: {ex.GetType().Name}: {ex.Message}");
        }

        var capture = new WasapiCapture();
        // Shared-mode WASAPI runs with AutoConvertPcm | SrcDefaultQuality, so we can
        // ask for exactly the format the recognizer wants and skip resampling.
        capture.WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 1);
        try
        {
            StartCapture(capture);
            Diag.Log($"MicRecorder: StartCapture OK fmt={capture.WaveFormat}");
        }
        catch (Exception ex)
        {
            Diag.Log($"MicRecorder: first StartCapture threw: {ex}");
            // Some drivers refuse an unconvertible format. Capture in the device's
            // mix format instead and resample ourselves.
            capture.DataAvailable -= OnDataAvailable;
            capture.Dispose();
            capture = new WasapiCapture();
            StartCapture(capture);
            Diag.Log($"MicRecorder: fallback StartCapture OK fmt={capture.WaveFormat}");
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
        _currentPeak = Peak(chunk);
        lock (_gate)
        {
            if (_samples.Count == 0 && chunk.Length > 0)
                Diag.Log($"MicRecorder: first data, {chunk.Length} samples, peak={Peak(chunk):F4}");
            _samples.AddRange(chunk);
            AccumulateRoomBlocks(chunk);
        }
    }

    private static float Peak(float[] s)
    {
        var max = 0f;
        foreach (var v in s) { var a = Math.Abs(v); if (a > max) max = a; }
        return max;
    }

    /// <summary>Level (dBFS) of the most recent completed 50 ms block; NaN before the first.</summary>
    public double CurrentLevelDb
    {
        get { lock (_gate) return _currentBlockDb; }
    }

    /// <summary>
    /// The room's own level in dBFS — the 10th percentile of the last 30 s of block
    /// levels — or null until about 3 s has been heard. Kept across clips: the room
    /// outlives a line.
    /// </summary>
    public double? RoomLevelDb()
    {
        double[] snapshot;
        lock (_gate) snapshot = _roomBlocks.ToArray();
        return RoomNoise.RoomLevelDb(snapshot);
    }

    /// <summary>Fold a decoded chunk into 50 ms blocks and keep the last 30 s of levels.</summary>
    private void AccumulateRoomBlocks(float[] chunk)
    {
        // The caller holds _gate.
        _blockRemainder.AddRange(chunk);
        while (_blockRemainder.Count >= RoomBlockSamples)
        {
            var sum = 0.0;
            for (var i = 0; i < RoomBlockSamples; i++)
            {
                var v = _blockRemainder[i];
                sum += (double)v * v;
            }

            _blockRemainder.RemoveRange(0, RoomBlockSamples);
            var rms = Math.Sqrt(sum / RoomBlockSamples);
            var db = rms > 0 ? Math.Max(20.0 * Math.Log10(rms), -120.0) : -120.0;
            _roomBlocks.Enqueue(db);
            if (_roomBlocks.Count > MaxRoomBlocks) _roomBlocks.Dequeue();
            _currentBlockDb = db;
        }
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
            Diag.Log($"MicRecorder: StopAsync -> {result.Length} samples, peak={Peak(result):F4}");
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
