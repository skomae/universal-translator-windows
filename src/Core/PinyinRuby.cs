using System.Text;
using System.Text.RegularExpressions;

namespace UniversalTranslator.Core;

/// <summary>
/// Pinyin lined up above each Chinese character.
///
/// A pinyin line under a sentence can only be matched to the characters by counting, which
/// is exactly what a learner cannot do yet. One syllable over its own character ties the
/// sound to the shape, which is the point of the line.
///
/// The sentence's pinyin arrives as syllables separated by spaces, one per Chinese character,
/// so the first syllable belongs to the first character and so on. Latin words, digits and
/// punctuation keep their place without a syllable above them.
///
/// Port of <c>com.voicepad.app.conversation.PinyinRuby</c>.
/// </summary>
public static class PinyinRuby
{
    /// <summary>One column: the characters to show, and what to show above them (null for none).</summary>
    public sealed record Piece(string Text, string? Pinyin);

    private static readonly char[] SyllableTrim =
    {
        ',', '.', '!', '?', ';', ':', '。', '，', '！', '？', '、',
    };

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    /// <summary>
    /// Splits <paramref name="text"/> and <paramref name="pinyin"/> into columns. When the
    /// syllable count doesn't match the character count, <paramref name="perCharacter"/> is
    /// asked for a reading of each character instead, and the result is only usable if some
    /// readings come back.
    /// </summary>
    public static List<Piece> Rows(
        string text,
        string? pinyin,
        Func<string, string?>? perCharacter = null)
    {
        perCharacter ??= _ => null;

        var syllables = Whitespace.Split(pinyin ?? string.Empty)
            .Select(s => s.Trim().Trim(SyllableTrim))
            .Where(s => s.Any(char.IsLetter))
            .ToList();

        var characters = SplitCodePoints(text);
        var chinese = characters.Count(IsChinese);
        if (chinese == 0) return new List<Piece> { new(text, null) };

        var aligned = syllables.Count == chinese;
        var pieces = new List<Piece>();
        var index = 0;
        var run = new StringBuilder();

        void Flush()
        {
            if (run.Length > 0)
            {
                pieces.Add(new Piece(run.ToString(), null));
                run.Clear();
            }
        }

        foreach (var character in characters)
        {
            if (IsChinese(character))
            {
                Flush();
                pieces.Add(new Piece(character, aligned ? syllables[index] : perCharacter(character)));
                index++;
            }
            else
            {
                run.Append(character);
                if (character.Length > 0 && char.IsWhiteSpace(character[0])) Flush();
            }
        }

        Flush();
        return pieces;
    }

    /// <summary>Whether <paramref name="pieces"/> carries at least one syllable, so ruby is worth drawing.</summary>
    public static bool Usable(IEnumerable<Piece> pieces) => pieces.Any(p => p.Pinyin != null);

    public static bool IsChinese(string character)
    {
        if (character.Length == 0) return false;
        var code = char.ConvertToUtf32(character, 0);
        return code is >= 0x4E00 and <= 0x9FFF
            or >= 0x3400 and <= 0x4DBF
            or >= 0xF900 and <= 0xFAFF;
    }

    private static List<string> SplitCodePoints(string text)
    {
        var result = new List<string>(text.Length);
        foreach (var rune in text.EnumerateRunes()) result.Add(rune.ToString());
        return result;
    }
}
