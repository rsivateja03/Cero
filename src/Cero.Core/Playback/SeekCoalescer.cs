namespace Cero.Core.Playback;

public readonly record struct SeekCommand(double TargetSeconds, string Mode);

/// <summary>
/// Pure, clock-injectable state machine for seek coalescing, click/drag deduplication,
/// and in-flight gating while seeking on libmpv.
/// </summary>
public sealed class SeekCoalescer
{
    public const string AbsoluteMode = "absolute";
    public const string AbsoluteKeyframesMode = "absolute+keyframes";
    public const double SameSeekEpsilonSeconds = 0.001;
    public static readonly TimeSpan DefaultInFlightTimeout = TimeSpan.FromMilliseconds(500);

    private readonly TimeSpan _inFlightTimeout;
    private bool _isScrubbing;
    private bool _hasDragged;
    private bool _seekInFlight;
    private DateTimeOffset _lastSeekSentUtc = DateTimeOffset.MinValue;
    private double? _pendingDragTarget;
    private double? _lastDispatchedTarget;
    private string? _lastDispatchedMode;

    public SeekCoalescer(TimeSpan? inFlightTimeout = null)
    {
        _inFlightTimeout = inFlightTimeout is { } t && t > TimeSpan.Zero ? t : DefaultInFlightTimeout;
    }

    public bool IsScrubbing => _isScrubbing;
    public bool HasDragged => _hasDragged;

    public bool IsInFlightActive(DateTimeOffset nowUtc) =>
        _seekInFlight && nowUtc - _lastSeekSentUtc < _inFlightTimeout;

    public void BeginPress()
    {
        _isScrubbing = true;
        _hasDragged = false;
        _pendingDragTarget = null;
    }

    public void BeginDrag()
    {
        if (_isScrubbing)
            _hasDragged = true;
    }

    /// <summary>Handles a slider value change and returns a seek command only when one should be sent immediately.</summary>
    public SeekCommand? OnValueChanged(double newValueSeconds, DateTimeOffset nowUtc)
    {
        if (_isScrubbing)
        {
            if (!_hasDragged)
                return null; // Defer until either drag starts or pointer releases (single click).

            if (IsSameSeek(newValueSeconds, AbsoluteKeyframesMode))
                return null;

            if (IsInFlightActive(nowUtc))
            {
                _pendingDragTarget = newValueSeconds;
                return null;
            }

            return RecordDispatch(newValueSeconds, AbsoluteKeyframesMode, nowUtc);
        }

        if (IsSameSeek(newValueSeconds, AbsoluteMode))
            return null;

        return RecordDispatch(newValueSeconds, AbsoluteMode, nowUtc);
    }

    /// <summary>Completes a press/drag gesture and returns a final seek command if it differs from the last dispatched seek.</summary>
    public SeekCommand? EndPress(double finalValueSeconds, bool hasMedia, DateTimeOffset nowUtc)
    {
        if (!_isScrubbing)
            return null;

        _isScrubbing = false;
        _hasDragged = false;
        _pendingDragTarget = null;

        SeekCommand? command = null;
        if (hasMedia && !IsSameSeek(finalValueSeconds, AbsoluteMode))
            command = RecordDispatch(finalValueSeconds, AbsoluteMode, nowUtc);

        // Clear dedup state after the gesture ends so clicking the same timestamp later still seeks.
        _lastDispatchedTarget = null;
        _lastDispatchedMode = null;
        return command;
    }

    /// <summary>Marks the active seek finished and flushes the latest pending drag target, if still scrubbing.</summary>
    public SeekCommand? OnPlaybackRestarted(bool hasMedia, DateTimeOffset nowUtc)
    {
        _seekInFlight = false;

        if (!_isScrubbing || !_hasDragged || !hasMedia || _pendingDragTarget is not double pending)
            return null;

        _pendingDragTarget = null;
        if (IsSameSeek(pending, AbsoluteKeyframesMode))
            return null;

        return RecordDispatch(pending, AbsoluteKeyframesMode, nowUtc);
    }

    public void Reset()
    {
        _isScrubbing = false;
        _hasDragged = false;
        _seekInFlight = false;
        _pendingDragTarget = null;
        _lastDispatchedTarget = null;
        _lastDispatchedMode = null;
    }

    private bool IsSameSeek(double target, string mode) =>
        _lastDispatchedTarget is double lastTarget &&
        string.Equals(_lastDispatchedMode, mode, StringComparison.Ordinal) &&
        Math.Abs(lastTarget - target) <= SameSeekEpsilonSeconds;

    private SeekCommand RecordDispatch(double target, string mode, DateTimeOffset nowUtc)
    {
        _seekInFlight = true;
        _lastSeekSentUtc = nowUtc;
        _lastDispatchedTarget = target;
        _lastDispatchedMode = mode;
        return new SeekCommand(target, mode);
    }
}

