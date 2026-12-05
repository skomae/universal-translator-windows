using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>
/// The Android suite has no LanguageTags test; these lock down the behaviours the
/// ported call sites rely on (tag normalisation and the Han-vs-Japanese tie-break).
/// </summary>
public class LanguageTagsTests
{
    [Theory]
    [InlineData("<|zh|>", "zh")]
    [InlineData("  ZH  ", "zh")]
    [InlineData("yue", "yue")]
    [InlineData("en", "en")]
    public void FromModelStripsTagMarkersAndNormalises(string raw, string expected)
    {
        Assert.Equal(expected, LanguageTags.FromModel(raw));
    }

    [Theory]
    [InlineData("und")]
    [InlineData("nospeech")]
    [InlineData("english")]
    [InlineData("e")]
    [InlineData("")]
    [InlineData(null)]
    public void FromModelRejectsNonCodes(string? raw)
    {
        Assert.Null(LanguageTags.FromModel(raw));
    }

    [Fact]
    public void IsEnglishOnlyMatchesEn()
    {
        Assert.True(LanguageTags.IsEnglish("en"));
        Assert.False(LanguageTags.IsEnglish("EN"));
        Assert.False(LanguageTags.IsEnglish("fr"));
        Assert.False(LanguageTags.IsEnglish(null));
    }

    [Fact]
    public void DecidePrefersTheModelTag()
    {
        Assert.Equal("fr", LanguageTags.Decide("fr", "es", "bonjour"));
    }

    [Fact]
    public void DecideFallsBackToTheTextGuess()
    {
        Assert.Equal("es", LanguageTags.Decide(null, "es-CO", "hola"));
    }

    [Fact]
    public void HanWithoutKanaIsChinese()
    {
        Assert.Equal("zh", LanguageTags.Decide("en", null, "你好"));
        Assert.Equal("zh", LanguageTags.Decide(null, null, "東京"));
    }

    [Fact]
    public void KanaBlocksTheChineseOverride()
    {
        Assert.Equal("ja", LanguageTags.Decide("ja", null, "日本語です"));
    }

    [Fact]
    public void CantoneseIsNotOverriddenToChinese()
    {
        Assert.Equal("yue", LanguageTags.Decide("yue", null, "你好"));
    }

    [Fact]
    public void ScriptChecks()
    {
        Assert.True(LanguageTags.ContainsHan("你好"));
        Assert.False(LanguageTags.ContainsHan("こんにちは"));
        Assert.True(LanguageTags.ContainsKana("こんにちは"));
        Assert.True(LanguageTags.ContainsKana("コンニチハ"));
        Assert.True(LanguageTags.IsEastAsianScript("안녕하세요"));
        Assert.False(LanguageTags.IsEastAsianScript("hello"));
    }

    [Fact]
    public void KatakanaDominantFlagsMisheardForeignSpeech()
    {
        Assert.True(LanguageTags.KatakanaDominant("コンニチハ"));
        Assert.False(LanguageTags.KatakanaDominant("こんにちは"));
        Assert.False(LanguageTags.KatakanaDominant("東京"));
    }

    [Fact]
    public void HasNonLatinLettersIgnoresAccentedLatin()
    {
        Assert.True(LanguageTags.HasNonLatinLetters("你好"));
        Assert.False(LanguageTags.HasNonLatinLetters("café"));
        Assert.False(LanguageTags.HasNonLatinLetters("hello"));
    }

    [Fact]
    public void DisplayNameSpecialCasesChinese()
    {
        Assert.Equal("Mandarin Chinese", LanguageTags.DisplayName("zh"));
        Assert.Equal("Cantonese", LanguageTags.DisplayName("yue"));
        Assert.Equal("French", LanguageTags.DisplayName("fr"));
    }
}
