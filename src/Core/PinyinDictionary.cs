using System.Text;

namespace UniversalTranslator.Core;

/// <summary>
/// A character → pinyin table for the ruby line. Windows has no ML Kit
/// romanizer, so the app ships the 8105-character table from mozillazg's
/// pinyin-data (MIT) as a text asset and loads it here. Parsing is kept pure so
/// the format can be tested without touching the embedded resource.
/// </summary>
public sealed class PinyinDictionary
{
    private readonly Dictionary<string, string> _readings;

    private PinyinDictionary(Dictionary<string, string> readings) => _readings = readings;

    public static PinyinDictionary Empty { get; } = new(new Dictionary<string, string>());

    public int Count => _readings.Count;

    public string? Reading(string? character)
    {
        if (string.IsNullOrEmpty(character)) return null;
        return _readings.TryGetValue(character, out var reading) ? reading : null;
    }

    /// <summary>
    /// Accepts both source formats: the original <c>U+4E00: yī  # 一</c> lines
    /// and the compact <c>一 yī</c> asset shipped with the app. Comments and
    /// anything unparsable are skipped, so a partially corrupt file still works.
    /// </summary>
    public static PinyinDictionary Parse(IEnumerable<string> lines)
    {
        var readings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in lines)
        {
            var line = StripComment(raw).Trim();
            if (line.Length == 0) continue;

            string character;
            string reading;
            var colon = line.IndexOf(':');
            if (colon > 0 && line.StartsWith("U+", StringComparison.Ordinal))
            {
                var hex = line[2..colon].Trim();
                if (!int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var code))
                    continue;
                if (code < 0 || code > 0x10FFFF) continue;
                character = char.ConvertFromUtf32(code);
                reading = line[(colon + 1)..].Trim();
            }
            else
            {
                var space = line.IndexOf(' ');
                if (space <= 0) continue;
                character = line[..space].Trim();
                reading = line[(space + 1)..].Trim();
            }

            if (character.Length == 0 || reading.Length == 0) continue;
            // One column is one character: a longer first token is not a reading line.
            if (character.EnumerateRunes().Count() != 1) continue;
            if (!reading.Any(char.IsLetter)) continue;
            readings[character] = reading;
        }

        return new PinyinDictionary(readings);
    }

    /// <summary>Pinyin line for <paramref name="text"/>: one syllable per Han character, space separated.</summary>
    public string? Romanize(string text)
    {
        var syllables = new List<string>();
        foreach (var rune in text.EnumerateRunes())
        {
            var character = rune.ToString();
            var reading = Reading(character);
            if (reading is not null) syllables.Add(reading);
        }

        return syllables.Count == 0 ? null : string.Join(' ', syllables);
    }

    private static string StripComment(string line)
    {
        var hash = line.IndexOf('#');
        return hash >= 0 ? line[..hash] : line;
    }
}
