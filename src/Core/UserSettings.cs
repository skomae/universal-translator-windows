using System.Text.Json;
using System.Text.Json.Serialization;

namespace UniversalTranslator.Core;

/// <summary>
/// Everything that survives a restart: whether onboarding has been seen and the
/// conversation settings. JSON is the on-disk shape, so the app only has to
/// move this string to and from a file.
/// </summary>
public sealed record UserSettings(bool Onboarded, ConversationSettings Conversation)
{
    public static UserSettings FirstRun { get; } = new(false, ConversationSettings.Default);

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
            if (parsed is null) return FirstRun;
            return parsed with { Conversation = parsed.Conversation ?? ConversationSettings.Default };
        }
        catch (JsonException)
        {
            return FirstRun;
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}
