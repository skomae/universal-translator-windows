namespace UniversalTranslator.Core;

/// <summary>
/// Tells voices apart as a conversation goes along: each utterance's voice
/// fingerprint (a speaker embedding) joins the most similar speaker heard so
/// far, or starts a new speaker when it resembles none of them.
///
/// Embeddings of short utterances are noisy, so a speaker's fingerprint is
/// the running average of their utterances, and an utterance in the language
/// a speaker has been speaking gets a small nudge towards them (in a
/// translated conversation, people rarely switch language).
///
/// Port of <c>com.voicepad.app.conversation.SpeakerClustering</c>; pure logic.
/// </summary>
public sealed class SpeakerClustering
{
    /// <summary>
    /// Measured with the CAM++ model on 1–8 s utterances (sherpa-onnx's speaker
    /// test recordings, Chinese and English): the same speaker within one
    /// recording scored 0.49–0.82, different speakers at most 0.41 (99th
    /// percentile; median 0.07). Across different recordings of one person it
    /// can drop much lower, so a speaker heard in very different conditions may
    /// get a second number rather than be mistaken for someone else.
    /// </summary>
    public const float DefaultThreshold = 0.45f;

    private sealed class Cluster
    {
        public Cluster(int id, float[] centroid)
        {
            Id = id;
            Centroid = centroid;
        }

        public int Id { get; }
        public float[] Centroid { get; set; }
        public int Count { get; set; }
        public List<KeyValuePair<string, int>> Languages { get; } = new();

        public string? MainLanguage
        {
            get
            {
                string? best = null;
                var bestCount = int.MinValue;
                foreach (var pair in Languages)
                {
                    if (pair.Value > bestCount)
                    {
                        best = pair.Key;
                        bestCount = pair.Value;
                    }
                }

                return best;
            }
        }
    }

    private readonly float _threshold;
    private readonly int _maxSpeakers;
    private readonly float _languageBonus;
    private readonly List<Cluster> _clusters = new();

    public SpeakerClustering(
        float threshold = DefaultThreshold,
        int maxSpeakers = 6,
        float languageBonus = 0.06f)
    {
        _threshold = threshold;
        _maxSpeakers = maxSpeakers;
        _languageBonus = languageBonus;
    }

    public int SpeakerCount => _clusters.Count;

    /// <summary>Speaker index (0, 1, 2…) for an utterance with this <paramref name="embedding"/>.</summary>
    public int Assign(float[] embedding, string? language = null)
    {
        var e = Normalized(embedding);

        Cluster? best = null;
        var bestScore = float.NegativeInfinity;
        foreach (var cluster in _clusters)
        {
            var score = Score(cluster, e, language);
            if (score > bestScore)
            {
                best = cluster;
                bestScore = score;
            }
        }

        Cluster chosen;
        if (best != null && (Score(best, e, language) >= _threshold || _clusters.Count >= _maxSpeakers))
        {
            chosen = best;
        }
        else
        {
            chosen = new Cluster(_clusters.Count, e);
            _clusters.Add(chosen);
        }

        // Later utterances count less once a voice is well known, so it can
        // still drift a little (a speaker getting louder, moving away…).
        if (chosen.Count > 0)
        {
            var weight = 1f / (Math.Min(chosen.Count, 20) + 1);
            var c = chosen.Centroid;
            for (var i = 0; i < c.Length; i++) c[i] = c[i] * (1 - weight) + e[i] * weight;
            chosen.Centroid = Normalized(c);
        }

        chosen.Count++;
        if (language != null)
        {
            var at = chosen.Languages.FindIndex(p => p.Key == language);
            if (at >= 0)
            {
                var pair = chosen.Languages[at];
                chosen.Languages[at] = new KeyValuePair<string, int>(pair.Key, pair.Value + 1);
            }
            else
            {
                chosen.Languages.Add(new KeyValuePair<string, int>(language, 1));
            }
        }

        return chosen.Id;
    }

    public void Reset() => _clusters.Clear();

    private float Score(Cluster cluster, float[] embedding, string? language)
    {
        var similarity = Dot(cluster.Centroid, embedding);
        var main = cluster.MainLanguage;
        return language != null && main != null && main == language ? similarity + _languageBonus : similarity;
    }

    public static float[] Normalized(float[] v)
    {
        var norm = 0.0;
        foreach (var x in v) norm += x * x;
        var n = (float)Math.Sqrt(norm);
        if (n == 0f) return (float[])v.Clone();
        var result = new float[v.Length];
        for (var i = 0; i < v.Length; i++) result[i] = v[i] / n;
        return result;
    }

    public static float Dot(float[] a, float[] b)
    {
        var sum = 0f;
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++) sum += a[i] * b[i];
        return sum;
    }
}
