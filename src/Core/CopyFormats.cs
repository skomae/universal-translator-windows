using System.Text;

namespace UniversalTranslator.Core;

/// <summary>
/// What goes on the clipboard when lines are copied as Chinese, as English, or
/// as Chinese with pinyin over each character (ruby text).
///
/// Ruby is offered twice: HTML <c>&lt;ruby&gt;</c>, which Word, OneNote, Outlook
/// and browsers paste as real pinyin-over-character, and a plain-text form
/// <c>你(nǐ)好(hǎo)</c> for apps that only take text.
/// </summary>
public static class CopyFormats
{
    /// <summary>One line to copy: what was said and its translation.</summary>
    public sealed record Line(string Original, string? Language, string? Translation, string? Target);

    /// <summary>The Chinese side of each line (the original if spoken in Chinese, else a Chinese translation).</summary>
    public static string Chinese(IEnumerable<Line> lines) =>
        JoinLines(lines.Select(l => Side(l, IsChinese)));

    /// <summary>The English side of each line.</summary>
    public static string English(IEnumerable<Line> lines) =>
        JoinLines(lines.Select(l => Side(l, c => c == "en")));

    /// <summary>The Chinese side as <c>你(nǐ)好(hǎo)</c>: each character followed by its reading.</summary>
    public static string PinyinPlain(IEnumerable<Line> lines, Func<string, string?> reading) =>
        JoinLines(lines.Select(l => Side(l, IsChinese)).Where(s => s != null).Select(s => PinyinPlain(s!, reading)));

    public static string PinyinPlain(string text, Func<string, string?> reading)
    {
        var sb = new StringBuilder();
        foreach (var piece in PinyinRuby.Rows(text, PinyinWords.Line(text, reading), reading))
        {
            sb.Append(piece.Text);
            if (piece.Pinyin != null) sb.Append('(').Append(piece.Pinyin).Append(')');
        }
        return sb.ToString();
    }

    /// <summary>The readings of the Chinese characters in <paramref name="text"/>, space-separated ("nǐ hǎo"), or null if none.</summary>
    public static string? ReadingLine(string text, Func<string, string?> reading)
    {
        var syllables = PinyinRuby.Rows(text, PinyinWords.Line(text, reading), reading).Where(p => p.Pinyin != null).Select(p => p.Pinyin!).ToList();
        return syllables.Count == 0 ? null : string.Join(' ', syllables);
    }

    /// <summary>The Chinese side as an HTML fragment of &lt;ruby&gt; elements, one paragraph per line.</summary>
    public static string PinyinHtml(IEnumerable<Line> lines, Func<string, string?> reading)
    {
        var sb = new StringBuilder();
        foreach (var text in lines.Select(l => Side(l, IsChinese)).Where(s => !string.IsNullOrEmpty(s)))
        {
            sb.Append("<p>").Append(PinyinHtml(text!, reading)).Append("</p>");
        }
        return sb.ToString();
    }

    public static string PinyinHtml(string text, Func<string, string?> reading)
    {
        var sb = new StringBuilder();
        foreach (var piece in PinyinRuby.Rows(text, PinyinWords.Line(text, reading), reading))
        {
            var body = Escape(piece.Text);
            if (piece.Pinyin == null) sb.Append(body);
            else sb.Append("<ruby>").Append(body).Append("<rp>(</rp><rt>")
                   .Append(Escape(piece.Pinyin)).Append("</rt><rp>)</rp></ruby>");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Wraps an HTML fragment in the Windows "HTML Format" clipboard header
    /// (CF_HTML). Offsets count UTF-8 bytes, so the result must be put on the
    /// clipboard as UTF-8 bytes.
    /// </summary>
    public static byte[] CfHtml(string fragment)
    {
        const string headerTemplate =
            "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        const string pre = "<html><head><meta charset=\"utf-8\"></head><body><!--StartFragment-->";
        const string post = "<!--EndFragment--></body></html>";

        var utf8 = Encoding.UTF8;
        var headerLength = utf8.GetByteCount(string.Format(headerTemplate, 0, 0, 0, 0));
        var startHtml = headerLength;
        var startFragment = startHtml + utf8.GetByteCount(pre);
        var endFragment = startFragment + utf8.GetByteCount(fragment);
        var endHtml = endFragment + utf8.GetByteCount(post);
        var header = string.Format(headerTemplate, startHtml, endHtml, startFragment, endFragment);
        return utf8.GetBytes(header + pre + fragment + post);
    }

    /// <summary>Escapes markup only; accented pinyin stays readable as UTF-8 rather than &amp;#237;.</summary>
    private static string Escape(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static bool IsChinese(string? code) => code is "zh" or "yue";

    private static string? Side(Line line, Func<string?, bool> wanted)
    {
        if (wanted(line.Language)) return line.Original;
        if (wanted(line.Target) && !string.IsNullOrWhiteSpace(line.Translation)) return line.Translation;
        return null;
    }

    private static string JoinLines(IEnumerable<string?> parts) =>
        string.Join(Environment.NewLine, parts.Where(p => !string.IsNullOrEmpty(p)));
}
