using Cero.Core.Playback;

namespace Cero.Core.Tests;

public sealed class SeekCoalescerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SingleClick_ValueChangedBeforePress_DeduplicatesReleaseSeek()
    {
        var coalescer = new SeekCoalescer();

        SeekCommand? first = coalescer.OnValueChanged(120.0, T0);
        Assert.Equal(new SeekCommand(120.0, SeekCoalescer.AbsoluteMode), first);

        coalescer.BeginPress();
        SeekCommand? release = coalescer.EndPress(120.0, hasMedia: true, T0.AddMilliseconds(50));
        Assert.Null(release);

        // Clicking the same position again in a new gesture dispatches cleanly.
        Assert.Equal(new SeekCommand(120.0, SeekCoalescer.AbsoluteMode), coalescer.OnValueChanged(120.0, T0.AddSeconds(2)));
    }

    [Fact]
    public void SingleClick_PressBeforeValueChanged_DefersUntilRelease()
    {
        var coalescer = new SeekCoalescer();

        coalescer.BeginPress();
        Assert.Null(coalescer.OnValueChanged(75.0, T0));

        SeekCommand? release = coalescer.EndPress(75.0, hasMedia: true, T0.AddMilliseconds(40));
        Assert.Equal(new SeekCommand(75.0, SeekCoalescer.AbsoluteMode), release);
    }

    [Fact]
    public void Drag_CoalescesToLatestTargetAndFlushesOnPlaybackRestart()
    {
        var coalescer = new SeekCoalescer();

        coalescer.BeginPress();
        coalescer.BeginDrag();

        Assert.Equal(new SeekCommand(10.0, SeekCoalescer.AbsoluteKeyframesMode), coalescer.OnValueChanged(10.0, T0));
        Assert.True(coalescer.IsInFlightActive(T0.AddMilliseconds(50)));

        // Intermediate targets collapse to the latest one.
        Assert.Null(coalescer.OnValueChanged(20.0, T0.AddMilliseconds(10)));
        Assert.Null(coalescer.OnValueChanged(30.0, T0.AddMilliseconds(20)));
        Assert.Null(coalescer.OnValueChanged(40.0, T0.AddMilliseconds(30)));

        SeekCommand? flushed = coalescer.OnPlaybackRestarted(hasMedia: true, T0.AddMilliseconds(45));
        Assert.Equal(new SeekCommand(40.0, SeekCoalescer.AbsoluteKeyframesMode), flushed);

        // Final release uses plain "absolute" so libmpv applies hr-seek.
        SeekCommand? release = coalescer.EndPress(40.0, hasMedia: true, T0.AddMilliseconds(60));
        Assert.Equal(new SeekCommand(40.0, SeekCoalescer.AbsoluteMode), release);
    }

    [Fact]
    public void InFlightTimeout_PreventsStuckSeekAndResetClearsState()
    {
        var coalescer = new SeekCoalescer(TimeSpan.FromMilliseconds(500));
        coalescer.BeginPress();
        coalescer.BeginDrag();

        Assert.NotNull(coalescer.OnValueChanged(10.0, T0));
        Assert.True(coalescer.IsInFlightActive(T0.AddMilliseconds(499)));
        Assert.False(coalescer.IsInFlightActive(T0.AddMilliseconds(500)));

        // After timeout expires, next drag seek dispatches without waiting for PlaybackRestart.
        Assert.Equal(new SeekCommand(25.0, SeekCoalescer.AbsoluteKeyframesMode), coalescer.OnValueChanged(25.0, T0.AddMilliseconds(500)));

        coalescer.Reset();
        Assert.False(coalescer.IsScrubbing);
        Assert.False(coalescer.HasDragged);
        Assert.False(coalescer.IsInFlightActive(T0.AddMilliseconds(501)));
        Assert.Null(coalescer.OnPlaybackRestarted(hasMedia: true, T0.AddMilliseconds(501)));
    }
}

