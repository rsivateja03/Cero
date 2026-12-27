using Cero.Native.Win32;

namespace Cero.Platform;

/// <summary>Owns display/system wake lock during active playback, restoring it on Dispose.</summary>
public sealed class DisplayServices : IDisposable
{
    private bool _isAwakeLocked;

    public void SetAwakeLock(bool keepAwake)
    {
        if (keepAwake == _isAwakeLocked)
            return;

        _isAwakeLocked = keepAwake;

        ExecutionState flags = keepAwake
            ? ExecutionState.Continuous | ExecutionState.DisplayRequired | ExecutionState.SystemRequired
            : ExecutionState.Continuous;

        _ = PowerNative.SetThreadExecutionState(flags);
    }

    public void Dispose() => SetAwakeLock(false);
}

