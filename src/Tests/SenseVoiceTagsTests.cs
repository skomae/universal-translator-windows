using UniversalTranslator.Asr;
using Xunit;

namespace UniversalTranslator.Tests;

/// <summary>
/// SenseVoice prefixes its output with bookkeeping tags; the transcript must lose
/// them and the language tag must survive, because it selects the translation engine.
/// </summary>
public class SenseVoiceTagsTests
{
    [Fact]
    public void StripsLeadingLanguageAndEventTags()
    {
        var (text, language) = SenseVoiceTags.Split("<|zh|><|NEUTRAL|><|Speech|><|woitn|>今天天气很好");

        Assert.Equal("今天天气很好", text);
        Assert.Equal("zh", language);
    }

    [Fact]
    public void ReportsEnglish()
    {
        var (text, language) = SenseVoiceTags.Split("<|en|><|HAPPY|><|Speech|><|withitn|>Good morning, everyone.");

        Assert.Equal("Good morning, everyone.", text);
        Assert.Equal("en", language);
    }

    [Fact]
    public void IgnoresNonLanguageTags()
    {
        var (text, language) = SenseVoiceTags.Split("<|BGM|><|NEUTRAL|>singing in the background");

        Assert.Equal("singing in the background", text);
        Assert.Null(language);
    }

    [Fact]
    public void RemovesInlineTagsAndKeepsPlainText()
    {
        var (text, language) = SenseVoiceTags.Split("hello <|zh|> world");

        Assert.Equal("hello  world", text);
        Assert.Null(language);
    }

    [Fact]
    public void HandlesEmptyAndUntaggedOutput()
    {
        Assert.Equal(("", (string?)null), SenseVoiceTags.Split(""));
        Assert.Equal(("你好", "yue"), SenseVoiceTags.Split("<|yue|>你好"));
        Assert.Equal(("no tags at all", null), SenseVoiceTags.Split("no tags at all"));
    }
}
