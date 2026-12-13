namespace UniversalTranslator;

/// <summary>
/// Where the models live. Everything is fetched at run time by
/// <c>native/fetch_models.sh</c> (or <c>.ps1</c>) and never committed; the
/// release bundle ships the same tree beside the exe.
/// </summary>
public sealed record AppOptions(string ModelsRoot)
{
    /// <summary>Tarball root from <c>sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17.tar.bz2</c>.</summary>
    public const string SenseVoiceFolder = "sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17";

    /// <summary>
    /// Flat folder the release bundle uses (<c>models/asr/sensevoice/</c>): the
    /// fetch scripts copy just <c>model.int8.onnx</c> + <c>tokens.txt</c> here so
    /// the zip does not carry the archive's folder name or the fp32 model.
    /// </summary>
    public const string SenseVoiceShortFolder = "sensevoice";

    /// <summary>Candidate ASR folders, best first. Both layouts stay supported.</summary>
    public IReadOnlyList<string> AsrModelDirs => new[]
    {
        Path.Combine(ModelsRoot, "asr", SenseVoiceShortFolder),
        Path.Combine(ModelsRoot, "asr", SenseVoiceFolder),
    };

    /// <summary>The ASR folder that actually holds a SenseVoice model, else the first that exists.</summary>
    public string AsrModelDir =>
        AsrModelDirs.FirstOrDefault(HasSenseVoiceModel)
        ?? AsrModelDirs.FirstOrDefault(Directory.Exists)
        ?? AsrModelDirs[0];

    /// <summary>Silero voice-activity detector (~2 MB), the same file Android bundles.</summary>
    public string VadModelPath => Path.Combine(ModelsRoot, "vad", "silero_vad.onnx");

    public string BergamotDir => Path.Combine(ModelsRoot, "bergamot");

    public string ZhEnConfig => Path.Combine(BergamotDir, "config.zhen.yml");

    /// <summary>The other direction, so the dedicated Chinese English pair really is two-way.</summary>
    public string EnZhConfig => Path.Combine(BergamotDir, "config.enzh.yml");

    /// <summary>
    /// <c>UNIVERSAL_TRANSLATOR_MODELS</c> wins; otherwise <c>models\</c> next to
    /// the executable (the shipped zip layout), then <c>models\</c> in the
    /// working directory (running from the repo root).
    /// </summary>
    public static AppOptions FromEnvironment()
    {
        var configured = Environment.GetEnvironmentVariable("UNIVERSAL_TRANSLATOR_MODELS");
        if (!string.IsNullOrWhiteSpace(configured)) return new AppOptions(configured);

        var besideExe = Path.Combine(AppPaths.ExeDirectory, "models");
        if (Directory.Exists(besideExe)) return new AppOptions(besideExe);

        return new AppOptions(Path.Combine(Environment.CurrentDirectory, "models"));
    }

    private static bool HasSenseVoiceModel(string dir) =>
        File.Exists(Path.Combine(dir, "model.int8.onnx")) || File.Exists(Path.Combine(dir, "model.onnx"));
}
