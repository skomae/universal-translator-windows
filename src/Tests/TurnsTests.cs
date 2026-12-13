using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Tests;

/// <summary>Same cases as Android's TurnsTest, HeldTurnTest, StageTest and SessionCutTest.</summary>
public class TurnsTests
{
    private const int Sr = 16_000;

    private static Turns.Previous Turn(string language, long end, string text = "hello", int session = 1) =>
        new(session, language, text, end);

    [Fact]
    public void ShortPauseSameLanguageContinuesTheTurn()
    {
        var previous = Turn("en", 16_000);
        Assert.True(Turns.Continues(previous, 1, "en", 32_000, Sr));
        Assert.False(Turns.Continues(previous, 1, "zh", 32_000, Sr));
        Assert.False(Turns.Continues(previous, 1, "en", 16_000 * 4, Sr));
        Assert.False(Turns.Continues(previous, 2, "en", 32_000, Sr));
        Assert.False(Turns.Continues(Turn("en", 16_000, new string('x', 300)), 1, "en", 20_000, Sr));
        Assert.False(Turns.Continues(null, 1, "en", 20_000, Sr));
    }

    [Fact]
    public void AHeldTurnCanBePickedUpAfterALongPause()
    {
        var previous = Turn("en", Sr, "So I was thinking we could");
        var start = Sr + (long)(3.4 * Sr);
        Assert.False(Turns.Continues(previous, 1, "en", start, Sr));
        Assert.True(Turns.Continues(previous, 1, "en", start, Sr, maxGapSeconds: 5.0));
        Assert.False(Turns.Continues(previous, 1, "en", Sr + 6 * Sr, Sr, maxGapSeconds: 5.0));
        Assert.Equal(5, ThinkingPause.MaxGapSeconds(held: true, 5));
        Assert.Equal(Turns.MaxGapSeconds, ThinkingPause.MaxGapSeconds(held: false, 8));
    }

    [Theory]
    [InlineData("Maybe meet near the station around six?")]
    [InlineData("Seven works.")]
    [InlineData("七点可以吗？")]
    [InlineData("He said \"no.\"")]
    [InlineData("ok")]
    [InlineData("yes please")]
    [InlineData("好的")]
    [InlineData("So.")]
    [InlineData("")]
    public void FinishedSentencesAreNotHeld(string text) => Assert.False(Turns.LooksUnfinished(text));

    [Theory]
    [InlineData("So I was thinking we could")]
    [InlineData("Six is a bit early, I have to first,")]
    [InlineData("六点有点早，我得先")]
    [InlineData("Do you know that noodle place...")]
    [InlineData("I went there and.")]
    [InlineData("我想去那家面馆，然后。")]
    public void UnfinishedSentencesAreHeld(string text) => Assert.True(Turns.LooksUnfinished(text));

    [Fact]
    public void JoinSpacesLatinButNotChinese()
    {
        Assert.Equal("你好。我很好", Turns.Join("你好。", "我很好"));
        Assert.Equal("Hello there", Turns.Join("Hello", "there"));
        Assert.Equal("there", Turns.Join("", "there"));
    }

    [Fact]
    public void ThinkingPauseDrains()
    {
        Assert.Equal(1, ThinkingPause.Remaining(1000, 5, 1000));
        Assert.Equal(0.5, ThinkingPause.Remaining(1000, 5, 3500), 3);
        Assert.Equal(0, ThinkingPause.Remaining(1000, 5, 9000));
        Assert.Equal(0, ThinkingPause.Remaining(1000, 0, 1000));
    }
}

public class SessionCutTests
{
    [Fact] public void ALongQuietAfterALongSessionCuts() =>
        Assert.True(SessionCut.ShouldCut(50, 600, 20, busy: false, hasSpeech: true));

    [Fact] public void AShortQuietDoesNot() =>
        Assert.False(SessionCut.ShouldCut(30, 600, 20, busy: false, hasSpeech: true));

    [Fact] public void AShortSessionStaysOne() =>
        Assert.False(SessionCut.ShouldCut(120, 60, 10, busy: false, hasSpeech: true));

    [Fact] public void NotWhileWorkIsOwed() =>
        Assert.False(SessionCut.ShouldCut(120, 900, 30, busy: true, hasSpeech: true));

    [Fact] public void TheMemoryCeilingCutsEvenWhenBusy() =>
        Assert.True(SessionCut.ShouldCut(0, 900, 601, busy: true, hasSpeech: true));

    [Fact] public void SilenceAloneNeverMakesAnEmptySession()
    {
        Assert.False(SessionCut.ShouldCut(0, 1, 1, busy: false, hasSpeech: false));
        Assert.False(SessionCut.ShouldCut(2000, 2000, 30, busy: false, hasSpeech: false));
    }

    [Fact] public void TheCeilingIsExact()
    {
        Assert.True(SessionCut.MaxBufferedSeconds <= 600);
        Assert.True(SessionCut.ShouldCut(0, 4000, SessionCut.MaxBufferedSeconds, busy: false, hasSpeech: true));
        Assert.False(SessionCut.ShouldCut(0, 4000, SessionCut.MaxBufferedSeconds - 1, busy: false, hasSpeech: true));
    }
}
