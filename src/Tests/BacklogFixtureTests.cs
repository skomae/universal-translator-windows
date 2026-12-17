using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>
/// The backlog family from the shared split-timing fixtures (behind_seconds,
/// oldest_waiting, settled_up_to). The should_split / seconds_until_split / plan_pass
/// cases in the same file are skipped on purpose: they need continuous capture and a
/// final pass, neither of which this build has — the utterance segmenter covers
/// pause-splitting for discrete always-on clips instead.
/// </summary>
public class BacklogFixtureTests
{
    [Fact]
    public void EveryBacklogFixtureCaseAgrees()
    {
        var cases = FixtureJson.Load("split_timing.json");
        var behind = 0;
        var oldest = 0;
        var settled = 0;
        var skipped = 0;

        foreach (var c in cases)
        {
            var name = FixtureJson.Name(c);
            switch (FixtureJson.Rule(c))
            {
                case "behind_seconds":
                {
                    var actual = Backlog.BehindSeconds(
                        FixtureJson.Integer(c, "recorded_up_to"),
                        FixtureJson.NullableInteger(c, "oldest_waiting_end"),
                        (int)FixtureJson.Integer(c, "rate"),
                        FixtureJson.Integer(c, "notice_seconds"));
                    FixtureJson.Check(name, FixtureJson.ExpectedInteger(c), actual);
                    behind++;
                    break;
                }
                case "oldest_waiting":
                {
                    var actual = Backlog.OldestWaiting(
                        FixtureJson.NullableInteger(c, "in_flight_end"),
                        FixtureJson.IntegerList(c, "pending_ends"));
                    FixtureJson.Check(name, FixtureJson.ExpectedNullableInteger(c), actual);
                    oldest++;
                    break;
                }
                case "settled_up_to":
                {
                    var actual = Backlog.SettledUpTo(
                        FixtureJson.Integer(c, "committed_up_to"),
                        FixtureJson.Integer(c, "detected_up_to"),
                        FixtureJson.Flag(c, "idle"),
                        (int)FixtureJson.Integer(c, "rate"));
                    FixtureJson.Check(name, FixtureJson.ExpectedInteger(c), actual);
                    settled++;
                    break;
                }
                case "should_split":
                case "seconds_until_split":
                case "plan_pass":
                    skipped++; // no continuous capture or final pass in this build
                    break;
                default:
                    Assert.Fail($"unknown rule '{FixtureJson.Rule(c)}' in case '{name}'");
                    break;
            }
        }

        Assert.True(behind > 0 && oldest > 0 && settled > 0,
            $"fixture coverage: behind={behind} oldest={oldest} settled={settled} skipped={skipped}");
    }
}