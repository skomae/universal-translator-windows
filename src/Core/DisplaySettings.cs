namespace UniversalTranslator.Core;

/// <summary>How the conversation window is laid out. Same choices as Android's <c>ConversationLayout</c>.</summary>
public enum ConversationLayout
{
    /// <summary>English big, the original small underneath, newest at the bottom. The default.</summary>
    Subtitle,
    /// <summary>Two halves, the far one upside down: a tablet or 2-in-1 laid flat between two people.</summary>
    FaceToFace,
    /// <summary>One column per language, both reading the same way.</summary>
    SideBySide,
    /// <summary>Original, pinyin and translation together, for following along yourself.</summary>
    Transcript,
}

public enum AppTheme { System, Light, Dark, Black }

/// <summary>Everything about how the conversation looks.</summary>
public sealed record DisplaySettings(ConversationLayout Layout, double TextSize, AppTheme Theme)
{
    public const double MinTextSize = 14;
    public const double MaxTextSize = 96;
    public const double DefaultTextSize = 26;

    public static DisplaySettings Default { get; } = new(ConversationLayout.Subtitle, DefaultTextSize, AppTheme.System);

    public DisplaySettings Normalized() => this with
    {
        TextSize = TextSize <= 0 ? DefaultTextSize : Math.Clamp(TextSize, MinTextSize, MaxTextSize),
    };

    /// <summary>Ctrl+= / Ctrl+-: about 10 % a step, so it feels even from small to huge.</summary>
    public DisplaySettings Bigger() => this with { TextSize = Math.Min(MaxTextSize, Math.Round(TextSize * 1.1)) };

    public DisplaySettings Smaller() => this with { TextSize = Math.Max(MinTextSize, Math.Round(TextSize / 1.1)) };

    public DisplaySettings NextLayout() => this with
    {
        Layout = (ConversationLayout)(((int)Layout + 1) % Enum.GetValues<ConversationLayout>().Length),
    };

    public static string Label(ConversationLayout layout) => layout switch
    {
        ConversationLayout.Subtitle => "Subtitles",
        ConversationLayout.FaceToFace => "Across, top / bottom",
        ConversationLayout.SideBySide => "Side by side",
        ConversationLayout.Transcript => "Transcript",
        _ => layout.ToString(),
    };

    public static string Hint(ConversationLayout layout) => layout switch
    {
        ConversationLayout.Subtitle => "English first, the original small underneath.",
        ConversationLayout.FaceToFace => "Lay a tablet or 2-in-1 flat between you: the far half is upside down, in their language.",
        ConversationLayout.SideBySide => "One column per language, for a wide screen you both look at.",
        ConversationLayout.Transcript => "Original, pinyin and translation together, for following along yourself.",
        _ => string.Empty,
    };

    public static string Label(AppTheme theme) => theme switch
    {
        AppTheme.System => "System",
        AppTheme.Light => "Light",
        AppTheme.Dark => "Dark",
        AppTheme.Black => "Pure black (OLED)",
        _ => theme.ToString(),
    };
}
