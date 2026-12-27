using Cero.Core.Playback;

namespace Cero.Core.Tests;

public sealed class GestureStepAccumulatorTests
{
    [Fact]
    public void WheelThresholdDelta_ScalesInverselyWithSensitivity()
    {
        Assert.Equal(120.0, GestureStepAccumulator.WheelThresholdDelta(100), 6);
        Assert.Equal(60.0, GestureStepAccumulator.WheelThresholdDelta(200), 6);
        Assert.Equal(240.0, GestureStepAccumulator.WheelThresholdDelta(50), 6);
        Assert.Equal(240.0, GestureStepAccumulator.WheelThresholdDelta(10), 6);
        Assert.Equal(60.0, GestureStepAccumulator.WheelThresholdDelta(500), 6);
    }

    [Fact]
    public void NormalizeDelta_FlipsOnlyTouchpadAxesWithNaturalScrolling()
    {
        // Mouse wheel is never flipped regardless of touchpad settings.
        Assert.Equal(120, GestureStepAccumulator.NormalizeDelta(false, 120, isTouchpad: false, isNaturalVertical: true, isNaturalHorizontal: true));
        Assert.Equal(-120, GestureStepAccumulator.NormalizeDelta(true, -120, isTouchpad: false, isNaturalVertical: true, isNaturalHorizontal: true));

        // Touchpad with natural scrolling enabled flips both axes.
        Assert.Equal(120, GestureStepAccumulator.NormalizeDelta(false, -120, isTouchpad: true, isNaturalVertical: true, isNaturalHorizontal: false));
        Assert.Equal(232, GestureStepAccumulator.NormalizeDelta(true, -232, isTouchpad: true, isNaturalVertical: false, isNaturalHorizontal: true));

        // Touchpad with traditional scrolling leaves deltas untouched.
        Assert.Equal(-120, GestureStepAccumulator.NormalizeDelta(false, -120, isTouchpad: true, isNaturalVertical: false, isNaturalHorizontal: true));
        Assert.Equal(-232, GestureStepAccumulator.NormalizeDelta(true, -232, isTouchpad: true, isNaturalVertical: true, isNaturalHorizontal: false));
    }

    [Fact]
    public void Accumulate_SumsSmallDeltasUntilThreshold()
    {
        var acc = new GestureStepAccumulator();
        Assert.Equal(0, acc.Accumulate(horizontal: false, delta: 40, threshold: 120, nowMs: 100));
        Assert.Equal(0, acc.Accumulate(horizontal: false, delta: 40, threshold: 120, nowMs: 120));
        Assert.Equal(1, acc.Accumulate(horizontal: false, delta: 50, threshold: 120, nowMs: 140));
        // Remainder (10) carries forward to the next step.
        Assert.Equal(1, acc.Accumulate(horizontal: false, delta: 110, threshold: 120, nowMs: 160));
    }

    [Fact]
    public void Accumulate_ResetsRemainderOnSignFlipOrIdleGap()
    {
        var acc = new GestureStepAccumulator();
        Assert.Equal(0, acc.Accumulate(horizontal: true, delta: 90, threshold: 120, nowMs: 100));
        Assert.Equal(0, acc.Accumulate(horizontal: true, delta: -60, threshold: 120, nowMs: 120));
        Assert.Equal(-1, acc.Accumulate(horizontal: true, delta: -70, threshold: 120, nowMs: 140));

        Assert.Equal(0, acc.Accumulate(horizontal: false, delta: 90, threshold: 120, nowMs: 200));
        Assert.Equal(0, acc.Accumulate(horizontal: false, delta: 50, threshold: 120, nowMs: 600));
    }

    [Fact]
    public void Accumulate_CapsSpikeAndIgnoresInvalidInputs()
    {
        var acc = new GestureStepAccumulator();
        Assert.Equal(0, acc.Accumulate(horizontal: false, delta: double.NaN, threshold: 120, nowMs: 100));
        Assert.Equal(0, acc.Accumulate(horizontal: false, delta: 0, threshold: 120, nowMs: 100));
        Assert.Equal(0, acc.Accumulate(horizontal: false, delta: 50, threshold: 0, nowMs: 100));
        Assert.Equal(GestureStepAccumulator.MaxStepsPerEvent, acc.Accumulate(horizontal: false, delta: 10000, threshold: 120, nowMs: 120));
    }

    [Fact]
    public void Accumulate_KeepsHorizontalAndVerticalIndependent()
    {
        var acc = new GestureStepAccumulator();
        Assert.Equal(0, acc.Accumulate(horizontal: false, delta: 80, threshold: 120, nowMs: 100));
        Assert.Equal(0, acc.Accumulate(horizontal: true, delta: 80, threshold: 120, nowMs: 120));
        Assert.Equal(1, acc.Accumulate(horizontal: false, delta: 50, threshold: 120, nowMs: 140));
        Assert.Equal(1, acc.Accumulate(horizontal: true, delta: 50, threshold: 120, nowMs: 160));
    }
}
