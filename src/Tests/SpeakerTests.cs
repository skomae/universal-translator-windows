using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>1:1 port of the <c>SpeakerClusteringTest</c> class in <c>conversation/ConversationTest.kt</c>.</summary>
public class SpeakerClusteringTests
{
    private readonly Random _random = new(7);

    /// <summary>A voice: a fixed direction plus per-utterance noise, like real embeddings.</summary>
    private float[] Voice() => Enumerable.Range(0, 192).Select(_ => _random.NextSingle() * 2 - 1).ToArray();

    private float[] Utterance(float[] voice, float noise = 0.6f) =>
        voice.Select(x => x + noise * (_random.NextSingle() * 2 - 1)).ToArray();

    [Fact]
    public void SeparatesTwoVoicesTakingTurns()
    {
        var clustering = new SpeakerClustering();
        var a = Voice();
        var b = Voice();
        var ids = Enumerable.Range(0, 20).Select(i => clustering.Assign(Utterance(i % 2 == 0 ? a : b))).ToList();

        Assert.Equal(2, clustering.SpeakerCount);
        Assert.All(ids.Where((_, i) => i % 2 == 0), id => Assert.Equal(ids[0], id));
        Assert.All(ids.Where((_, i) => i % 2 == 1), id => Assert.Equal(ids[1], id));
        Assert.NotEqual(ids[0], ids[1]);
    }

    [Fact]
    public void NeverMoreThanTheMaximum()
    {
        var clustering = new SpeakerClustering(maxSpeakers: 3);
        for (var i = 0; i < 10; i++) clustering.Assign(Voice());
        Assert.Equal(3, clustering.SpeakerCount);
    }

    [Fact]
    public void LanguageNudgesABorderlineUtterance()
    {
        var a = new float[4];
        a[0] = 1f;
        var b = new float[4];
        b[1] = 1f;
        var clustering = new SpeakerClustering(threshold: 0.45f, languageBonus: 0.06f);

        Assert.Equal(0, clustering.Assign(a, "en"));
        Assert.Equal(1, clustering.Assign(b, "zh"));
        // Equally close to both; the language decides.
        var between = new[] { 1f, 1f, 0f, 0f };
        Assert.Equal(1, clustering.Assign(between, "zh"));
    }
}

/// <summary>1:1 port of <c>conversation/SpeakerTranscriptTest.kt</c>.</summary>
public class SpeakerTranscriptTests
{
    private static readonly float[] Alice = { 1f, 0f, 0f };
    private static readonly float[] AliceAgain = { 0.9f, 0.1f, 0f };
    private static readonly float[] Bob = { 0f, 1f, 0f };

    [Fact]
    public void OneVoiceReadsLikeAPlainNote()
    {
        var t = new SpeakerTranscript();
        t.Add("Hello there.", Alice);
        t.Add("How are you?", AliceAgain);
        Assert.Equal("Hello there. How are you?", t.Text);
        Assert.Equal(1, t.SpeakerCount);
    }

    [Fact]
    public void ASecondVoiceStartsLabelledParagraphs()
    {
        var t = new SpeakerTranscript();
        t.Add("Hello there.", Alice);
        t.Add("How are you?", AliceAgain);
        t.Add("Fine, thanks.", Bob);
        t.Add("Good to hear.", Alice);
        Assert.Equal(
            "Speaker 1: Hello there. How are you?\n\nSpeaker 2: Fine, thanks.\n\nSpeaker 1: Good to hear.",
            t.Text);
    }

    [Fact]
    public void APieceWithoutAFingerprintStaysWithTheSpeakerBeforeIt()
    {
        var t = new SpeakerTranscript();
        t.Add("Hi.", null); // before any voice: belongs to the first one heard
        t.Add("Hello there.", Alice);
        t.Add("Yes.", Bob);
        t.Add("Right.", null);
        Assert.Equal("Speaker 1: Hi. Hello there.\n\nSpeaker 2: Yes. Right.", t.Text);
    }

    [Fact]
    public void BlankTextAndNoFingerprintsChangeNothing()
    {
        var t = new SpeakerTranscript();
        t.Add("  ", Alice);
        t.Add("Just me.", null);
        t.Add("Still me.", null);
        Assert.Equal("Just me. Still me.", t.Text);
        Assert.Equal(0, t.SpeakerCount);
    }
}
