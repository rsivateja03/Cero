using System.Runtime.InteropServices;
using Cero.Native.Win32;

namespace Cero.Platform.Tests;

public sealed class RawInputNativeTests
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint exStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [Fact]
    public unsafe void StructSizes_MatchWin64Abi()
    {
        Assert.Equal(24, sizeof(RawInputHeader));
        Assert.Equal(24, sizeof(RawMouse));
        Assert.Equal(4, (int)Marshal.OffsetOf<RawMouse>(nameof(RawMouse.UsButtonFlags)));
        Assert.Equal(6, (int)Marshal.OffsetOf<RawMouse>(nameof(RawMouse.UsButtonData)));
        Assert.Equal(48, sizeof(RawInputMousePacket));
        Assert.Equal(16, sizeof(RawInputDevice));
    }

    [Fact]
    public void ClassifyWheelInput_HandlesZeroHandleGracefully() =>
        Assert.Equal(RawWheelSource.None, RawInputNative.ClassifyWheelInput(IntPtr.Zero));

    [Fact]
    public void RegisterAndUnregister_SucceedOnRealHwnd()
    {
        Assert.False(RawInputNative.RegisterMouseAndTouchpad(IntPtr.Zero));

        IntPtr hwnd = CreateWindowExW(0, "STATIC", "CeroRawInputTest", 0, 0, 0, 100, 100, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Assert.NotEqual(IntPtr.Zero, hwnd);
        try
        {
            Assert.True(RawInputNative.RegisterMouseAndTouchpad(hwnd));
        }
        finally
        {
            RawInputNative.UnregisterMouseAndTouchpad();
            _ = DestroyWindow(hwnd);
        }

        // TouchpadSettings must never throw regardless of HKCU key presence.
        _ = TouchpadSettings.GetNaturalScrollFlags();
    }
}
