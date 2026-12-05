namespace UniversalTranslator.Core;

/// <summary>The Unicode scripts the ported logic distinguishes.</summary>
public enum Script
{
    Unknown,
    Latin,
    Han,
    Hiragana,
    Katakana,
    Hangul,
    Greek,
    Hebrew,
    Thai,
    Cyrillic,
    Arabic,
    Devanagari,
}

/// <summary>
/// Script classification for one UTF-16 code unit.
///
/// Kotlin uses <c>Character.UnicodeScript.of()</c>; .NET has no public Unicode
/// script API (only general categories, which cannot tell Han from kana), so the
/// ranges are spelled out here. The classification covers exactly the scripts
/// the ported code asks about; every other script reports <see cref="Script.Unknown"/>,
/// which is "not Latin" for <c>hasNonLatinLetters</c> and "not one of ours"
/// everywhere else — the same answers the Kotlin code gives.
/// </summary>
public static class UnicodeScripts
{
    public static Script Of(char c) => Of((int)c);

    public static Script Of(int cp)
    {
        if (cp is >= 0x0041 and <= 0x005A or >= 0x0061 and <= 0x007A) return Script.Latin;
        if (cp is 0x00AA or 0x00BA or >= 0x00C0 and <= 0x00D6 or >= 0x00D8 and <= 0x00F6
            or >= 0x00F8 and <= 0x02B8 or >= 0x02E0 and <= 0x02E4
            or >= 0x1D00 and <= 0x1DBF or >= 0x1E00 and <= 0x1EFF
            or 0x2071 or 0x207F or >= 0x2090 and <= 0x209C
            or 0x212A or 0x212B or 0x2132 or 0x214E
            or >= 0x2160 and <= 0x2188 or >= 0x2C60 and <= 0x2C7F
            or >= 0xA722 and <= 0xA7FF or >= 0xAB30 and <= 0xAB69
            or >= 0xFB00 and <= 0xFB06 or >= 0xFF21 and <= 0xFF3A or >= 0xFF41 and <= 0xFF5A)
            return Script.Latin;

        // Han: ideographs, plus the radicals and compatibility blocks that
        // Character.UnicodeScript reports as HAN.
        if (cp is >= 0x2E80 and <= 0x2FDF or >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF
            or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x3134F)
            return Script.Han;

        if (cp is >= 0x3041 and <= 0x3096 or >= 0x309D and <= 0x309F) return Script.Hiragana;
        if (cp is >= 0x30A1 and <= 0x30FA or >= 0x30FD and <= 0x30FF
            or >= 0x31F0 and <= 0x31FF or >= 0x32D0 and <= 0x32FE
            or >= 0xFF66 and <= 0xFF9D or >= 0x1B000 and <= 0x1B16F)
            return Script.Katakana;

        if (cp is >= 0x1100 and <= 0x11FF or >= 0x3130 and <= 0x318F
            or >= 0xA960 and <= 0xA97F or >= 0xAC00 and <= 0xD7FF
            or >= 0xFFA0 and <= 0xFFDC)
            return Script.Hangul;

        if (cp is >= 0x0370 and <= 0x03FF or >= 0x1F00 and <= 0x1FFF) return Script.Greek;
        if (cp is >= 0x0590 and <= 0x05FF or >= 0xFB1D and <= 0xFB4F) return Script.Hebrew;
        if (cp is >= 0x0E00 and <= 0x0E7F) return Script.Thai;
        if (cp is >= 0x0400 and <= 0x052F or >= 0x2DE0 and <= 0x2DFF
            or >= 0xA640 and <= 0xA69F or >= 0x1C80 and <= 0x1C8F)
            return Script.Cyrillic;
        if (cp is >= 0x0600 and <= 0x06FF or >= 0x0750 and <= 0x077F
            or >= 0x08A0 and <= 0x08FF or >= 0xFB50 and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF)
            return Script.Arabic;
        if (cp is >= 0x0900 and <= 0x097F or >= 0xA8E0 and <= 0xA8FF) return Script.Devanagari;

        return Script.Unknown;
    }

    public static bool IsHan(char c) => Of(c) == Script.Han;
    public static bool IsKana(char c) => Of(c) is Script.Hiragana or Script.Katakana;
}
