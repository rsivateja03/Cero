using System.Runtime.InteropServices;

namespace Cero.Native.Win32;

/// <summary>Core Audio COM GUIDs, constants, and P/Invokes (verified against Windows SDK 10.0.26100.0 mmdeviceapi.h &amp; audiopolicy.h).</summary>
public static unsafe partial class AudioDeviceNative
{
    public const uint ClsCtxAll = 0x17;
    public const int EDataFlowRender = 0;
    public const int ERoleConsole = 0;
    public const uint DeviceStateActive = 0x00000001;
    public const uint DeviceStateDisabled = 0x00000002;
    public const uint DeviceStateNotPresent = 0x00000004;
    public const uint DeviceStateUnplugged = 0x00000008;
    public const int AudioSessionStateInactive = 0;
    public const int AudioSessionStateActive = 1;

    public const int SOk = 0;
    public const int SFalse = 1;
    public const int ENoInterface = unchecked((int)0x80004002);
    public const int RpcEChangedMode = unchecked((int)0x80010106);
    public const uint CoInitMultithreaded = 0x0;

    // IMMDeviceEnumerator vtable slots (IUnknown 0..2)
    public const int EnumAudioEndpointsSlot = 3;
    public const int EnumGetDefaultAudioEndpointSlot = 4;
    public const int EnumGetDeviceSlot = 5;
    public const int EnumRegisterCallbackSlot = 6;
    public const int EnumUnregisterCallbackSlot = 7;

    // IMMDeviceCollection vtable slots (IUnknown 0..2)
    public const int CollectionGetCountSlot = 3;
    public const int CollectionItemSlot = 4;

    // IMMDevice vtable slots (IUnknown 0..2)
    public const int DeviceActivateSlot = 3;
    public const int DeviceGetIdSlot = 5;
    public const int DeviceGetStateSlot = 6;

    // IAudioSessionManager2 vtable slots (IUnknown 0..2, IAudioSessionManager 3..4)
    public const int SessionManager2GetSessionEnumeratorSlot = 5;

    // IAudioSessionEnumerator vtable slots (IUnknown 0..2)
    public const int SessionEnumeratorGetCountSlot = 3;
    public const int SessionEnumeratorGetSessionSlot = 4;

    // IAudioSessionControl2 vtable slots (IUnknown 0..2, IAudioSessionControl 3..11)
    public const int SessionControl2GetStateSlot = 3;
    public const int SessionControl2GetProcessIdSlot = 14;

    public static readonly Guid ClsidMMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    public static readonly Guid IidIMMDeviceEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    public static readonly Guid IidIMMNotificationClient = new("7991EEC9-7E89-4D85-8390-6C703CEC60C0");
    public static readonly Guid IidIAudioSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
    public static readonly Guid IidIAudioSessionControl2 = new("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d");
    public static readonly Guid IidIUnknown = new("00000000-0000-0000-C000-000000000046");

    [LibraryImport("ole32.dll")]
    public static partial int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

    [LibraryImport("ole32.dll")]
    public static partial void CoUninitialize();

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

