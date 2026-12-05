using UniversalTranslator.Core;

namespace UniversalTranslator.Asr;

/// <summary>
/// Pinyin for Windows, from the embedded 8105-character table (there is no ML
/// Kit romanizer here). Loaded once, on first ruby line.
/// </summary>
public static class PinyinCatalog
{
    private const string ResourceName = "UniversalTranslator.Assets.pinyin.txt";

    private static readonly Lazy<PinyinDictionary> Table = new(Load, isThreadSafe: true);

    public static string? Reading(string character) => Table.Value.Reading(character);

    public static string? Romanize(string text) => Table.Value.Romanize(text);

    private static PinyinDictionary Load()
    {
        using var stream = typeof(PinyinCatalog).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null) return PinyinDictionary.Empty;
        using var reader = new StreamReader(stream);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line) lines.Add(line);
        return PinyinDictionary.Parse(lines);
    }
}
