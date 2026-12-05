using UniversalTranslator.Core;

namespace UniversalTranslator.ViewModels;

/// <summary>A spoken language offered in the long-press sheet and settings.</summary>
public sealed record LanguageOption(string Code, string Label)
{
    public static IReadOnlyList<LanguageOption> All { get; } = new[]
    {
        new LanguageOption("zh", LanguageTags.DisplayName("zh")),
        new LanguageOption("en", LanguageTags.DisplayName("en")),
        new LanguageOption("ja", LanguageTags.DisplayName("ja")),
        new LanguageOption("ko", LanguageTags.DisplayName("ko")),
        new LanguageOption("yue", LanguageTags.DisplayName("yue")),
        new LanguageOption("fr", LanguageTags.DisplayName("fr")),
        new LanguageOption("es", LanguageTags.DisplayName("es")),
        new LanguageOption("de", LanguageTags.DisplayName("de")),
    };

    public static LanguageOption For(string? code) =>
        All.FirstOrDefault(o => o.Code == code) ?? All[0];
}
