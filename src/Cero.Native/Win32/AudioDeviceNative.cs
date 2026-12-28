using System.Runtime.InteropServices;

namespace Cero.Native.Win32;

/// <summary>Core Audio COM GUIDs, constants, and P/Invokes (verified against Windows SDK 10.0.26100.0 mmdeviceapi.h).</summary>
public static unsafe partial class AudioDeviceNative
{
    public const uint ClsCtxAll = 0x17;
    public const int EDataFlowRender = 0;
    public const int ERoleConsole = 0;
    public const uint DeviceStateActive = 0x00000001;
    public const uint DeviceStateDisabled = 0x00000002;
    public const uint DeviceStateNotPresent = 0x00000004;
    public const uint DeviceStateUnplugged = 0x00000008;

    public const int SOk = 0;
    public const int ENoInterface = unchecked((int)0x80004002);

    // IMMDeviceEnumerator vtable slots (IUnknown 0..2)
    public const int EnumGetDefaultAudioEndpointSlot = 4;
    public const int EnumGetDeviceSlot = 5;
    public const int EnumRegisterCallbackSlot = 6;
    public const int EnumUnregisterCallbackSlot = 7;

    // IMMDevice vtable slots (IUnknown 0..2)
    public const int DeviceGetIdSlot = 5;
    public const int DeviceGetStateSlot = 6;

    public static readonly Guid ClsidMMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    public static readonly Guid IidIMMDeviceEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    public static readonly Guid IidIMMNotificationClient = new("7991EEC9-7E89-4D85-8390-6C703CEC60C0");
    public static readonly Guid IidIUnknown = new("00000000-0000-0000-C000-000000000046");

    [LibraryImport("ole32.dll")]
    public static partial int CoCreateInstance(
        in Guid rclsid,
        IntPtr pUnkOuter,
        uint dwClsContext,
        in Guid riid,
        out IntPtr ppv);

    [LibraryImport("ole32.dll")]
    public static partial void CoTaskMemFree(IntPtr ptr);
}

