namespace Cero.Core.Playback;

/// <summary>Normalizes touchpad/wheel scroll direction and accumulates deltas into capped discrete steps.</summary>
public sealed class GestureStepAccumulator
{
    public const int MinSensitivityPercent = 50;
    public const int MaxSensitivityPercent = 200;
    public const int MaxStepsPerEvent = 10;

    private const double BaseWheelThresholdDelta = 120.0;

    private double _accumX;
    private double _accumY;
    private long _lastMs;
    private bool _hasLast;

    public static double WheelThresholdDelta(int sensitivityPercent)
    {
        int clamped = Math.Clamp(sensitivityPercent, MinSensitivityPercent, MaxSensitivityPercent);
        return BaseWheelThresholdDelta * (100.0 / clamped);
    }

    /// <summary>Flips touchpad deltas when Windows natural scrolling is enabled so gestures match mouse-wheel direction.</summary>
    public static int NormalizeDelta(
        bool isHorizontal,
        int delta,
        bool isTouchpad,
        bool isNaturalVertical,
        bool isNaturalHorizontal)
    {
        if (!isTouchpad)
            return delta;

        bool invert = isHorizontal ? isNaturalHorizontal : isNaturalVertical;
        return invert ? -delta : delta;
    }

    public int Accumulate(bool horizontal, double delta, double threshold, long nowMs, long resetGapMs = 250)
    {
        if (!double.IsFinite(delta) || delta == 0.0 || !double.IsFinite(threshold) || threshold <= 0.0)
            return 0;

        if (_hasLast && nowMs - _lastMs > resetGapMs)
        {
            _accumX = 0.0;
            _accumY = 0.0;
        }

        _hasLast = true;
        _lastMs = nowMs;

        ref double accum = ref (horizontal ? ref _accumX : ref _accumY);
        if (accum != 0.0 && Math.Sign(delta) != Math.Sign(accum))
            accum = 0.0;

        accum += delta;
        int rawSteps = (int)(accum / threshold);
        if (rawSteps == 0)
            return 0;

        accum -= rawSteps * threshold;
        return Math.Clamp(rawSteps, -MaxStepsPerEvent, MaxStepsPerEvent);
    }
}
