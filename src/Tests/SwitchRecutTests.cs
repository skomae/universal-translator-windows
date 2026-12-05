using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>1:1 port of the <c>ConfusableLanguagesTest</c> and <c>SwitchRecutTest</c> classes in <c>conversation/SwitchRecutTest.kt</c>.</summary>
public class ConfusableLanguagesTests
{
    [Fact]
    public void SpanishAndPortugueseAreSiblings()
    {
        Assert.True(ConfusableLanguages.Siblings("es", "pt"));
        Assert.True(ConfusableLanguages.Siblings("pt", "es"));
    }

    [Fact]
    public void SerbianCroatianAndBosnianAreSiblings()
    {
        Assert.True(ConfusableLanguages.Siblings("sr", "hr"));
        Assert.True(ConfusableLanguages.Siblings("hr", "bs"));
        Assert.True(ConfusableLanguages.Siblings("sr", "bs"));
    }

    [Fact]
    public void GermanAndFrenchAreNot()
    {
        Assert.False(ConfusableLanguages.Siblings("de", "fr"));
        Assert.False(ConfusableLanguages.Siblings("en", "es"));
    }

    [Fact]
    public void ALanguageIsNotItsOwnSibling()
    {
        Assert.False(ConfusableLanguages.Siblings("es", "es"));
    }
}

public class SwitchRecutTests
{
    private const int SampleRate = 16_000;

    private static float[] Tone(float seconds)
    {
        var samples = new float[(int)(seconds * SampleRate)];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (float)Math.Sin(2 * Math.PI * 220 * i / SampleRate) * 0.3f;
        return samples;
    }

    private static float[] Silence(float seconds) => new float[(int)(seconds * SampleRate)];

    private static float[] Union()
    {
        var tone = Tone(1f);
        var silence = Silence(0.35f);
        var tail = Tone(1f);
        var result = new float[tone.Length + silence.Length + tail.Length];
        tone.CopyTo(result, 0);
        silence.CopyTo(result, tone.Length);
        tail.CopyTo(result, tone.Length + silence.Length);
        return result;
    }

    private static SwitchRecut Recut(List<SwitchRecut.Hearing> hearings) =>
        new((_, _) =>
        {
            var first = hearings.Count > 0 ? hearings[0] : null;
            if (first != null) hearings.RemoveAt(0);
            return first;
        });

    private const int Join = (int)(1.15f * 16_000);

    [Fact]
    public void AConfusableNeighbourKeepsTheLanguageItHeard()
    {
        var split = Recut(new List<SwitchRecut.Hearing>
        {
            new("hoje eu me chamo", "pt"),
            new("introduce yourself", "en"),
        }).Split(Union(), Join, previousLanguage: "es", newLanguage: "en", syllables: 8, newDurationSeconds: 1f);

        Assert.NotNull(split);
        Assert.Equal("pt", split!.LeftLanguage);
        Assert.Equal("en", split.RightLanguage);
    }

    [Fact]
    public void ADistantLanguageDoesNotOverrideWhatWasAsked()
    {
        var split = Recut(new List<SwitchRecut.Hearing>
        {
            new("bonjour", "fr"),
            new("hello", "en"),
        }).Split(Union(), 1_150 * 16, previousLanguage: "de", newLanguage: "en", syllables: 2, newDurationSeconds: 1f);

        Assert.NotNull(split);
        Assert.Equal("de", split!.LeftLanguage);
    }

    [Fact]
    public void EmptyHalvesAreRefused()
    {
        var split = Recut(new List<SwitchRecut.Hearing>
        {
            new("", "es"),
            new("hola", "es"),
        }).Split(Union(), Join, previousLanguage: "es", newLanguage: "es", syllables: 2, newDurationSeconds: 1f);

        Assert.Null(split);
    }
}
