using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>1:1 port of <c>conversation/CaptionLinesTest.kt</c>, plus sentence-splitting parity tests.</summary>
public class CaptionLinesTests
{
    [Fact]
    public void PlainTextIsOneUnlabelledLine()
    {
        Assert.Equal(
            new List<CaptionLines.Line> { new(null, "Hello there. How are you?") },
            CaptionLines.Parse("Hello there. How are you?"));
    }

    [Fact]
    public void SpeakerParagraphsKeepWhoSaidThem()
    {
        var lines = CaptionLines.Parse("Speaker 1: Hello there.\n\nSpeaker 2: Fine, thanks.\n\nSpeaker 1: Good.");
        Assert.Equal(
            new List<CaptionLines.Line>
            {
                new(0, "Hello there."),
                new(1, "Fine, thanks."),
                new(0, "Good."),
            },
            lines);
        Assert.Equal("Speaker 2", lines[1].Label);
    }

    [Fact]
    public void BlankAndEmptyParagraphsAreDropped()
    {
        Assert.Empty(CaptionLines.Parse("  \n\n Speaker 1:  \n\n"));
    }

    [Fact]
    public void TheLastThreeWordsAreStillArriving()
    {
        const string text = "one two three four five";
        Assert.Equal("one two", text[..CaptionLines.SettledLength(text, dense: false)]);
        Assert.Equal(0, CaptionLines.SettledLength("just two", dense: false));
    }

    [Fact]
    public void DenseScriptsCountCharacters()
    {
        const string text = "你今天几点吃完饭";
        Assert.Equal("你今天", text[..CaptionLines.SettledLength(text, dense: true)]);
    }

    // New parity test (the Kotlin suite has no Sentences test, but the code is ported).
    [Fact]
    public void SentencesSplitWhileAbbreviationsStayJoined()
    {
        var line = new CaptionLines.Line(0, "Dr. Smith arrived. He sat down.");
        Assert.Equal(
            new List<CaptionLines.Line>
            {
                new(0, "Dr. Smith arrived."),
                new(0, "He sat down."),
            },
            CaptionLines.Sentences(line));
    }

    [Fact]
    public void ASingleSentenceKeepsItsLine()
    {
        var line = new CaptionLines.Line(1, "Short.");
        var sentences = CaptionLines.Sentences(line);
        Assert.Single(sentences);
        Assert.Same(line, sentences[0]);
    }
}
