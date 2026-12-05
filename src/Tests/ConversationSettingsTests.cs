using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Tests;

/// <summary>
/// The dedicated Chinese English pair and the settings JSON that carries it.
/// </summary>
public class ConversationSettingsTests
{
    [Fact]
    public void DefaultPairIsTheOfflineChineseEnglishOne()
    {
        var settings = ConversationSettings.Default;

        Assert.Equal(LanguagePairs.ChineseEnglishId, settings.PairId);
        Assert.Equal(TranslationEngine.Auto, settings.Engine);
        Assert.True(settings.Pair.IsChineseEnglish);
        Assert.True(settings.Pair.OfflineTwoWay);
        Assert.Equal("zh", settings.Pair.From);
        Assert.Equal("en", settings.Pair.To);
    }

    [Fact]
    public void ChineseEnglishIsTwoWayButEnglishOnlyIsNot()
    {
        Assert.True(EngineResolver.IsZhEnPair(LanguagePairs.ChineseEnglish.From, LanguagePairs.ChineseEnglish.To));
        Assert.True(EngineResolver.IsZhEnPair(LanguagePairs.ChineseEnglish.To, LanguagePairs.ChineseEnglish.From));
        Assert.False(LanguagePairs.AnyIntoEnglish.IsChineseEnglish);
        Assert.Equal("en", LanguagePairs.AnyIntoEnglish.To);
    }

    [Fact]
    public void PairsAreListedWithTheOfflineOneFirst()
    {
        Assert.Same(LanguagePairs.ChineseEnglish, LanguagePairs.All[0]);
        Assert.Contains(LanguagePairs.All, p => p.Id == LanguagePairs.AnyIntoEnglishId);
    }

    [Fact]
    public void UnknownPairIdsFallBackInsteadOfThrowing()
    {
        Assert.Same(LanguagePairs.ChineseEnglish, LanguagePairs.ById("nope"));
        Assert.Same(LanguagePairs.ChineseEnglish, LanguagePairs.ById(null));
    }

    [Fact]
    public void WithChangesOneFieldAndKeepsTheOther()
    {
        var changed = ConversationSettings.Default.With(engine: TranslationEngine.Bergamot);

        Assert.Equal(TranslationEngine.Bergamot, changed.Engine);
        Assert.Equal(LanguagePairs.ChineseEnglishId, changed.PairId);
        Assert.Equal(TranslationEngine.Auto, ConversationSettings.Default.Engine);
    }
}

/// <summary>Persistence: first run, round trip, and malformed files.</summary>
public class UserSettingsTests
{
    [Fact]
    public void FirstRunIsNotOnboardedAndUsesTheDefaultPair()
    {
        var settings = UserSettings.FirstRun;

        Assert.False(settings.Onboarded);
        Assert.Equal(ConversationSettings.Default, settings.Conversation);
    }

    [Fact]
    public void JsonRoundTripsTheEngineAsANameAndThePairId()
    {
        var settings = new UserSettings(
            Onboarded: true,
            Conversation: new ConversationSettings(TranslationEngine.Bergamot, LanguagePairs.AnyIntoEnglishId));

        var json = settings.ToJson();
        var parsed = UserSettings.FromJson(json);

        Assert.Contains("\"Bergamot\"", json);
        Assert.Equal(settings, parsed);
        Assert.True(parsed.Onboarded);
        Assert.Equal(LanguagePairs.AnyIntoEnglishId, parsed.Conversation.PairId);
    }

    [Fact]
    public void EmptyOrMalformedJsonIsAFirstRun()
    {
        Assert.Equal(UserSettings.FirstRun, UserSettings.FromJson(null));
        Assert.Equal(UserSettings.FirstRun, UserSettings.FromJson(""));
        Assert.Equal(UserSettings.FirstRun, UserSettings.FromJson("{ not json"));
    }

    [Fact]
    public void AnUnknownPairInTheFileStillResolvesToChineseEnglish()
    {
        var parsed = UserSettings.FromJson("{\"Onboarded\":true,\"Conversation\":{\"Engine\":\"Auto\",\"PairId\":\"xx-yy\"}}");

        Assert.True(parsed.Onboarded);
        Assert.True(parsed.Conversation.Pair.IsChineseEnglish);
    }
}
