namespace UniversalTranslator.Core;

/// <summary>
/// How loud the room is when nobody talks, and whether a short sound stands out of it.
///
/// Each app measures its own audio and passes levels in: the mean-square level of every
/// 50 ms block, in dBFS, for the last 30 s or so. A fixed level cannot do this job,
/// because one microphone's quiet room is another's speech.
///
/// Never drop or gate audio with these rules. Linux gated on a noise floor and took it
/// out again because it cut quiet speech, and real words were measured only 3 to 5 dB
/// over the room on a Mac. The only thing decided here is whether a sound holds off the
/// end of a line; its text is transcribed either way.
///
/// Pure managed logic; the fixtures in the voicepad-core repo pin every case.
/// Port of <c>voicepad-core/core/src/room_noise.rs</c>.
/// </summary>
public static class RoomNoise
{
    /// <summary>Blocks needed before the room's level means anything: 3 s of 50 ms blocks.</summary>
    public const int MinBlocks = 60;

    /// <summary>
    /// Sounds longer than this always count: the detector has heard enough to be sure.
    /// Four steps of a detector that works in 0.256 s windows, and a little over.
    /// </summary>
    public const double MaxFaintSeconds = 1.1;

    /// <summary>
    /// A steady room averages about 3 dB over its own 10th percentile, so a sound has to
    /// be this far over it to stand out.
    /// </summary>
    public const double FaintMarginDb = 6.0;

    /// <summary>
    /// The room's own level in dBFS: the 10th percentile of <paramref name="blockLevelsDb"/>,
    /// as Android's MicMeter does it. Null until about 3 s has been heard. Order does not
    /// matter, and levels that are not numbers are ignored.
    /// </summary>
    public static double? RoomLevelDb(IEnumerable<double> blockLevelsDb)
    {
        var levels = new List<double>();
        foreach (var l in blockLevelsDb)
        {
            if (!double.IsNaN(l)) levels.Add(l);
        }

        if (levels.Count < MinBlocks) return null;
        levels.Sort();
        return levels[levels.Count / 10];
    }

    /// <summary>
    /// Whether a sound the level watcher found counts as someone talking, and so holds off
    /// the end of the line. <paramref name="levelDb"/> is the sound's mean-square level.
    ///
    /// Before anything has been said (hasVoice false) every sound counts: a quiet "yes"
    /// that opens a line must not be lost. An unknown room (null) never makes a sound faint.
    /// </summary>
    public static bool CountsAsTalking(bool hasVoice, double seconds, double levelDb, double? roomDb)
    {
        if (roomDb is null) return true;
        var faint = seconds <= MaxFaintSeconds && levelDb - roomDb.Value < FaintMarginDb;
        return !hasVoice || !faint;
    }
}