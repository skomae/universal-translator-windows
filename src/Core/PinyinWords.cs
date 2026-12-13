using System.Text;

namespace UniversalTranslator.Core;

/// <summary>
/// Whole-word readings for everyday words a character-by-character table gets
/// wrong (银行 is yín háng, not yín xíng). Same list as Android's
/// <c>Romanizer.PINYIN_WORDS</c>; the longest match wins.
/// </summary>
public static class PinyinWords
{
    public static IReadOnlyDictionary<string, string> Words { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["银行"] = "yín háng", ["行业"] = "háng yè", ["一行"] = "yì háng",
        ["觉得"] = "jué de", ["知道"] = "zhī dao", ["东西"] = "dōng xi", ["时候"] = "shí hou",
        ["这个"] = "zhè ge", ["那个"] = "nà ge", ["一个"] = "yí gè", ["哪个"] = "nǎ ge",
        ["什么"] = "shén me", ["怎么"] = "zěn me", ["为什么"] = "wèi shén me", ["多少"] = "duō shao",
        ["谢谢"] = "xiè xie", ["喜欢"] = "xǐ huan", ["朋友"] = "péng you", ["先生"] = "xiān sheng",
        ["音乐"] = "yīn yuè", ["长大"] = "zhǎng dà", ["成长"] = "chéng zhǎng", ["校长"] = "xiào zhǎng",
        ["重新"] = "chóng xīn", ["还是"] = "hái shi", ["还有"] = "hái yǒu", ["得到"] = "dé dào",
        ["睡觉"] = "shuì jiào", ["觉醒"] = "jué xǐng", ["地方"] = "dì fang", ["明白"] = "míng bai",
        ["妈妈"] = "mā ma", ["爸爸"] = "bà ba", ["哥哥"] = "gē ge", ["姐姐"] = "jiě jie",
        ["弟弟"] = "dì di", ["妹妹"] = "mèi mei", ["孩子"] = "hái zi",
        ["了解"] = "liǎo jiě", ["为了"] = "wèi le", ["因为"] = "yīn wèi", ["不客气"] = "bú kè qi",
        ["不是"] = "bú shì", ["不要"] = "bú yào", ["不会"] = "bú huì", ["不对"] = "bú duì",
        ["一样"] = "yí yàng", ["一下"] = "yí xià", ["一定"] = "yí dìng", ["一起"] = "yì qǐ",
        ["早上"] = "zǎo shang", ["晚上"] = "wǎn shang", ["上午"] = "shàng wǔ",
        ["数据"] = "shù jù", ["会计"] = "kuài jì", ["调查"] = "diào chá", ["空调"] = "kōng tiáo",
    };

    private static readonly int MaxWord = Words.Keys.Max(k => k.Length);

    /// <summary>
    /// One syllable per Chinese character in <paramref name="text"/>, space-separated,
    /// words first and <paramref name="perCharacter"/> for the rest; null if any
    /// character has no reading (the caller then falls back to per-character).
    /// </summary>
    public static string? Line(string text, Func<string, string?> perCharacter)
    {
        var syllables = new List<string>();
        var i = 0;
        while (i < text.Length)
        {
            string? word = null;
            for (var len = Math.Min(MaxWord, text.Length - i); len >= 2 && word is null; len--)
            {
                var candidate = text.Substring(i, len);
                if (Words.ContainsKey(candidate)) word = candidate;
            }
            if (word is not null)
            {
                syllables.AddRange(Words[word].Split(' '));
                i += word.Length;
                continue;
            }
            var rune = System.Text.Rune.GetRuneAt(text, i);
            var ch = rune.ToString();
            if (PinyinRuby.IsChinese(ch))
            {
                var reading = perCharacter(ch);
                if (reading is null) return null;
                syllables.Add(reading);
            }
            i += rune.Utf16SequenceLength;
        }
        return syllables.Count == 0 ? null : string.Join(' ', syllables);
    }
}
