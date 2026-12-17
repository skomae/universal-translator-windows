using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>
/// The shared silence-text fixtures from the voicepad-core repo: the model's answers to
/// silence (".", "Yeah.", "Thank you.", "Mm-hmm.") must not become a line, while short
/// real words in an already-flagged segment ("Hi.", "No.", "I") stay.
/// </summary>
public class SilenceTextTests
{
    [Fact]
    public void EverySilenceTextFixtureCaseAgrees()
    {
        var cases = FixtureJson.Load("silence_text.json");
        var substantive = 0;
        var onlyFillers = 0;
        var segments = 0;
        var lists = 0;

        foreach (var c in cases)
        {
            var name = FixtureJson.Name(c);
            switch (FixtureJson.Rule(c))
            {
                case "is_substantive":
                    FixtureJson.Check(name, FixtureJson.ExpectedBool(c), SilenceText.IsSubstantive(FixtureJson.Text(c)));
                    substantive++;
                    break;
                case "is_only_fillers":
                    FixtureJson.Check(name, FixtureJson.ExpectedBool(c), SilenceText.IsOnlyFillers(FixtureJson.Text(c)));
                    onlyFillers++;
                    break;
                case "is_speech_segment":
                    FixtureJson.Check(name, FixtureJson.ExpectedBool(c), SilenceText.IsSpeechSegment(FixtureJson.Text(c)));
                    segments++;
                    break;
                case "fillers":
                {
                    var expected = FixtureJson.StringList(c, "expected");
                    Assert.True(expected.SequenceEqual(SilenceText.FillersList),
                        $"filler list mismatch in case '{name}'");
                    lists++;
                    break;
                }
                default:
                    Assert.Fail($"unknown rule '{FixtureJson.Rule(c)}' in case '{name}'");
                    break;
            }
        }

        Assert.True(substantive > 0 && onlyFillers > 0 && segments > 0 && lists > 0,
            $"fixture coverage: substantive={substantive} onlyFillers={onlyFillers} segments={segments} lists={lists}");
    }
}