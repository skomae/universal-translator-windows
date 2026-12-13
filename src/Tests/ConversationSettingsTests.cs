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
            Conversation: new ConversationSettings(TranslationEngine.Bergamot, LanguagePairs.AnyIntoEnglishId)).Normalized();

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

    [Fact]
    public void AnOlderSettingsFileGetsTheNewDefaults()
    {
        var parsed = UserSettings.FromJson("{\"Onboarded\":true,\"Conversation\":{\"Engine\":\"Auto\",\"PairId\":\"zh-en\"}}");

        Assert.Equal(DisplaySettings.Default, parsed.Display);
        Assert.Equal(ThinkingPause.DefaultSeconds, parsed.ThinkingPause);
        Assert.True(parsed.ListensOnOpen);
        Assert.Null(parsed.RetentionHours);
    }

    [Fact]
    public void DisplaySettingsRoundTripAndClampTheTextSize()
    {
        var settings = UserSettings.FirstRun with
        {
            Display = new DisplaySettings(ConversationLayout.SideBySide, 500, AppTheme.Black),
            ThinkingPauseSeconds = 8,
            RetentionHours = 24,
        };

        var parsed = UserSettings.FromJson(settings.ToJson());

        Assert.Equal(ConversationLayout.SideBySide, parsed.DisplayOrDefault.Layout);
        Assert.Equal(AppTheme.Black, parsed.DisplayOrDefault.Theme);
        Assert.Equal(DisplaySettings.MaxTextSize, parsed.DisplayOrDefault.TextSize);
        Assert.Equal(8, parsed.ThinkingPause);
        Assert.Equal(24, parsed.RetentionHours);
    }

    [Fact]
    public void AThinkingPauseAndroidDoesNotOfferFallsBackToTheDefault()
    {
        var parsed = (UserSettings.FirstRun with { ThinkingPauseSeconds = 7 }).Normalized();
        Assert.Equal(ThinkingPause.DefaultSeconds, parsed.ThinkingPause);
    }

    [Fact]
    public void TextSizeStepsStayInRangeAndLayoutsCycle()
    {
        var d = DisplaySettings.Default with { TextSize = DisplaySettings.MaxTextSize };
        Assert.Equal(DisplaySettings.MaxTextSize, d.Bigger().TextSize);
        d = d with { TextSize = DisplaySettings.MinTextSize };
        Assert.Equal(DisplaySettings.MinTextSize, d.Smaller().TextSize);
        Assert.True(DisplaySettings.Default.Bigger().TextSize > DisplaySettings.DefaultTextSize);

        var layout = DisplaySettings.Default;
        var seen = new HashSet<ConversationLayout>();
        for (var i = 0; i < 4; i++) { seen.Add(layout.Layout); layout = layout.NextLayout(); }
        Assert.Equal(4, seen.Count);
        Assert.Equal(ConversationLayout.Subtitle, layout.Layout);
    }
}
