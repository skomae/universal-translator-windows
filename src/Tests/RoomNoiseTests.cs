using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>
/// The shared room-noise fixtures from the voicepad-core repo: the room's own level is
/// the 10th percentile of recent 50 ms block levels, and a short sound at (or just
/// under) that level does not count as talking once something has been said.
/// </summary>
public class RoomNoiseTests
{
    [Fact]
    public void EveryRoomNoiseFixtureCaseAgrees()
    {
        var cases = FixtureJson.Load("room_noise.json");
        var levels = 0;
        var talking = 0;

        foreach (var c in cases)
        {
            var name = FixtureJson.Name(c);
            switch (FixtureJson.Rule(c))
            {
                case "room_level_db":
                {
                    var actual = RoomNoise.RoomLevelDb(FixtureJson.DoubleList(c, "block_levels_db"));
                    FixtureJson.Check(name, FixtureJson.ExpectedNullableNumber(c), actual);
                    levels++;
                    break;
                }
                case "counts_as_talking":
                {
                    var actual = RoomNoise.CountsAsTalking(
                        FixtureJson.Flag(c, "has_voice"),
                        FixtureJson.Number(c, "seconds"),
                        FixtureJson.Number(c, "level_db"),
                        FixtureJson.NullableNumber(c, "room_db"));
                    FixtureJson.Check(name, FixtureJson.ExpectedBool(c), actual);
                    talking++;
                    break;
                }
                default:
                    Assert.Fail($"unknown rule '{FixtureJson.Rule(c)}' in case '{name}'");
                    break;
            }
        }

        Assert.True(levels > 0 && talking > 0, $"fixture coverage: levels={levels} talking={talking}");
    }
}