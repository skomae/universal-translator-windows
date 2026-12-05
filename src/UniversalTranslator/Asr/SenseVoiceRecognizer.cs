using SherpaOnnx;
using UniversalTranslator.Audio;

namespace UniversalTranslator.Asr;

public readonly record struct Recognition(string Text, string? Language);

/// <summary>
/// Offline ASR over 16 kHz mono float samples with sherpa-onnx's SenseVoice
/// (zh/en/ja/ko/yue). The config differs from Moonshine: the model goes in
/// <c>ModelConfig.SenseVoice</c> and <c>ModelType</c> must be <c>sense_voice</c>.
/// </summary>
public sealed class SenseVoiceRecognizer : IDisposable
{
    private readonly OfflineRecognizer _recognizer;

    public SenseVoiceRecognizer(string modelDir)
    {
        var model = FirstExisting(modelDir, "model.int8.onnx", "model.onnx")
            ?? throw new FileNotFoundException(
                $"SenseVoice model not found in {modelDir}. Run native/fetch_models.sh (or fetch_models.ps1).");
        var tokens = Path.Combine(modelDir, "tokens.txt");
        if (!File.Exists(tokens))
            throw new FileNotFoundException($"tokens.txt not found in {modelDir}.");

        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = MicRecorder.SampleRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.SenseVoice = new OfflineSenseVoiceModelConfig
        {
            Model = model,
            Language = "auto",                 // let the model tag the language
            UseInverseTextNormalization = 1,
        };
        config.ModelConfig.Tokens = tokens;
        config.ModelConfig.ModelType = "sense_voice";
        config.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount, 2, 4);
        config.ModelConfig.Debug = 0;
        config.DecodingMethod = "greedy_search";

        _recognizer = new OfflineRecognizer(config);
    }

    /// <summary>Transcribes one utterance. Call from a worker thread.</summary>
    public Recognition Transcribe(float[] samples)
    {
        if (samples.Length == 0) return new Recognition(string.Empty, null);

        using var stream = _recognizer.CreateStream();
        stream.AcceptWaveform(MicRecorder.SampleRate, samples);
        _recognizer.Decode(stream);

        var (text, language) = SenseVoiceTags.Split(stream.Result?.Text);
        return new Recognition(text, language);
    }

    public void Dispose() => _recognizer.Dispose();

    private static string? FirstExisting(string dir, params string[] names)
    {
        foreach (var name in names)
        {
            var path = Path.Combine(dir, name);
            if (File.Exists(path)) return path;
        }
        return null;
    }
}
