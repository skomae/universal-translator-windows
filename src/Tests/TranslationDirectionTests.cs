using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Tests;

/// <summary>
/// The two-way Chinese English pair translates in whichever direction the
/// speech came from; one-way pairs only ever aim at their target.
/// </summary>
public class TranslationDirectionTests
{
    private static readonly LanguagePair ZhEn = LanguagePairs.ChineseEnglish;
    private static readonly LanguagePair AnyEn = LanguagePairs.AnyIntoEnglish;

    [Fact]
    public void ChineseGoesToEnglish() =>
        Assert.Equal("en", TranslationDirection.Destination(ZhEn, "zh"));

    [Fact]
    public void EnglishComesBackToChineseOnTheTwoWayPair() =>
        Assert.Equal("zh", TranslationDirection.Destination(ZhEn, "en"));

    [Fact]
    public void OtherLanguagesOnTheTwoWayPairStillAimForEnglish() =>
        Assert.Equal("en", TranslationDirection.Destination(ZhEn, "ja"));

    [Fact]
    public void CantoneseOnTheTwoWayPairAimsForEnglish() =>
        Assert.Equal("en", TranslationDirection.Destination(ZhEn, "yue"));

    [Fact]
    public void EnglishOnAnyIntoEnglishIsAlreadyTheTarget() =>
        Assert.Null(TranslationDirection.Destination(AnyEn, "en"));

    [Fact]
    public void ChineseOnAnyIntoEnglishGoesToEnglish() =>
        Assert.Equal("en", TranslationDirection.Destination(AnyEn, "zh"));

    [Fact]
    public void JapaneseOnAnyIntoEnglishGoesToEnglish() =>
        Assert.Equal("en", TranslationDirection.Destination(AnyEn, "ja"));
}