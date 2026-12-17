using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>
/// The shared transcript-guard fixtures, run against the existing Windows port to pin
/// it to the same rules every VoicePad app agrees on — including the tricky whitespace
/// cases (ideographic space, no-break space, zero-width space, NEL, vertical tab, unit
/// separator) that decide what counts as a word.
/// </summary>
public class TranscriptGuardFixtureTests
{
    [Fact]
    public void EveryTranscriptGuardFixtureCaseAgrees()
    {
        var cases = FixtureJson.Load("transcript_guard.json");
        var ran = 0;

        foreach (var c in cases)
        {
            var name = FixtureJson.Name(c);
            var rule = FixtureJson.Rule(c);
            if (rule != "clean_transcript")
            {
                Assert.Fail($"unknown rule '{rule}' in case '{name}'");
                continue;
            }

            var actual = TranscriptGuard.Clean(FixtureJson.Text(c), FixtureJson.Seconds(c));
            FixtureJson.Check(name, FixtureJson.ExpectedString(c), actual);
            ran++;
        }

        Assert.True(ran > 0, "no clean_transcript cases ran");
    }
}