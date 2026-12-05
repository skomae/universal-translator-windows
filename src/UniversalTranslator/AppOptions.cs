namespace UniversalTranslator;

/// <summary>
/// Where the models live. Everything is fetched at run time by
/// <c>native/fetch_models.sh</c> (or <c>.ps1</c>) and never committed.
/// </summary>
public sealed record AppOptions(string ModelsRoot)
{
    /// <summary>Tarball root from <c>sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17.tar.bz2</c>.</summary>
    public const string SenseVoiceFolder = "sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17";

    public string AsrModelDir => Path.Combine(ModelsRoot, "asr", SenseVoiceFolder);

    public string BergamotDir => Path.Combine(ModelsRoot, "bergamot");

    public string ZhEnConfig => Path.Combine(BergamotDir, "config.zhen.yml");

    /// <summary>The other direction, so the dedicated Chinese English pair really is two-way.</summary>
    public string EnZhConfig => Path.Combine(BergamotDir, "config.enzh.yml");

    /// <summary>
    /// <c>UNIVERSAL_TRANSLATOR_MODELS</c> wins; otherwise <c>models/</c> next to the
    /// executable, then <c>models/</c> in the working directory (the repo-root layout).
    /// </summary>
    public static AppOptions FromEnvironment()
    {
        var configured = Environment.GetEnvironmentVariable("UNIVERSAL_TRANSLATOR_MODELS");
        if (!string.IsNullOrWhiteSpace(configured)) return new AppOptions(configured);

        var besideExe = Path.Combine(AppContext.BaseDirectory, "models");
        if (Directory.Exists(besideExe)) return new AppOptions(besideExe);

        return new AppOptions(Path.Combine(Environment.CurrentDirectory, "models"));
    }
}
