namespace UniversalTranslator.Core;

/// <summary>
/// Turns a stream of per-tick microphone peaks into utterance boundaries for
/// always-listening mode: speech loud enough to sustain starts a line, a short
/// pause ends it, and a clip that never pauses is cut at a maximum length.
/// Pure logic (no timers, no audio) so tests can drive it tick by tick.
/// </summary>
public sealed class UtteranceSegmenter
{
    /// <summary>Peak level at or above which a tick counts as speech.</summary>
    public const float SpeechThreshold = 0.02f;

    /// <summary>Consecutive loud ticks needed before a line starts (~240 ms at 120 ms ticks).</summary>
    public const int SpeechStartTicks = 2;

    /// <summary>Quiet ticks after speech that end the line (~1.2 s at 120 ms ticks).</summary>
    public const int SilenceEndTicks = 10;

    /// <summary>Loud speech ticks after which a never-pausing clip is cut (~15 s).</summary>
    public const int MaxSpeechTicks = 125;

    /// <summary>Total speech ticks a finished line needs before it is worth transcribing.</summary>
    public const int MinSpeechTicks = 4;

    public enum Event
    {
        None,
        UtteranceStart,
        UtteranceEnd,
        MaxLength,
    }

    private bool _speaking;
    private int _consecutiveLoud;
    private int _silenceTicks;
    private int _totalSpeechTicks;

    /// <summary>True between the start of a line and its end.</summary>
    public bool IsSpeaking => _speaking;

    /// <summary>Loud ticks seen so far in the current line.</summary>
    public int TotalSpeechTicks => _totalSpeechTicks;

    /// <summary>Whether the current line carried enough speech to be worth transcribing.</summary>
    public bool WorthProcessing => _totalSpeechTicks >= MinSpeechTicks;

    /// <summary>Feed one tick's microphone peak; returns what happened, if anything.</summary>
    public Event Feed(float peak)
    {
        if (peak >= SpeechThreshold)
        {
            _consecutiveLoud++;
            _totalSpeechTicks++;
            _silenceTicks = 0;
            if (!_speaking)
            {
                if (_consecutiveLoud >= SpeechStartTicks)
                {
                    _speaking = true;
                    return Event.UtteranceStart;
                }
                return Event.None;
            }
            return _totalSpeechTicks >= MaxSpeechTicks ? Event.MaxLength : Event.None;
        }

        _consecutiveLoud = 0;
        if (!_speaking) return Event.None;

        _silenceTicks++;
        if (_silenceTicks >= SilenceEndTicks)
        {
            _speaking = false;
            return Event.UtteranceEnd;
        }
        return Event.None;
    }

    /// <summary>Forget the current line (after processing or discarding it).</summary>
    public void ResetUtterance()
    {
        _speaking = false;
        _consecutiveLoud = 0;
        _silenceTicks = 0;
        _totalSpeechTicks = 0;
    }
}