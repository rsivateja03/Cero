using System.Runtime.InteropServices;

namespace Cero.Native.Win32;

/// <summary>
/// Native AOT-safe interop binding Windows.Media.SystemMediaTransportControls directly to an HWND
/// via ISystemMediaTransportControlsInterop::GetForWindow (verified against Windows SDK 10.0.26100.0
/// systemmediatransportcontrolsinterop.h and winrt/windows.media.h), avoiding a dummy MediaPlayer
/// and its hidden "MediaPlayer SMTC window".
/// </summary>
public static unsafe partial class SmtcNative
{
    private const int GetForWindowVtableSlot = 6; // IUnknown(0..2) + IInspectable(3..5) + GetForWindow(6)
    private const string SmtcClassName = "Windows.Media.SystemMediaTransportControls";

    public static readonly Guid IidSmtcInterop = new("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a");
    public static readonly Guid IidSmtc = new("99fa3ff4-1742-42a6-902e-087d41f965ec");

    public static bool TryGetForWindow(
        IntPtr hwnd,
        out IntPtr smtcAbiPtr,
        out string? failureReason)
    {
        smtcAbiPtr = IntPtr.Zero;
        failureReason = null;

        if (hwnd == IntPtr.Zero)
        {
            failureReason = "Window handle is zero.";
            return false;
        }

        IntPtr factoryPtr = IntPtr.Zero;
        try
        {
            Guid interopIid = IidSmtcInterop;
            if (!ComBaseNative.TryGetActivationFactory(SmtcClassName, in interopIid, out factoryPtr, out failureReason))
                return false;

            IntPtr* vtable = *(IntPtr**)factoryPtr;
            var getForWindow = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, in Guid, IntPtr*, int>)vtable[GetForWindowVtableSlot];
            Guid smtcIid = IidSmtc;
            IntPtr resultAbi = IntPtr.Zero;
            int getHr = getForWindow(factoryPtr, hwnd, in smtcIid, &resultAbi);
            if (getHr < 0 || resultAbi == IntPtr.Zero)
            {
                failureReason = $"ISystemMediaTransportControlsInterop::GetForWindow failed (HRESULT 0x{getHr:X8}).";
                return false;
            }

            smtcAbiPtr = resultAbi;
            return true;
        }
        finally
        {
            if (factoryPtr != IntPtr.Zero) Marshal.Release(factoryPtr);
        }
    }
}

