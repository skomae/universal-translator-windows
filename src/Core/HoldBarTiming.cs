namespace UniversalTranslator.Core;

/// <summary>
/// The fraction of the hold-to-talk bar that is still filled.
///
/// The bar drains left to right while the button is held, so the wait reads as
/// a countdown rather than as nothing happening. Ported from the Android
/// HoldBar: fraction = remaining / total, clamped to 0..1, and 0 when the hold
/// has no duration at all.
/// </summary>
public static class HoldBarTiming
{
    /// <summary>How often the UI asks for a new fraction (Android polls every 40 ms).</summary>
    public const int TickMilliseconds = 40;

    public static double Fraction(long startedAtMs, long totalMs, long nowMs)
    {
        if (totalMs <= 0) return 0;
        var left = startedAtMs + totalMs - nowMs;
        if (left <= 0) return 0;
        if (left >= totalMs) return 1;
        return (double)left / totalMs;
    }

    /// <summary>True once the hold has run its full duration and should stop by itself.</summary>
    public static bool Finished(long startedAtMs, long totalMs, long nowMs) =>
        totalMs > 0 && nowMs >= startedAtMs + totalMs;
}
