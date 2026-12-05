using System.Text;
using System.Text.RegularExpressions;

namespace UniversalTranslator.Core;

/// <summary>
/// Splits a note's text into the paragraphs the caption view shows, reading the
/// speaker labels <c>SpeakerTranscript</c> writes ("Speaker 2: …").
/// Port of <c>com.voicepad.app.conversation.CaptionLines</c>.
/// </summary>
public static class CaptionLines
{
    /// <summary>One paragraph: who said it (0-based speaker index, null when unlabelled) and what.</summary>
    public sealed record Line(int? Speaker, string Text)
    {
        public string? Label => Speaker is { } speaker ? SpeakerTranscript.Label(speaker) : null;
    }

    private static readonly Regex LabelPattern = new(@"^Speaker (\d+):\s*", RegexOptions.Compiled);
    private static readonly Regex ParagraphBreak = new(@"\n\s*\n", RegexOptions.Compiled);

    public static List<Line> Parse(string text)
    {
        var lines = new List<Line>();
        foreach (var raw in ParagraphBreak.Split(text))
        {
            var paragraph = raw.Trim();
            if (paragraph.Length == 0) continue;

            var match = LabelPattern.Match(paragraph);
            var number = match.Success ? ParseIntOrNull(match.Groups[1].Value) : null;
            Line line;
            if (match.Success && number is >= 1)
            {
                line = new Line(number - 1, paragraph[(match.Index + match.Length)..].Trim());
            }
            else
            {
                line = new Line(null, paragraph);
            }

            if (line.Text.Length > 0) lines.Add(line);
        }

        return lines;
    }

    /// <summary>
    /// Breaks a paragraph into sentences so the caption view can headline just the
    /// last thing said: people talk for minutes without a paragraph break, and the
    /// whole paragraph as the headline would keep every word on screen at once.
    /// Abbreviations that end in a mark but are not a sentence ("Dr.") stay joined.
    /// </summary>
    public static List<Line> Sentences(Line line)
    {
        var text = line.Text;
        var output = new List<string>();
        var current = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            current.Append(c);
            var ends = c is '.' or '!' or '?' or '…' or '。' or '！' or '？';
            var boundary = i == text.Length - 1 || char.IsWhiteSpace(text[i + 1]);
            // "Dr." or "e.g" have no inner space; a real sentence nearly always does.
            var longEnough = current.ToString().Any(char.IsWhiteSpace) || current.Length >= 8;
            if (ends && boundary && longEnough)
            {
                var sentence = current.ToString().Trim();
                if (sentence.Length > 0) output.Add(sentence);
                current.Clear();
            }
        }

        var tail = current.ToString().Trim();
        if (tail.Length > 0) output.Add(tail);

        return output.Count <= 1 ? new List<Line> { line } : output.Select(s => new Line(line.Speaker, s)).ToList();
    }

    /// <summary>
    /// Where the words still arriving begin in <paramref name="text"/>: the last
    /// <paramref name="words"/> words, or for Chinese and Japanese (no spaces) the last
    /// <paramref name="chars"/> characters. Everything before it has settled and is drawn dimmer.
    /// </summary>
    public static int SettledLength(string text, bool dense, int words = 3, int chars = 5)
    {
        if (dense) return Math.Max(0, text.Length - chars);
        var cut = text.Length;
        for (var i = 0; i < words; i++)
        {
            var from = Math.Max(0, cut - 1);
            var found = text.LastIndexOf(' ', from);
            cut = Math.Max(0, found);
        }

        return cut;
    }

    private static int? ParseIntOrNull(string value) =>
        int.TryParse(value, out var number) ? number : null;
}
