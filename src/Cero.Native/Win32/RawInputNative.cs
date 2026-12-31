using System.Runtime.InteropServices;

namespace Cero.Native.Win32;

public enum RawWheelSource
{
    None = 0,
    TouchpadHid = 1,
    MouseWheel = 2
}

[StructLayout(LayoutKind.Sequential)]
public struct RawInputDevice
{
    public ushort UsagePage;
    public ushort Usage;
    public uint Flags;
    public IntPtr HwndTarget;
}

[StructLayout(LayoutKind.Sequential)]
public struct RawInputHeader
{
    public uint DwType;
    public uint DwSize;
    public IntPtr HDevice;
    public nuint WParam;
}

[StructLayout(LayoutKind.Sequential)]
public struct RawMouse
{
    public ushort UsFlags;
    private ushort _padding; // Matches C union ULONG ulButtons 4-byte alignment before usButtonFlags.
    public ushort UsButtonFlags;
    public ushort UsButtonData;
    public uint UlRawButtons;
    public int LastX;
    public int LastY;
    public uint UlExtraInformation;
}

[StructLayout(LayoutKind.Sequential)]
public struct RawInputMousePacket
{
    public RawInputHeader Header;
    public RawMouse Mouse;
}

/// <summary>
/// Minimal Native AOT-safe Win32 Raw Input interop distinguishing Precision Touchpad HID reports
/// (UsagePage 0x0D / Usage 0x05) from real mouse-wheel events (RIM_TYPEMOUSE + RI_MOUSE_WHEEL/HWHEEL).
/// Verified against Windows SDK 10.0.26100.0 WinUser.h.
/// </summary>
public static unsafe partial class RawInputNative
{
    public const uint WmInput = 0x00FF;

    private const uint RimTypeMouse = 0;
    private const uint RimTypeHid = 2;
    private const ushort RiMouseWheel = 0x0400;
    private const ushort RiMouseHWheel = 0x0800;
    private const uint RidInput = 0x10000003;
    private const uint RidHeader = 0x10000005;
    private const uint RidevRemove = 0x00000001;
    private const ushort UsagePageGenericDesktop = 0x01;
    private const ushort UsageMouse = 0x02;
    private const ushort UsagePageDigitizers = 0x0D;
    private const ushort UsageTouchPad = 0x05;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterRawInputDevices(RawInputDevice* devices, uint numDevices, uint cbSize);

    [LibraryImport("user32.dll")]
    private static partial uint GetRawInputData(
        IntPtr hRawInput,
        uint uiCommand,
        void* pData,
        ref uint pcbSize,
        uint cbSizeHeader);

    public static bool RegisterMouseAndTouchpad(IntPtr targetHwnd) =>
        targetHwnd != IntPtr.Zero && SetRegistration(flags: 0, targetHwnd);

    public static void UnregisterMouseAndTouchpad() =>
        _ = SetRegistration(flags: RidevRemove, targetHwnd: IntPtr.Zero);

    /// <summary>Classifies a WM_INPUT lParam into touchpad HID vs physical mouse wheel with zero heap allocations.</summary>
    public static RawWheelSource ClassifyWheelInput(IntPtr hRawInput)
    {
        if (hRawInput == IntPtr.Zero)
            return RawWheelSource.None;

        uint headerSize = (uint)sizeof(RawInputHeader);
        RawInputHeader header;
        uint size = headerSize;
        if (GetRawInputData(hRawInput, RidHeader, &header, ref size, headerSize) != headerSize)
            return RawWheelSource.None;

        if (header.DwType == RimTypeHid)
            return RawWheelSource.TouchpadHid;

        if (header.DwType == RimTypeMouse && header.HDevice != IntPtr.Zero)
        {
            RawInputMousePacket packet;
            uint packetSize = (uint)sizeof(RawInputMousePacket);
            uint copied = GetRawInputData(hRawInput, RidInput, &packet, ref packetSize, headerSize);
            if (copied >= packetSize &&
                copied != uint.MaxValue &&
                (packet.Mouse.UsButtonFlags & (RiMouseWheel | RiMouseHWheel)) != 0)
            {
                return RawWheelSource.MouseWheel;
            }
        }

        return RawWheelSource.None;
    }

    private static bool SetRegistration(uint flags, IntPtr targetHwnd)
    {
        RawInputDevice* devices = stackalloc RawInputDevice[2];
        devices[0] = new RawInputDevice
        {
            UsagePage = UsagePageGenericDesktop,
            Usage = UsageMouse,
            Flags = flags,
            HwndTarget = targetHwnd
        };
        devices[1] = new RawInputDevice
        {
            UsagePage = UsagePageDigitizers,
            Usage = UsageTouchPad,
            Flags = flags,
            HwndTarget = targetHwnd
        };

        return RegisterRawInputDevices(devices, 2, (uint)sizeof(RawInputDevice));
    }
}
