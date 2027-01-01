using System.Runtime.InteropServices;

namespace Cero.Native.Win32;

[Flags]
public enum ExecutionState : uint
{
    SystemRequired = 0x00000001,
    DisplayRequired = 0x00000002,
    Continuous = 0x80000000
}

public static partial class PowerNative
{
    public const uint WmPowerBroadcast = 0x0218;
    public const nuint PbtApmSuspend = 0x0004;
    public const uint DeviceNotifyWindowHandle = 0x00000000;
    public const uint WmWtsSessionChange = 0x02B1;
    public const nuint WtsSessionLock = 0x7;
    public const uint NotifyForThisSession = 0;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial ExecutionState SetThreadExecutionState(ExecutionState flags);

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial IntPtr RegisterSuspendResumeNotification(IntPtr hRecipient, uint flags);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterSuspendResumeNotification(IntPtr handle);

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WTSRegisterSessionNotification(IntPtr hWnd, uint dwFlags);

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WTSUnRegisterSessionNotification(IntPtr hWnd);
}
