using UniversalTranslator.Core.History;
using Xunit;

namespace UniversalTranslator.Tests;

public class HistoryTests
{
    private static Conversation Conv(string id, long created, bool pinned = false, long? pinnedAt = null, bool starred = false,
        string? audio = "a.wav", params SavedTurn[] turns) =>
        new(id, created, 60, audio, turns, pinned, pinnedAt, starred);

    private static SavedTurn T(string original, string lang, string? translation = null, string? target = "en") =>
        new(original, lang, translation, target, null, 0, 1000);

    [Fact]
    public void PinnedComeFirstMostRecentlyPinnedOnTopThenNewest()
    {
        var list = HistoryRules.Ordered(new[]
        {
            Conv("old", 1), Conv("new", 5), Conv("pinA", 2, true, 10), Conv("pinB", 3, true, 20),
        });
        Assert.Equal(new[] { "pinB", "pinA", "new", "old" }, list.Select(c => c.Id));
    }

    [Fact]
    public void SearchNeedsEveryTermIgnoresCaseAndAccentsAndKeepsQuotedPhrases()
    {
        var c = Conv("1", 1, turns: new[] { T("我们去银行吧", "zh", "Let's go to the bank"), T("Café au lait", "fr", "Coffee with milk") });
        Assert.True(HistoryRules.Matches(c, "bank cafe"));
        Assert.True(HistoryRules.Matches(c, "银行"));
        Assert.True(HistoryRules.Matches(c, "\"go to the\""));
        Assert.False(HistoryRules.Matches(c, "\"go the\""));
        Assert.False(HistoryRules.Matches(c, "bank tea"));
        Assert.True(HistoryRules.Matches(c, "   "));
    }

    [Fact]
    public void ToneMarksFoldSoPinyinCanBeTypedPlain()
    {
        var pin = new PhrasePin("p", null, null, "你好", "zh", "Hello", "en", "nǐ hǎo", 1);
        Assert.True(HistoryRules.Matches(pin, "ni hao"));
        Assert.True(HistoryRules.Matches(pin, "hello"));
    }

    [Fact]
    public void RetentionDeletesOnlyOldUnprotectedRecordings()
    {
        const long hour = 3_600_000;
        var now = 100 * hour;
        var old = Conv("old", 0);
        Assert.True(HistoryRules.RecordingExpired(old, 24, now, activeId: null));
        Assert.False(HistoryRules.RecordingExpired(old, null, now, null));
        Assert.False(HistoryRules.RecordingExpired(old with { Pinned = true }, 24, now, null));
        Assert.False(HistoryRules.RecordingExpired(old with { Starred = true }, 24, now, null));
        Assert.False(HistoryRules.RecordingExpired(old, 24, now, activeId: "old"));
        Assert.False(HistoryRules.RecordingExpired(old with { AudioFileName = null }, 24, now, null));
        Assert.False(HistoryRules.RecordingExpired(Conv("recent", now - hour), 24, now, null));
        Assert.True(HistoryRules.RecordingExpired(Conv("recent", now - hour), 0, now + 60_000, null));
    }

    [Fact]
    public void PinsUseAndroidsCamelCaseShape()
    {
        var pin = new PhrasePin("id1", "note1", 2, "你好", "zh", "Hello", "en", "nǐ hǎo", 1234);
        var json = HistoryJson.Write(new[] { pin });
        foreach (var key in new[] { "\"id\"", "\"noteId\"", "\"turnIndex\"", "\"original\"", "\"language\"", "\"translation\"", "\"target\"", "\"romanization\"", "\"pinnedAt\"" })
            Assert.Contains(key, json);
        var back = HistoryJson.Read<PhrasePin[]>(json)!;
        Assert.Equal(pin, back[0]);
        Assert.Null(HistoryJson.Read<PhrasePin[]>("{ broken"));
    }

    [Fact]
    public void TitleIsTheFirstThingSaidInEnglishWhenThereIsOne()
    {
        Assert.Equal("Hello", Conv("1", 1, turns: T("你好", "zh", "Hello")).DisplayTitle);
        Assert.Equal("(nothing said)", Conv("1", 1).DisplayTitle);
        Assert.EndsWith("…", Conv("1", 1, turns: T(new string('a', 100), "en", null, "zh")).DisplayTitle);
    }
}

public class PinRuleTests
{
    [Fact]
    public void SameWordsIgnoreCaseWhitespaceAndOrder()
    {
        var pin = new PhrasePin("p", null, null, "你好", "zh", "Hello there", "en", "nǐ hǎo", 1);
        Assert.True(pin.SameWords("你好", "hello  there"));
        Assert.True(pin.SameWords("Hello there", "你 好"));
        Assert.False(pin.SameWords("你好", "Hi"));
    }

    [Fact]
    public void RomanizationIsThePinyinOfTheNonLatinSideOriginalFirst()
    {
        string? R(string c) => c switch { "你" => "nǐ", "好" => "hǎo", _ => null };
        Assert.Equal("nǐ hǎo", PhrasePin.RomanizationFor("你好", "Hello", R));
        Assert.Equal("nǐ hǎo", PhrasePin.RomanizationFor("Hello", "你好", R));
        Assert.Null(PhrasePin.RomanizationFor("Bonjour", "Hello", R));
    }

    [Fact]
    public void TonelessPinyinWithoutSpacesFindsThePin()
    {
        var pin = new PhrasePin("p", null, null, "你好", "zh", "Hello", "en", "nǐ hǎo", 1);
        Assert.True(HistoryRules.Matches(pin, "nihao"));
        Assert.False(HistoryRules.Matches(pin, "nihaoma"));
    }
}
