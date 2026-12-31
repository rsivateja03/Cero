using System.Runtime.InteropServices;

namespace Cero.Native.Win32;

[StructLayout(LayoutKind.Sequential)]
public struct WinPoint
{
    public int X;
    public int Y;
}

[StructLayout(LayoutKind.Sequential)]
public struct WinRect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

/// <summary>Raw window-level Win32 declarations (ownership, geometry, foreground, cursor hit-test, subclassing).</summary>
public static partial class WindowNativeMethods
{
    public const int GwlHwndParent = -8;
    public const int SwMinimize = 6;
    public const int SwRestore = 9;
    public const uint MonitorDefaultToNearest = 2;
    public const int MdtEffectiveDpi = 0;
    public const int DwmwaTransitionsForceDisabled = 3;
    public const uint WmSetCursor = 0x0020;
    public const uint WmNcDestroy = 0x0082;
    public const uint WmNcHitTest = 0x0084;
    public const uint WmNcRButtonDown = 0x00A4;
    public const uint WmNcRButtonUp = 0x00A5;
    public const uint WmMouseMove = 0x0200;
    public const uint WmSizing = 0x0214;
    public const uint WmMoving = 0x0216;
    public const uint WmExitSizeMove = 0x0232;

    public const nint HtTransparent = -1;
    public const nint HtClient = 1;
    public const nuint HtCaption = 2;
    public const nuint IdcArrow = 32512;

    public const nuint WmszLeft = 1;
    public const nuint WmszRight = 2;
    public const nuint WmszTop = 3;
    public const nuint WmszTopLeft = 4;
    public const nuint WmszTopRight = 5;
    public const nuint WmszBottom = 6;
    public const nuint WmszBottomLeft = 7;
    public const nuint WmszBottomRight = 8;

    public static void SetOwner(IntPtr childHwnd, IntPtr ownerHwnd) =>
        SetWindowLongPtrW(childHwnd, GwlHwndParent, ownerHwnd);

    public static nint PackPointLParam(int x, int y) =>
        unchecked((nint)((uint)(ushort)x | ((uint)(ushort)y << 16)));

    public static nint PackSetCursorLParam(nint hitTest, uint mouseMessage) =>
        unchecked((nint)(((uint)hitTest & 0xFFFFu) | ((mouseMessage & 0xFFFFu) << 16)));

    /// <summary>Clears any stale Win32 thread cursor (e.g. SIZEWE/APPSTARTING) before a WinUI popup spawns under a stationary pointer.</summary>
    public static void ResetCursorToArrow()
    {
        IntPtr arrow = LoadCursorW(IntPtr.Zero, IdcArrow);
        if (arrow != IntPtr.Zero)
            _ = SetCursor(arrow);
    }

    /// <summary>
    /// Re-runs Win32 hit-testing and WM_SETCURSOR for a stationary pointer over <paramref name="ownerHwnd"/>,
    /// its child HWNDs, or same-process owned popups (e.g. WinUI MenuFlyout PopupWindowSiteBridge) without touching foreign processes.
    /// </summary>
    public static bool RefreshCursorAtPointer(IntPtr ownerHwnd)
    {
        if (ownerHwnd == IntPtr.Zero || !GetCursorPos(out WinPoint pt))
            return false;

        IntPtr target = WindowFromPoint(pt);
        if (target == IntPtr.Zero)
            return false;

        if (target != ownerHwnd && !IsChild(ownerHwnd, target))
        {
            _ = GetWindowThreadProcessId(target, out uint targetPid);
            if (targetPid != GetCurrentProcessId())
                return false;
        }

        nint pointParam = PackPointLParam(pt.X, pt.Y);
        nint hitTest = SendMessageW(target, WmNcHitTest, 0, pointParam);
        if (hitTest == HtTransparent && target != ownerHwnd)
        {
            target = ownerHwnd;
            hitTest = SendMessageW(target, WmNcHitTest, 0, pointParam);
        }

        if (hitTest <= 0)
            return false;

        if (hitTest == HtClient)
            ResetCursorToArrow();

        _ = SendMessageW(target, WmSetCursor, (nuint)target, PackSetCursorLParam(hitTest, WmMouseMove));
        return true;
    }

    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")]
    public static partial IntPtr LoadCursorW(IntPtr hInstance, nuint cursorResourceId);

    [LibraryImport("user32.dll")]
    public static partial IntPtr SetCursor(IntPtr hCursor);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentProcessId();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out WinPoint point);

    [LibraryImport("user32.dll")]
    public static partial IntPtr WindowFromPoint(WinPoint point);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsChild(IntPtr parentHwnd, IntPtr hwnd);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    public static partial nint SendMessageW(IntPtr hwnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    public static partial IntPtr SetWindowLongPtrW(IntPtr hwnd, int index, IntPtr newValue);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(IntPtr hwnd, out WinRect rect);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetClientRect(IntPtr hwnd, out WinRect rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AllowSetForegroundWindow(uint processId);

    [LibraryImport("user32.dll")]
    public static partial uint GetDpiForWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsIconic(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    public static partial IntPtr MonitorFromRect(in WinRect rect, uint flags);

    [LibraryImport("shcore.dll")]
    public static partial int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    public static double GetDpiScaleForRect(WinRect rect, double fallbackScale)
    {
        IntPtr monitor = MonitorFromRect(in rect, MonitorDefaultToNearest);
        if (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, MdtEffectiveDpi, out uint dpiX, out _) >= 0 && dpiX > 0)
            return dpiX / 96.0;

        return fallbackScale;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindow(IntPtr hwnd, int cmdShow);

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool SetWindowSubclass(
        IntPtr hwnd,
        delegate* unmanaged[Stdcall]<IntPtr, uint, nuint, nint, nuint, nuint, nint> subclassProc,
        nuint subclassId,
        nuint refData);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool RemoveWindowSubclass(
        IntPtr hwnd,
        delegate* unmanaged[Stdcall]<IntPtr, uint, nuint, nint, nuint, nuint, nint> subclassProc,
        nuint subclassId);

    [LibraryImport("comctl32.dll")]
    public static partial nint DefSubclassProc(IntPtr hwnd, uint msg, nuint wParam, nint lParam);
}

