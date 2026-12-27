using System.Runtime.InteropServices;

namespace Cero.Native.Win32;

/// <summary>Shared Native AOT-safe combase.dll WinRT activation factory helpers.</summary>
public static unsafe partial class ComBaseNative
{
    [LibraryImport("combase.dll")]
    private static partial int WindowsCreateString(char* sourceString, uint length, out IntPtr hstring);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(IntPtr hstring);

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(IntPtr activatableClassId, in Guid iid, out IntPtr factory);

    public static bool TryGetActivationFactory(
        string className,
        in Guid iid,
        out IntPtr factoryPtr,
        out string? failureReason)
    {
        factoryPtr = IntPtr.Zero;
        failureReason = null;

        if (string.IsNullOrWhiteSpace(className))
        {
            failureReason = "Activatable class name is empty.";
            return false;
        }

        IntPtr hstring = IntPtr.Zero;
        try
        {
            fixed (char* namePtr = className)
            {
                int hsHr = WindowsCreateString(namePtr, (uint)className.Length, out hstring);
                if (hsHr < 0 || hstring == IntPtr.Zero)
                {
                    failureReason = $"WindowsCreateString('{className}') failed (HRESULT 0x{hsHr:X8}).";
                    return false;
                }
            }

            int roHr = RoGetActivationFactory(hstring, in iid, out factoryPtr);
            if (roHr < 0 || factoryPtr == IntPtr.Zero)
            {
                factoryPtr = IntPtr.Zero;
                failureReason = $"RoGetActivationFactory('{className}') failed (HRESULT 0x{roHr:X8}).";
                return false;
            }

            return true;
        }
        finally
        {
            if (hstring != IntPtr.Zero)
                _ = WindowsDeleteString(hstring);
        }
    }
}

