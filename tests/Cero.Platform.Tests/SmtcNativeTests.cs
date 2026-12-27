using Cero.Native.Win32;

namespace Cero.Platform.Tests;

public sealed class SmtcNativeTests
{
    [Fact]
    public void TryGetForWindow_ZeroHandleFailsCleanly()
    {
        bool ok = SmtcNative.TryGetForWindow(IntPtr.Zero, out IntPtr abiPtr, out string? failureReason);

        Assert.False(ok);
        Assert.Equal(IntPtr.Zero, abiPtr);
        Assert.False(string.IsNullOrWhiteSpace(failureReason));
    }

    [Fact]
    public void SystemMediaControls_ZeroHandleDoesNotThrow()
    {
        using var controls = new SystemMediaControls(IntPtr.Zero);
        controls.UpdatePlaybackState(hasMedia: true, isPaused: false);
        controls.UpdateNavigation(canPrevious: true, canNext: false);
        controls.ClearMetadata();
    }
}

