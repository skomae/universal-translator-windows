using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>1:1 port of the <c>ConversationDetectTest</c> class in <c>conversation/ConversationTest.kt</c>.</summary>
public class ConversationDetectTests
{
    private static readonly (string, float)[] None = Array.Empty<(string, float)>();

    [Fact]
    public void FrenchComesFromTheSpeechModel()
    {
        Assert.Equal("fr", ConversationDetect.Language("fr", None, "On devrait partir vers six heures.", "en"));
    }

    [Fact]
    public void SpanishComesFromTheTextDetectorWhenTheModelIsSilent()
    {
        var guesses = new[] { ("es", 0.92f), ("fr", 0.04f) };
        Assert.Equal("es", ConversationDetect.Language(null, guesses, "¿Dónde está la estación?", "en"));
    }

    [Fact]
    public void ChineseCharactersAreChineseEvenWhenTheModelSaysEnglish()
    {
        Assert.Equal("zh", ConversationDetect.Language("en", None, "你好，今天过得怎么样？", "en"));
    }

    [Fact]
    public void KanaIsJapanese()
    {
        Assert.Equal("ja", ConversationDetect.Language(null, None, "こんにちは、元気ですか？", "en"));
    }

    [Fact]
    public void EnglishStaysEnglish()
    {
        Assert.Equal("en", ConversationDetect.Language("en", new[] { ("en", 0.99f) }, "See you at six.", "zh"));
    }

    [Fact]
    public void NothingRecognisableFallsBackToEnglish()
    {
        Assert.Equal("en", ConversationDetect.Language(null, None, "…", null));
    }

    [Fact]
    public void ExpectedLanguageIsTheLastResort()
    {
        Assert.Equal("de", ConversationDetect.Language(null, None, "ok", "de"));
    }

    [Fact]
    public void HangulIsKoreanAndCyrillicIsLeftToTheModel()
    {
        Assert.Equal("ko", ConversationDetect.ByScript("안녕하세요"));
        // Cyrillic is shared by Bulgarian, Russian, Ukrainian and Serbian: no guessing.
        Assert.Null(ConversationDetect.ByScript("Привет"));
    }
}
