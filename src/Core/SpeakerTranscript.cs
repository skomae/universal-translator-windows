using System.Text;

namespace UniversalTranslator.Core;

/// <summary>
/// A note's transcript built utterance by utterance, with the speakers told
/// apart by voice: each piece of text comes with its speaker embedding, joins
/// a <see cref="SpeakerClustering"/>, and <see cref="Text"/> starts a new
/// "Speaker N:" paragraph whenever the voice changes.
///
/// A note with only one voice in it reads exactly like an unlabelled note: the
/// labels only appear once a second speaker does. A piece with no embedding
/// (too short to fingerprint, or the voice model isn't loaded) is taken to be
/// the speaker before it. Port of <c>SpeakerTranscript</c>; pure logic.
/// </summary>
public sealed class SpeakerTranscript
{
    private readonly SpeakerClustering _voices;
    private readonly List<(int? Speaker, string Text)> _parts = new();

    public SpeakerTranscript(float threshold = SpeakerClustering.DefaultThreshold) =>
        _voices = new SpeakerClustering(threshold);

    /// <summary>Adds <paramref name="text"/> spoken by the voice with this <paramref name="embedding"/> and returns the transcript so far.</summary>
    public string Add(string text, float[]? embedding, string? language = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return Text;

        var speaker = embedding != null
            ? _voices.Assign(embedding, language)
            : _parts.Count > 0 ? _parts[^1].Speaker : null;

        _parts.Add((speaker, text.Trim()));
        return Text;
    }

    /// <summary>How many different voices have been heard.</summary>
    public int SpeakerCount => _voices.SpeakerCount;

    public string Text
    {
        get
        {
            // Pieces before the first fingerprint belong to the first voice heard.
            int? first = null;
            foreach (var part in _parts)
            {
                if (part.Speaker != null)
                {
                    first = part.Speaker;
                    break;
                }
            }

            var resolved = _parts.Select(p => (Speaker: p.Speaker ?? first, p.Text)).ToList();
            if (resolved.Where(p => p.Speaker != null).Select(p => p.Speaker).Distinct().Count() <= 1)
            {
                return string.Join(" ", resolved.Select(p => p.Text));
            }

            var paragraphs = new List<(int? Speaker, StringBuilder Text)>();
            foreach (var (speaker, text) in resolved)
            {
                if (paragraphs.Count > 0 && paragraphs[^1].Speaker == speaker)
                {
                    paragraphs[^1].Text.Append(' ').Append(text);
                }
                else
                {
                    paragraphs.Add((speaker, new StringBuilder(text)));
                }
            }

            return string.Join("\n\n", paragraphs.Select(p => $"{Label(p.Speaker ?? 0)}: {p.Text}"));
        }
    }

    public static string Label(int speaker) => $"Speaker {speaker + 1}";
}
