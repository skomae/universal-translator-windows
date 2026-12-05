using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>1:1 port of <c>conversation/PinyinRubyTest.kt</c>.</summary>
public class PinyinRubyTests
{
    [Fact]
    public void OneSyllableOverEachCharacter()
    {
        var pieces = PinyinRuby.Rows("你好世界", "nǐ hǎo shì jiè");
        Assert.Equal(new string?[] { "nǐ", "hǎo", "shì", "jiè" }, pieces.Select(p => p.Pinyin));
        Assert.Equal(new[] { "你", "好", "世", "界" }, pieces.Select(p => p.Text));
    }

    [Fact]
    public void LatinAndPunctuationKeepTheirPlace()
    {
        var pieces = PinyinRuby.Rows("我用 iPhone。", "wǒ yòng");
        Assert.Equal(new string?[] { "wǒ", "yòng", null, null }, pieces.Select(p => p.Pinyin));
        Assert.Equal("我用", string.Concat(pieces.Take(2).Select(p => p.Text)));
        Assert.Contains("iPhone", string.Concat(pieces.Skip(2).Select(p => p.Text)));
    }

    [Fact]
    public void MismatchedSyllablesFallBackToPerCharacter()
    {
        var pieces = PinyinRuby.Rows("你好", "nǐ hǎo ma", perCharacter: _ => "x");
        // Three syllables for two characters: the sentence pinyin cannot be lined up.
        Assert.Equal(new string?[] { "x", "x" }, pieces.Select(p => p.Pinyin));
    }

    [Fact]
    public void WithoutAnyPinyinItIsNotUsable()
    {
        var pieces = PinyinRuby.Rows("你好", null);
        Assert.False(PinyinRuby.Usable(pieces));
        Assert.Equal("你好", string.Concat(pieces.Select(p => p.Text)));
    }

    [Fact]
    public void TextWithoutChineseIsOnePiece()
    {
        var pieces = PinyinRuby.Rows("hello", "nǐ");
        Assert.Single(pieces);
        Assert.Null(pieces[0].Pinyin);
    }

    [Fact]
    public void SpacesSplitTheLine()
    {
        var pieces = PinyinRuby.Rows("你 好", "nǐ hǎo");
        Assert.Equal(new[] { "nǐ", "hǎo" }, pieces.Where(p => p.Pinyin != null).Select(p => p.Pinyin));
        Assert.Contains(pieces, p => p.Pinyin == null && string.IsNullOrWhiteSpace(p.Text));
    }
}
