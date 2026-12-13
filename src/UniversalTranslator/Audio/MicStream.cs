using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace UniversalTranslator.Audio;

/// <summary>Where listening gets its audio: the microphone, or a file in tests and probes.</summary>
public interface IAudioSource : IDisposable
{
    /// <summary>Raised with each block of 16 kHz mono audio.</summary>
    event Action<float[]>? Chunk;

    /// <summary>Raised when the source ends by itself (device gone); null for a clean end.</summary>
    event Action<Exception?>? Stopped;

    string? DeviceName { get; }

    void Start(string? deviceId = null);

    void Stop();
}

/// <summary>
/// Continuous microphone capture: once started it hands every block of audio
/// to <see cref="Chunk"/> as 16 kHz mono floats, on the capture thread, until
/// stopped. Shared-mode WASAPI converts to 16 kHz mono for us; a driver that
/// refuses is captured in its mix format and downmixed/resampled here.
///
/// If the device disappears (a headset unplugged), capture stops with an error;
/// <see cref="Stopped"/> reports it so the listener can restart on the new
/// default device instead of recording silence.
/// </summary>
public sealed class MicStream : IAudioSource
{
    /// <summary>What SenseVoice and the voice detector expect.</summary>
    public const int SampleRate = 16000;

    private readonly object _gate = new();
    private WasapiCapture? _capture;
    private WaveFormat? _captureFormat;
    private bool _disposed;

    /// <summary>Raised on the capture thread with each block of 16 kHz mono audio.</summary>
    public event Action<float[]>? Chunk;

    /// <summary>Raised when capture ends by itself; the exception says why (null for a clean stop).</summary>
    public event Action<Exception?>? Stopped;

    public bool IsRunning { get; private set; }

    /// <summary>Friendly name of the device being recorded, for the status line.</summary>
    public string? DeviceName { get; private set; }

    /// <param name="deviceId">A WASAPI endpoint id, or null for Windows' default microphone.</param>
    public void Start(string? deviceId = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            if (IsRunning) return;

            var device = ResolveDevice(deviceId);
            var capture = device is null ? new WasapiCapture() : new WasapiCapture(device);
            DeviceName = device?.FriendlyName ?? DefaultName();
            capture.WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 1);
            try
            {
                Begin(capture);
            }
            catch (Exception)
            {
                // Some drivers refuse a converted format: take the mix format and convert here.
                Detach(capture);
                capture = device is null ? new WasapiCapture() : new WasapiCapture(device);
                Begin(capture);
            }

            _capture = capture;
            IsRunning = true;
        }
    }

    public void Stop()
    {
        WasapiCapture? capture;
        lock (_gate)
        {
            capture = _capture;
            _capture = null;
            IsRunning = false;
        }
        if (capture is null) return;
        try { capture.StopRecording(); } catch { /* already stopped */ }
        Detach(capture);
    }

    /// <summary>The capture endpoints Windows lists, for the microphone picker.</summary>
    public static IReadOnlyList<(string Id, string Name)> Devices()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            return enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
                .Select(d => (d.ID, d.FriendlyName)).ToList();
        }
        catch
        {
            return Array.Empty<(string, string)>();
        }
    }

    private static string? DefaultName()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            return enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications).FriendlyName;
        }
        catch
        {
            return null;
        }
    }

    private static MMDevice? ResolveDevice(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var device = enumerator.GetDevice(id);
            return device.State == DeviceState.Active ? device : null;
        }
        catch
        {
            // Unplugged since it was chosen: Windows' default takes over, as on Android.
            return null;
        }
    }

    private void Begin(WasapiCapture capture)
    {
        _captureFormat = capture.WaveFormat;
        capture.DataAvailable += OnData;
        capture.RecordingStopped += OnStopped;
        capture.StartRecording();
    }

    private void Detach(WasapiCapture capture)
    {
        capture.DataAvailable -= OnData;
        capture.RecordingStopped -= OnStopped;
        capture.Dispose();
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        var format = _captureFormat;
        if (format is null || e.BytesRecorded == 0) return;
        var chunk = Decode(e.Buffer, e.BytesRecorded, format);
        if (chunk.Length > 0) Chunk?.Invoke(chunk);
    }

    private void OnStopped(object? sender, StoppedEventArgs e)
    {
        bool unexpected;
        lock (_gate)
        {
            unexpected = IsRunning && ReferenceEquals(sender, _capture);
            if (unexpected)
            {
                _capture = null;
                IsRunning = false;
            }
        }
        if (!unexpected) return;
        if (sender is WasapiCapture c) Detach(c);
        Stopped?.Invoke(e.Exception);
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
    }

    /// <summary>Bytes (capture format) → mono floats at <see cref="SampleRate"/>.</summary>
    internal static float[] Decode(byte[] buffer, int byteCount, WaveFormat format)
    {
        var channels = Math.Max(1, format.Channels);
        var bytesPerSample = Math.Max(1, format.BitsPerSample / 8);
        var frameBytes = channels * bytesPerSample;
        var frames = byteCount / frameBytes;
        if (frames == 0) return Array.Empty<float>();

        var isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat
            || (format is WaveFormatExtensible ext && ext.SubFormat == NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);
        var mono = new float[frames];
        for (var frame = 0; frame < frames; frame++)
        {
            var sum = 0f;
            for (var channel = 0; channel < channels; channel++)
            {
                var offset = (frame * channels + channel) * bytesPerSample;
                sum += isFloat ? BitConverter.ToSingle(buffer, offset)
                    : bytesPerSample == 2 ? BitConverter.ToInt16(buffer, offset) / 32768f
                    : bytesPerSample == 4 ? BitConverter.ToInt32(buffer, offset) / 2147483648f
                    : 0f;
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
            var left = Math.Min((int)position, input.Length - 1);
            var right = Math.Min(left + 1, input.Length - 1);
            var fraction = position - left;
            output[i] = (float)(input[left] * (1 - fraction) + input[right] * fraction);
        }
        return output;
    }
}
