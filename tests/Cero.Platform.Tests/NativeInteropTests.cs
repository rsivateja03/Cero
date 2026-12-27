using System.Runtime.InteropServices;
using Cero.Native.Mpv;
using Cero.Native.Win32;

namespace Cero.Platform.Tests;

public sealed class NativeInteropTests
{
    [Fact]
    public void MpvUtf8_RoundTripsAsciiAndUnicodeAndHandlesZero()
    {
        Assert.Null(MpvUtf8.Read(IntPtr.Zero));
        MpvUtf8.Free(IntPtr.Zero);

        const string sample = "Cero — 日本語 🎬";
        IntPtr ptr = MpvUtf8.Alloc(sample);
        try
        {
            Assert.NotEqual(IntPtr.Zero, ptr);
            Assert.Equal(sample, MpvUtf8.Read(ptr));
        }
        finally
        {
            MpvUtf8.Free(ptr);
        }
    }

    [Fact]
    public unsafe void TaskbarNative_LoadsRealTaskbarIconsAndSetsTooltip()
    {
        Assert.Equal(IntPtr.Zero, TaskbarNative.LoadIconFromFile(Path.Combine(Path.GetTempPath(), "missing-cero-icon.ico"), 16));

        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        string? iconDir = null;
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "assets", "taskbar");
            if (Directory.Exists(candidate))
            {
                iconDir = candidate;
                break;
            }
            dir = dir.Parent;
        }

        Assert.NotNull(iconDir);
        foreach (string name in new[] { "prev.ico", "play.ico", "pause.ico", "next.ico" })
        {
            string path = Path.Combine(iconDir!, name);
            IntPtr icon = TaskbarNative.LoadIconFromFile(path, 24);
            try
            {
                Assert.NotEqual(IntPtr.Zero, icon);
            }
            finally
            {
                if (icon != IntPtr.Zero)
                    Assert.True(GdiNative.DestroyIcon(icon));
            }
        }

        ThumbButton button = default;
        TaskbarNative.SetTooltip(ref button, "Play / Pause");
        Assert.Equal("Play / Pause", new string(button.Tip));
    }

    [Fact]
    public void TaskbarNative_RegistersTaskbarButtonCreatedAndCreatesComObject()
    {
        uint msg = TaskbarNative.RegisterWindowMessage("TaskbarButtonCreated");
        Assert.NotEqual(0u, msg);

        bool created = TaskbarNative.TryCreate(out IntPtr taskbarPtr);
        if (created)
        {
            Assert.NotEqual(IntPtr.Zero, taskbarPtr);
            Marshal.Release(taskbarPtr);
        }
    }

    [Fact]
    public void Win32Helpers_ReturnSafeDefaultsForZeroHandle()
    {
        Assert.Equal(0u, WindowNativeMethods.GetDpiForWindow(IntPtr.Zero));
        Assert.False(WindowNativeMethods.GetWindowRect(IntPtr.Zero, out _));
        Assert.False(WindowNativeMethods.GetClientRect(IntPtr.Zero, out _));
        Assert.False(WindowNativeMethods.RefreshCursorAtPointer(IntPtr.Zero));
    }

    [Fact]
    public void Win32CursorPacking_PreservesNegativeCoordinatesAndHitTest()
    {
        nint packedPoint = WindowNativeMethods.PackPointLParam(-120, -45);
        Assert.Equal((short)-120, unchecked((short)((uint)packedPoint & 0xFFFFu)));
        Assert.Equal((short)-45, unchecked((short)(((uint)packedPoint >> 16) & 0xFFFFu)));

        nint packedCursor = WindowNativeMethods.PackSetCursorLParam(WindowNativeMethods.HtTransparent, WindowNativeMethods.WmMouseMove);
        Assert.Equal((short)WindowNativeMethods.HtTransparent, unchecked((short)((uint)packedCursor & 0xFFFFu)));
        Assert.Equal(WindowNativeMethods.WmMouseMove, ((uint)packedCursor >> 16) & 0xFFFFu);
    }

    [Fact]
    public void CursorNative_CreatesBlankCursorAndHandlesZeroSafely()
    {
        Assert.False(CursorNative.TryCreateInputCursorFromHCursor(IntPtr.Zero, out IntPtr zeroAbi, out string? zeroReason));
        Assert.Equal(IntPtr.Zero, zeroAbi);
        Assert.False(string.IsNullOrWhiteSpace(zeroReason));

        IntPtr hCursor = CursorNative.CreateBlankCursor();
        try
        {
            Assert.NotEqual(IntPtr.Zero, hCursor);
        }
        finally
        {
            if (hCursor != IntPtr.Zero)
                Assert.True(CursorNative.DestroyCursor(hCursor));
        }
    }

    [Fact]
    public void ShellNative_StrCmpLogicalW_OrdersNumerically()
    {
        Assert.True(ShellNative.StrCmpLogicalW("ep2.mkv", "ep10.mkv") < 0);
        Assert.Equal(0, ShellNative.StrCmpLogicalW("Episode 1", "episode 1"));
    }
}

