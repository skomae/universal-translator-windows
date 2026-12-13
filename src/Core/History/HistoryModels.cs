using System.Text.Json;
using System.Text.Json.Serialization;

namespace UniversalTranslator.Core.History;

/// <summary>One saved turn of a conversation.</summary>
public sealed record SavedTurn(
    string Original,
    string? Language,
    string? Translation,
    string? Target,
    string? Romanization,
    long StartMs,
    long EndMs);

/// <summary>
/// One listening stretch, saved: its turns, when it happened, and whether it is
/// pinned (shown first) or starred (its recording is kept by retention). Same
/// meaning as Android's <c>Note.pinned</c> / <c>Note.starred</c>.
/// </summary>
public sealed record Conversation(
    string Id,
    long CreatedAt,
    double DurationSeconds,
    string? AudioFileName,
    IReadOnlyList<SavedTurn> Turns,
    bool Pinned = false,
    long? PinnedAt = null,
    bool Starred = false,
    long? StarredAt = null,
    string? Title = null)
{
    /// <summary>A short title: the user's, else the first thing said.</summary>
    public string DisplayTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Title)) return Title!;
            var first = Turns.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t.Original));
            if (first is null) return "(nothing said)";
            var text = !string.IsNullOrWhiteSpace(first.Translation) && first.Target == "en" ? first.Translation! : first.Original;
            return text.Length <= 60 ? text : text[..57].TrimEnd() + "…";
        }
    }

    /// <summary>The languages heard, in order of first appearance.</summary>
    public IReadOnlyList<string> Languages =>
        Turns.Select(t => t.Language).Where(l => l != null).Select(l => l!).Distinct().ToList();
}

/// <summary>
/// A pinned phrase. Shape shared with Android's <c>pins.json</c>: it keeps its
/// own copy of the text, so it survives its conversation being deleted.
/// </summary>
public sealed record PhrasePin(
    string Id,
    string? NoteId,
    int? TurnIndex,
    string Original,
    string? Language,
    string? Translation,
    string? Target,
    string? Romanization,
    long PinnedAt)
{
    /// <summary>
    /// Same words, pinned once (Android's rule): original and translation
    /// compared ignoring case and whitespace, in either order.
    /// </summary>
    public bool SameWords(string original, string? translation)
    {
        var a = Key(Original);
        var b = Key(Translation);
        var x = Key(original);
        var y = Key(translation);
        return (a == x && b == y) || (a == y && b == x);
    }

    private static string Key(string? s) =>
        string.Concat((s ?? string.Empty).Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();

    /// <summary>
    /// The pin's romanisation: pinyin of whichever side is not in Latin letters,
    /// the original first, as Android stores it.
    /// </summary>
    public static string? RomanizationFor(string original, string? translation, Func<string, string?> reading)
    {
        if (Core.LanguageTags.ContainsHan(original)) return Core.CopyFormats.ReadingLine(original, reading);
        if (translation is not null && Core.LanguageTags.ContainsHan(translation)) return Core.CopyFormats.ReadingLine(translation, reading);
        return null;
    }
}

/// <summary>JSON shapes on disk (camelCase, as Android writes them).</summary>
public static class HistoryJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);

    /// <summary>Missing or damaged files read as nothing, never as a crash.</summary>
    public static T? Read<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<T>(json, Options); }
        catch (JsonException) { return null; }
    }
}

/// <summary>
/// The rules for the history list: order, search, retention. Pure, so the
/// store and the view share one definition.
/// </summary>
public static class HistoryRules
{
    /// <summary>Pinned first (most recently pinned on top), then newest first.</summary>
    public static IReadOnlyList<Conversation> Ordered(IEnumerable<Conversation> all) =>
        all.OrderByDescending(c => c.Pinned)
           .ThenByDescending(c => c.Pinned ? c.PinnedAt ?? 0 : 0)
           .ThenByDescending(c => c.CreatedAt)
           .ToList();

