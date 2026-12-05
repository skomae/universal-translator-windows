using UniversalTranslator.Asr;
using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Tests;

/// <summary>
/// sherpa-onnx's .NET result object has no language field, so the app guesses the
/// spoken language from the transcript's script. These are the five languages the
/// SenseVoice model covers, using real output from its test WAVs.
/// </summary>
public class ScriptLanguageHintTests
{
    [Theory]
    [InlineData("The tribal chieftain called for the boy.", "en")]
    [InlineData("开饭时间早上9点至下午5点。", "zh")]
    [InlineData("うちの中学は弁当制で、50円の学校販売のパンを買う。", "ja")]
    [InlineData("조금만 생각을 하면서 살면 훨씬 편할 거야.", "ko")]
    [InlineData("呢几个字都表达唔到我想讲嘅意思。", "zh")]
    [InlineData("", null)]
    [InlineData("12345 ...", null)]
    public void GuessesTheSpokenLanguageFromTheScript(string text, string? expected)
    {
        Assert.Equal(expected, ScriptLanguageHint.Guess(text));
    }

    [Fact]
    public void KanjiAloneIsChineseButKanaMakesItJapanese()
    {
        Assert.Equal("zh", ScriptLanguageHint.Guess("今日天气"));
        Assert.Equal("ja", ScriptLanguageHint.Guess("今日天気です"));
    }

    [Fact]
    public void TheGuessFeedsDecideSoThePipelinePicksBergamotForChineseOnly()
    {
        const string english = "Good morning, everyone.";
        const string chinese = "今天天气很好";

        Assert.Equal("en", LanguageTags.Decide(null, ScriptLanguageHint.Guess(english), english));
        Assert.Equal("zh", LanguageTags.Decide(null, ScriptLanguageHint.Guess(chinese), chinese));

        var chineseLanguage = LanguageTags.Decide(null, ScriptLanguageHint.Guess(chinese), chinese);
        Assert.True(EngineResolver.IsZhEnPair(chineseLanguage!, "en"));
    }
}
