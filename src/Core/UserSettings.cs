using System.Text.Json;
using System.Text.Json.Serialization;

namespace UniversalTranslator.Core;

/// <summary>
/// Everything that survives a restart. JSON is the on-disk shape, so the app
/// only has to move this string to and from a file. Fields added after the
/// first release are nullable and filled in by <see cref="Normalized"/>, so an
/// older settings file still loads with sensible values.
/// </summary>
public sealed record UserSettings(
    bool Onboarded,
    ConversationSettings Conversation,
    DisplaySettings? Display = null,
    int? ThinkingPauseSeconds = null,
    int? RetentionHours = null,
    bool? ListenOnOpen = null,
    string? MicrophoneId = null)
{
    public static UserSettings FirstRun { get; } = new UserSettings(false, ConversationSettings.Default).Normalized();

    public DisplaySettings DisplayOrDefault => Display ?? DisplaySettings.Default;

    public int ThinkingPause => ThinkingPauseSeconds ?? Core.ThinkingPause.DefaultSeconds;

    /// <summary>Opening the app is listening (Android's first commitment); can be turned off.</summary>
    public bool ListensOnOpen => ListenOnOpen ?? true;

    public UserSettings Normalized() => this with
    {
        Conversation = Conversation ?? ConversationSettings.Default,
        Display = (Display ?? DisplaySettings.Default).Normalized(),
        ThinkingPauseSeconds = Core.ThinkingPause.Choices.Contains(ThinkingPause) ? ThinkingPause : Core.ThinkingPause.DefaultSeconds,
        ListenOnOpen = ListensOnOpen,
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Missing or malformed JSON is a first run, not an error.</summary>
    public static UserSettings FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return FirstRun;
        try
        {
            var parsed = JsonSerializer.Deserialize<UserSettings>(json, JsonOptions);
            return parsed is null ? FirstRun : parsed.Normalized();
        }
        catch (JsonException)
        {
            return FirstRun;
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}
