using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Tests;

/// <summary>
/// The shipped pinyin table is what makes ruby appear on Windows at all, so
/// both the compact asset format and the original upstream format are parsed.
/// </summary>
public class PinyinDictionaryTests
{
    private static readonly string[] Sample =
    {
        "# a comment line",
        "一 yī",
        "你 nǐ   # compact form ignores trailing comments",
        "U+597D: hǎo  # 好",
        "U+4E16: shì",
        "not a reading",
        "。 。",
    };

    [Fact]
    public void ParsesTheCompactAssetFormat()
    {
        var dictionary = PinyinDictionary.Parse(Sample);

        Assert.Equal("yī", dictionary.Reading("一"));
        Assert.Equal("nǐ", dictionary.Reading("你"));
        Assert.Null(dictionary.Reading("了"));
        Assert.Null(dictionary.Reading(null));
    }

    [Fact]
    public void ParsesTheUpstreamCodePointFormat()
    {
        var dictionary = PinyinDictionary.Parse(Sample);

        Assert.Equal("hǎo", dictionary.Reading("好"));
        Assert.Equal("shì", dictionary.Reading("世"));
    }

    [Fact]
    public void SkipsCommentsUnparsableLinesAndPunctuation()
    {
        var dictionary = PinyinDictionary.Parse(Sample);

        Assert.Equal(4, dictionary.Count);
        Assert.Equal(0, PinyinDictionary.Empty.Count);
        Assert.Null(PinyinDictionary.Empty.Reading("一"));
    }

    [Fact]
    public void RomanizeKeepsOneSyllablePerChineseCharacter()
    {
        var dictionary = PinyinDictionary.Parse(Sample);

        Assert.Equal("nǐ hǎo", dictionary.Romanize("你好"));
        Assert.Equal("nǐ hǎo", dictionary.Romanize("你, 好!"));
        Assert.Null(dictionary.Romanize("hello"));
    }

    [Fact]
    public void DictionaryReadingsFeedRubySoEveryCharacterGetsASyllable()
    {
        var dictionary = PinyinDictionary.Parse(Sample);

        var pieces = PinyinRuby.Rows("你好 hello", pinyin: null, dictionary.Reading);

        Assert.True(PinyinRuby.Usable(pieces));
        Assert.Equal("nǐ", pieces[0].Pinyin);
        Assert.Equal("hǎo", pieces[1].Pinyin);
        Assert.Contains(pieces, p => p.Pinyin is null);
    }
}
