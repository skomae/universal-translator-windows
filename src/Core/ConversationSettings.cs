namespace UniversalTranslator.Core;

/// <summary>
/// One language pair the transcript can work in. <see cref="Id"/> is what the
/// settings file stores; <see cref="From"/> may be <c>"*"</c> when the pair
/// means "whatever is spoken, into <see cref="To"/>".
/// </summary>
public sealed record LanguagePair(
    string Id,
    string From,
    string To,
    string Label,
    string Detail,
    bool OfflineTwoWay)
{
    /// <summary>Whether this pair is the Chinese ↔ English one Bergamot can do offline.</summary>
    public bool IsChineseEnglish => From is "zh" or "yue" && To == "en" && OfflineTwoWay;
}

/// <summary>
/// The pairs offered in settings and onboarding. Chinese ↔ English comes first
/// because it is the only pair with a fully offline engine in this build;
/// everything else is listed but honest about needing a network engine.
/// </summary>
public static class LanguagePairs
{
    public const string ChineseEnglishId = "zh-en";
    public const string AnyIntoEnglishId = "any-en";

    /// <summary>
    /// The special case the user asked for: one dedicated choice for zh↔en,
    /// because Bergamot only carries that pair offline.
    /// </summary>
    public static LanguagePair ChineseEnglish { get; } = new(
        ChineseEnglishId,
        "zh",
        "en",
        "Chinese and English",
        "Both directions, fully offline with Bergamot.",
        OfflineTwoWay: true);

    public static LanguagePair AnyIntoEnglish { get; } = new(
        AnyIntoEnglishId,
        "*",
        "en",
        "Every language into English",
        "Only Chinese translates offline in this build; other languages need a network engine.",
        OfflineTwoWay: false);

    public static IReadOnlyList<LanguagePair> All { get; } = new[] { ChineseEnglish, AnyIntoEnglish };

    public static LanguagePair ById(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? ChineseEnglish;
}

/// <summary>
/// What the conversation is translating with: the engine choice and the pair.
/// Stored in settings and read by the pipeline for every turn.
/// </summary>
public sealed record ConversationSettings(TranslationEngine Engine, string PairId)
{
    public LanguagePair Pair => LanguagePairs.ById(PairId);

    public static ConversationSettings Default { get; } =
        new(TranslationEngine.Auto, LanguagePairs.ChineseEnglishId);

    public ConversationSettings With(TranslationEngine? engine = null, string? pairId = null) =>
        this with { Engine = engine ?? Engine, PairId = pairId ?? PairId };
}
