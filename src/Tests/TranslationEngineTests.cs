using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>
/// 1:1 port of <c>transcription/BergamotEngineTest.kt</c>. Engine resolution is a pure
/// function, so the choice is tested without the native Bergamot library or Android.
/// The ML Kit branch is kept only as a parity value: on Windows it is never executed.
/// </summary>
public class TranslationEngineTests
{
    [Fact]
    public void ZhToEnWithBergamotSelectedResolvesToBergamot()
    {
        Assert.Equal(TranslationEngine.Bergamot, EngineResolver.ResolveEngine("zh", "en", TranslationEngine.Bergamot, true));
        Assert.Equal(TranslationEngine.Bergamot, EngineResolver.ResolveEngine("en", "zh", TranslationEngine.Bergamot, true));
    }

    [Fact]
    public void NonChinesePairWithBergamotSelectedFallsBackToMlKit()
    {
        Assert.Equal(TranslationEngine.MlKit, EngineResolver.ResolveEngine("en", "es", TranslationEngine.Bergamot, true));
        Assert.Equal(TranslationEngine.MlKit, EngineResolver.ResolveEngine("fr", "en", TranslationEngine.Bergamot, true));
    }

    [Fact]
    public void BergamotSelectedButUnavailableFallsBackToMlKit()
    {
        Assert.Equal(TranslationEngine.MlKit, EngineResolver.ResolveEngine("zh", "en", TranslationEngine.Bergamot, false));
    }

    [Fact]
    public void MlKitSelectedAlwaysUsesMlKit()
    {
        Assert.Equal(TranslationEngine.MlKit, EngineResolver.ResolveEngine("zh", "en", TranslationEngine.MlKit, true));
        Assert.Equal(TranslationEngine.MlKit, EngineResolver.ResolveEngine("en", "es", TranslationEngine.MlKit, true));
    }

    [Fact]
    public void AutoUsesMlKitForNonChineseAndAutoForChinese()
    {
        Assert.Equal(TranslationEngine.MlKit, EngineResolver.ResolveEngine("en", "es", TranslationEngine.Auto, true));
        Assert.Equal(TranslationEngine.Auto, EngineResolver.ResolveEngine("zh", "en", TranslationEngine.Auto, true));
    }

    [Fact]
    public void CantoneseNormalisesToChineseForThePairCheck()
    {
        Assert.Equal(TranslationEngine.Bergamot, EngineResolver.ResolveEngine("yue", "en", TranslationEngine.Bergamot, true));
        Assert.Equal(TranslationEngine.Bergamot, EngineResolver.ResolveEngine("en", "yue", TranslationEngine.Bergamot, true));
        Assert.Equal(TranslationEngine.Auto, EngineResolver.ResolveEngine("yue", "en", TranslationEngine.Auto, true));
    }

    [Fact]
    public void IsZhEnPairOnlyMatchesChineseAndEnglish()
    {
        Assert.True(EngineResolver.IsZhEnPair("zh", "en"));
        Assert.True(EngineResolver.IsZhEnPair("en", "zh"));
        Assert.True(EngineResolver.IsZhEnPair("yue", "en"));
        Assert.False(EngineResolver.IsZhEnPair("zh", "zh"));
        Assert.False(EngineResolver.IsZhEnPair("en", "fr"));
    }
}
