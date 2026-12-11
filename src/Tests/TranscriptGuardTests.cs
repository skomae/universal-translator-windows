using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>1:1 port of <c>data/TranscriptGuardTest.kt</c>.</summary>
public class TranscriptGuardTests
{
    private static string Words(int n) => string.Join(" ", Enumerable.Range(1, n).Select(i => $"w{i}"));

    [Fact]
    public void ARunawayTranscriptKeepsOnlyWhatTheAudioCouldHold()
    {
        var kept = TranscriptGuard.Clean(Words(200), seconds: 5.0);
        Assert.Equal(TranscriptGuard.MaxWords(5.0), kept.Split(' ').Length);
        Assert.StartsWith("w1 w2 w3", kept);
    }

    [Fact]
    public void APhraseRepeatedBackToBackIsKeptOnce()
    {
        const string phrase = "the cat sat on the mat";
        var text = string.Join(" ", Enumerable.Repeat(phrase, 4));
        Assert.Equal(phrase, TranscriptGuard.Clean(text, seconds: 60.0));
    }

    [Fact]
    public void ALoopWithRealWordsAfterItKeepsThem()
    {
        var text = "this is a test this is a test this is a test and then it stopped";
        Assert.Equal("this is a test and then it stopped", TranscriptGuard.Clean(text, seconds: 60.0));
    }

    [Fact]
    public void RealRepetitionIsLeftAlone()
    {
        var text = "no no no, I said no";
        Assert.Equal(text, TranscriptGuard.Clean(text, seconds: 3.0));
    }

    [Fact]
    public void AThreeWordPhraseRepeatedIsSpeechNotALoop()
    {
        var text = "thank you very thank you very thank you very";
        Assert.Equal(text, TranscriptGuard.Clean(text, seconds: 10.0));
    }

    [Fact]
    public void AShortFastUtteranceIsNotCut()
    {
        var text = "one two three four five six seven eight";
        Assert.Equal(text, TranscriptGuard.Clean(text, seconds: 1.0));
    }

    [Fact]
    public void ANormalTranscriptComesBackByteForByte()
    {
        var text = "First line.\nSecond line, with  double  spaces.";
        Assert.Equal(text, TranscriptGuard.Clean(text, seconds: 10.0));
    }

    [Fact]
    public void TextWithoutSpacesIsNeverCounted()
    {
        var text = string.Concat(Enumerable.Repeat("今天天气很好我们去公园散步吧", 4));
        Assert.Equal(text, TranscriptGuard.Clean(text, seconds: 2.0));
    }

    [Fact]
    public void ARepeatedChinesePhraseIsSpeechNotALoop()
    {
        // The fork's main pair is zh: a repeated characters-only phrase has no
        // word count to judge by, so the loop rule must not touch it either.
        var text = string.Concat(Enumerable.Repeat("你好你好", 6));
        Assert.Equal(text, TranscriptGuard.Clean(text, seconds: 3.0));
    }

    [Fact]
    public void BlankStaysBlank()
    {
        Assert.Equal("", TranscriptGuard.Clean("", seconds: 3.0));
        Assert.Equal("  \n ", TranscriptGuard.Clean("  \n ", seconds: 3.0));
    }
}
