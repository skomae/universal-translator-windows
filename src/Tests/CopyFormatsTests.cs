using System.Text;
using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Tests;

public class CopyFormatsTests
{
    private static readonly Dictionary<string, string> Readings = new()
    {
        ["你"] = "nǐ", ["好"] = "hǎo", ["银"] = "yín", ["行"] = "háng",
    };

    private static string? Reading(string c) => Readings.TryGetValue(c, out var r) ? r : null;

    private static readonly CopyFormats.Line[] Lines =
    {
        new("你好", "zh", "Hello", "en"),
        new("Where is the bank?", "en", "银行在哪里？", "zh"),
        new("Bonjour", "fr", "Hello", "en"),
    };

    [Fact]
    public void ChineseTakesTheChineseSideOfEachLine()
    {
        Assert.Equal("你好" + Environment.NewLine + "银行在哪里？", CopyFormats.Chinese(Lines));
    }

    [Fact]
    public void EnglishTakesTheEnglishSideOfEachLine()
    {
        Assert.Equal(string.Join(Environment.NewLine, "Hello", "Where is the bank?", "Hello"), CopyFormats.English(Lines));
    }

    [Fact]
    public void PlainPinyinFollowsEachCharacter()
    {
        Assert.Equal("你(nǐ)好(hǎo)", CopyFormats.PinyinPlain("你好", Reading));
        Assert.Equal("OK 你(nǐ)好(hǎo)!", CopyFormats.PinyinPlain("OK 你好!", Reading));
    }

    [Fact]
    public void HtmlPinyinIsRubyAndEscaped()
    {
        var html = CopyFormats.PinyinHtml("<b>你", Reading);
        Assert.Equal("&lt;b&gt;<ruby>你<rp>(</rp><rt>nǐ</rt><rp>)</rp></ruby>", html);
        var all = CopyFormats.PinyinHtml(Lines, Reading);
        Assert.StartsWith("<p><ruby>你", all);
        Assert.Contains("<ruby>银<rp>(</rp><rt>yín</rt>", all);
        Assert.DoesNotContain("Bonjour", all);
    }

    [Fact]
    public void CfHtmlOffsetsPointAtTheFragmentInUtf8Bytes()
    {
        const string fragment = "<ruby>你<rt>nǐ</rt></ruby>";
        var bytes = CopyFormats.CfHtml(fragment);
        var text = Encoding.UTF8.GetString(bytes);

        int Field(string name)
        {
            var at = text.IndexOf(name + ":", StringComparison.Ordinal) + name.Length + 1;
            return int.Parse(text.Substring(at, 10));
        }

        var start = Field("StartFragment");
        var end = Field("EndFragment");
        Assert.Equal(fragment, Encoding.UTF8.GetString(bytes, start, end - start));
        Assert.Equal(bytes.Length, Field("EndHTML"));
        Assert.StartsWith("<html>", Encoding.UTF8.GetString(bytes, Field("StartHTML"), 6));
    }
}

public class ReadingLineTests
{
    [Fact]
    public void ReadingLineListsSyllablesOfTheHanOnly()
    {
        string? R(string c) => c switch { "你" => "nǐ", "好" => "hǎo", _ => null };
        Assert.Equal("nǐ hǎo", CopyFormats.ReadingLine("你好 OK", R));
        Assert.Null(CopyFormats.ReadingLine("OK", R));
    }
}

public class PinyinWordsTests
{
    private static string? R(string c) => c switch
    {
        "银" => "yín", "行" => "xíng", "在" => "zài", "谢" => "xiè", "你" => "nǐ", "好" => "hǎo", _ => null,
    };

    [Fact]
    public void WordsBeatTheCharacterTable()
    {
        Assert.Equal("zài yín háng", PinyinWords.Line("在银行", R));
        Assert.Equal("xiè xie nǐ", PinyinWords.Line("谢谢你！", R));
        Assert.Equal("在(zài)银(yín)行(háng)", CopyFormats.PinyinPlain("在银行", R));
    }

    [Fact]
    public void AnUnknownCharacterGivesNoLine()
    {
        Assert.Null(PinyinWords.Line("在龘", R));
        Assert.Null(PinyinWords.Line("OK", R));
    }
}