    /// <summary>
    /// Every term must appear in the conversation's text (original, translation,
    /// romanisation or title); "quoted phrases" match as written; case and
    /// accents are ignored. The same rule as Android's note search.
    /// </summary>
    public static bool Matches(Conversation c, string query)
    {
        var terms = Terms(query);
        if (terms.Count == 0) return true;
        var haystack = Fold(string.Join("\n", c.Turns.SelectMany(t => new[] { t.Original, t.Translation, t.Romanization })
            .Append(c.Title).Where(s => s != null)));
        var joined = Fold(string.Concat(c.Turns.Select(t => t.Romanization).Where(s => s != null))).Replace(" ", string.Empty);
        return terms.All(t => haystack.Contains(t) || (joined.Length > 0 && joined.Contains(t.Replace(" ", string.Empty))));
    }

    public static bool Matches(PhrasePin p, string query)
    {
        var terms = Terms(query);
        if (terms.Count == 0) return true;
        var haystack = Fold(string.Join("\n", new[] { p.Original, p.Translation, p.Romanization }.Where(s => s != null)));
        // Toneless pinyin typed without spaces ("nihao") finds "nǐ hǎo".
        var joined = p.Romanization is null ? string.Empty : Fold(p.Romanization).Replace(" ", string.Empty);
        return terms.All(t => haystack.Contains(t) || (joined.Length > 0 && joined.Contains(t.Replace(" ", string.Empty))));
    }

    public static IReadOnlyList<string> Terms(string query)
    {
        var terms = new List<string>();
        var q = query ?? string.Empty;
        var i = 0;
        while (i < q.Length)
        {
            if (char.IsWhiteSpace(q[i])) { i++; continue; }
            if (q[i] == '"')
            {
                var close = q.IndexOf('"', i + 1);
                var phrase = close < 0 ? q[(i + 1)..] : q[(i + 1)..close];
                if (!string.IsNullOrWhiteSpace(phrase)) terms.Add(Fold(phrase.Trim()));
                i = close < 0 ? q.Length : close + 1;
                continue;
            }
            var end = i;
            while (end < q.Length && !char.IsWhiteSpace(q[end])) end++;
            terms.Add(Fold(q[i..end]));
            i = end;
        }
        return terms;
    }

    /// <summary>Lower case without accents: "Café" and "cafe" match; tone marks fold too (nǐ → ni).</summary>
    public static string Fold(string text)
    {
        var decomposed = text.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString().Normalize(System.Text.NormalizationForm.FormC);
    }

    /// <summary>Retention choices, as Android offers them (hours; null = keep everything, 0 = immediately).</summary>
    public static IReadOnlyList<(string Label, int? Hours)> RetentionChoices { get; } = new (string, int?)[]
    {
        ("Off", null), ("Immediately", 0), ("1 hour", 1), ("3 hours", 3), ("1 day", 24), ("1 week", 24 * 7), ("1 month", 24 * 30),
    };

    /// <summary>
    /// Whether a conversation's recording should be deleted now. The transcript
    /// is never deleted by retention; pinned and starred conversations keep their
    /// recording; the conversation being recorded is never touched.
    /// </summary>
    public static bool RecordingExpired(Conversation c, int? retentionHours, long nowMs, string? activeId)
    {
        if (retentionHours is null || c.AudioFileName is null) return false;
        if (c.Id == activeId || c.Pinned || c.Starred) return false;
        var ended = c.CreatedAt + (long)(c.DurationSeconds * 1000);
        return nowMs - ended >= retentionHours.Value * 3_600_000L;
    }

    /// <summary>"Today 14:05", "Yesterday 09:12", or a date.</summary>
    public static string When(long epochMs, DateTimeOffset now)
    {
        var at = DateTimeOffset.FromUnixTimeMilliseconds(epochMs).ToLocalTime();
        var today = now.ToLocalTime().Date;
        var time = at.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        if (at.Date == today) return "Today " + time;
        if (at.Date == today.AddDays(-1)) return "Yesterday " + time;
        return at.ToString(at.Year == today.Year ? "MMM d, HH:mm" : "MMM d yyyy, HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    }
}
