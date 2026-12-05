namespace UniversalTranslator.Core;

/// <summary>Which engine turns text into another language.</summary>
public enum TranslationEngine
{
    /// <summary>
    /// Chinese ↔ English prefers the offline Bergamot engine and falls back to ML Kit;
    /// everything else is ML Kit. On Windows the ML Kit side is a no-op (see
    /// <see cref="EngineResolver"/>), so AUTO resolves to Bergamot whenever it can.
    /// </summary>
    Auto,

    /// <summary>Google ML Kit only. Kept for parity with Android; Windows has no ML Kit.</summary>
    MlKit,

    /// <summary>Bergamot (fully offline, Chinese ↔ English only); every other pair would use ML Kit.</summary>
    Bergamot,
}

/// <summary>
/// Pure engine choice, ported from the top-level functions at the bottom of
/// <c>transcription/EnglishTranslator.kt</c>. The resolver decides which engine
/// a (from, to) pair should use; it does not run anything.
/// </summary>
public static class EngineResolver
{
    /// <summary>
    /// Normalises Cantonese to written Chinese and reports whether the pair is
    /// Chinese ↔ English, the only pair Bergamot can translate.
    /// </summary>
    public static bool IsZhEnPair(string from, string to)
    {
        var a = from == "yue" ? "zh" : from;
        var b = to == "yue" ? "zh" : to;
        return (a == "zh" && b == "en") || (a == "en" && b == "zh");
    }

    /// <summary>
    /// Which engine should attempt a (from,to) translation first. Bergamot is only
    /// chosen when it is selected AND available AND the pair is zh↔en; Auto means
    /// "Bergamot first, with ML Kit as the conceptual fallback" and only for zh↔en.
    /// Everything else resolves to ML Kit.
    /// </summary>
    public static TranslationEngine ResolveEngine(
        string from,
        string to,
        TranslationEngine selected,
        bool bergamotAvailable) => selected switch
    {
        TranslationEngine.Bergamot => IsZhEnPair(from, to) && bergamotAvailable
            ? TranslationEngine.Bergamot
            : TranslationEngine.MlKit,
        TranslationEngine.MlKit => TranslationEngine.MlKit,
        TranslationEngine.Auto => IsZhEnPair(from, to)
            ? TranslationEngine.Auto
            : TranslationEngine.MlKit,
        _ => TranslationEngine.MlKit,
    };
}
