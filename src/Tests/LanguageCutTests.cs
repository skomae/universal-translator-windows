using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>1:1 port of <c>conversation/LanguageCutTest.kt</c>.</summary>
public class LanguageCutTests
{
    private const int SampleRate = 16_000;

    private static float[] Tone(float seconds, float amplitude = 0.3f)
    {
        var samples = new float[(int)(seconds * SampleRate)];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (float)Math.Sin(2 * Math.PI * 220 * i / SampleRate) * amplitude;
        return samples;
    }

    private static float[] Silence(float seconds) => new float[(int)(seconds * SampleRate)];

    private static float[] Concat(params float[][] parts)
    {
        var result = new float[parts.Sum(p => p.Length)];
        var at = 0;
        foreach (var part in parts)
        {
            Array.Copy(part, 0, result, at, part.Length);
            at += part.Length;
        }

        return result;
    }

    [Fact]
    public void CutsInTheSilenceBetweenTwoPhrases()
    {
        var audio = Concat(Tone(1f), Silence(0.4f), Tone(1f));
        var cut = LanguageCut.Find(audio, 0.5f);
        Assert.True(cut != null && cut.Quiet);
        var at = cut!.Index / (float)SampleRate;
        Assert.True(at is >= 0.95f and <= 1.45f, $"cut at {at}");
    }

    [Fact]
    public void FindsASilenceAwayFromTheGuess()
    {
        // The guess points too early; the real pause is at 1.5 s.
        var audio = Concat(Tone(1.5f), Silence(0.3f), Tone(1f));
        var cut = LanguageCut.Find(audio, 0.55f);
        var at = cut!.Index / (float)SampleRate;
        Assert.True(at is >= 1.45f and <= 1.85f, $"cut at {at}");
    }

    [Fact]
    public void WithoutAPauseItStillReturnsAPlausibleCut()
    {
        var audio = Tone(2f);
        var cut = LanguageCut.Find(audio, 0.5f);
        Assert.True(cut != null);
        var at = cut!.Index / (float)SampleRate;
        Assert.True(at is >= 0.7f and <= 1.3f, $"cut at {at}");
    }

    [Fact]
    public void TooShortToCut()
    {
        Assert.Null(LanguageCut.Find(Tone(0.02f), 0.5f));
    }

    [Fact]
    public void SyllablesCountVowelGroupsAndIdeographs()
    {
        Assert.Equal(2, LanguageCut.Syllables("hello"));
        Assert.Equal(2, LanguageCut.Syllables("中文"));
        Assert.Equal(2, LanguageCut.Syllables("Привет"));
        Assert.Equal(4, LanguageCut.Syllables("konnichiwa"));
        Assert.Equal(1, LanguageCut.Syllables(""));
    }
}
