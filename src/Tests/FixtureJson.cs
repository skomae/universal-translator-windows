using System.Text.Json;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>
/// Loads the shared-rule test vectors copied from the voicepad-core repo's fixtures/
/// directory, so the Windows port is pinned to the same expectations every VoicePad
/// app agrees on. One dispatcher over every fixture file, as the core's own checks do:
/// each test class selects the rule cases it implements.
/// </summary>
internal static class FixtureJson
{
    public static IReadOnlyList<JsonElement> Load(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName);
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var cases = new List<JsonElement>();
        foreach (var el in doc.RootElement.EnumerateArray()) cases.Add(el.Clone());
        return cases;
    }

    public static string Name(JsonElement c) => c.GetProperty("name").GetString()!;
    public static string Rule(JsonElement c) => c.GetProperty("rule").GetString()!;
    public static string Text(JsonElement c) => c.GetProperty("text").GetString()!;
    public static double Seconds(JsonElement c) => c.GetProperty("seconds").GetDouble();
    public static bool Flag(JsonElement c, string property) => c.GetProperty(property).GetBoolean();
    public static double Number(JsonElement c, string property) => c.GetProperty(property).GetDouble();
    public static long Integer(JsonElement c, string property) => c.GetProperty(property).GetInt64();

    public static double? NullableNumber(JsonElement c, string property) =>
        c.TryGetProperty(property, out var v) && v.ValueKind != JsonValueKind.Null ? v.GetDouble() : null;

    public static long? NullableInteger(JsonElement c, string property) =>
        c.TryGetProperty(property, out var v) && v.ValueKind != JsonValueKind.Null ? v.GetInt64() : null;

    public static IReadOnlyList<double> DoubleList(JsonElement c, string property) =>
        c.GetProperty(property).EnumerateArray().Select(v => v.GetDouble()).ToList();

    public static IReadOnlyList<long> IntegerList(JsonElement c, string property) =>
        c.GetProperty(property).EnumerateArray().Select(v => v.GetInt64()).ToList();

    public static IReadOnlyList<string> StringList(JsonElement c, string property) =>
        c.GetProperty(property).EnumerateArray().Select(v => v.GetString()!).ToList();

    public static bool ExpectedBool(JsonElement c) => c.GetProperty("expected").GetBoolean();
    public static string ExpectedString(JsonElement c) => c.GetProperty("expected").GetString()!;
    public static long ExpectedInteger(JsonElement c) => c.GetProperty("expected").GetInt64();

    public static double? ExpectedNullableNumber(JsonElement c) =>
        c.GetProperty("expected").ValueKind == JsonValueKind.Null ? null : c.GetProperty("expected").GetDouble();

    public static long? ExpectedNullableInteger(JsonElement c) =>
        c.GetProperty("expected").ValueKind == JsonValueKind.Null ? null : c.GetProperty("expected").GetInt64();

    /// <summary>
    /// Fails with the case name when expected and actual differ, so one fixture file
    /// pinpoints the case that drifted.
    /// </summary>
    public static void Check<T>(string name, T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            Assert.Fail($"case '{name}': expected [{expected}], got [{actual}]");
    }
}