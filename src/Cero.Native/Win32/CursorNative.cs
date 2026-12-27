using System.Runtime.InteropServices;

namespace Cero.Native.Win32;

/// <summary>
/// Creates an in-memory 32×32 transparent Win32 HCURSOR and wraps it as a WinUI InputCursor ABI pointer
/// via Microsoft.UI.Input.IInputCursorStaticsInterop::CreateFromHCursor (Windows App SDK InputCursor.Interop.h).
/// </summary>
public static unsafe partial class CursorNative
{
    private const int CursorSize = 32;
    private const string InputCursorClassName = "Microsoft.UI.Input.InputCursor";
    private const int CreateFromHCursorVtableSlot = 6; // IUnknown (0..2) + IInspectable (3..5) + CreateFromHCursor (6)

    // Verified against Windows App SDK 2.7.2 include\Microsoft.UI.Input.InputCursor.Interop.h.
    private static readonly Guid InputCursorStaticsInteropIid = new("ac6f5065-90c4-46ce-beb7-05e138e54117");

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int FIcon;
        public uint XHotspot;
        public uint YHotspot;
        public IntPtr HbmMask;
        public IntPtr HbmColor;
    }

    public static IntPtr CreateBlankCursor()
    {
        byte[] andMask = new byte[CursorSize * (CursorSize / 8)];
        Array.Fill(andMask, (byte)0xFF);
        byte[] colorBits = new byte[CursorSize * CursorSize * 4];

        IntPtr hbmMask = IntPtr.Zero;
        IntPtr hbmColor = IntPtr.Zero;
        try
        {
            fixed (byte* andPtr = andMask)
                hbmMask = CreateBitmap(CursorSize, CursorSize, 1, 1, andPtr);

            fixed (byte* colorPtr = colorBits)
                hbmColor = CreateBitmap(CursorSize, CursorSize, 1, 32, colorPtr);

            if (hbmMask == IntPtr.Zero || hbmColor == IntPtr.Zero)
                return IntPtr.Zero;

            var info = new IconInfo
            {
                FIcon = 0,
                XHotspot = 0,
                YHotspot = 0,
                HbmMask = hbmMask,
                HbmColor = hbmColor
            };

            return CreateIconIndirect(ref info);
        }
        finally
        {
            if (hbmMask != IntPtr.Zero)
                _ = DeleteObject(hbmMask);
            if (hbmColor != IntPtr.Zero)
                _ = DeleteObject(hbmColor);
        }
    }

    public static bool TryCreateInputCursorFromHCursor(
        IntPtr hCursor,
        out IntPtr inputCursorAbi,
        out string? failureReason)
    {
        inputCursorAbi = IntPtr.Zero;
        failureReason = null;

        if (hCursor == IntPtr.Zero)
        {
            failureReason = "Cursor handle is zero.";
            return false;
        }

        if (!ComBaseNative.TryGetActivationFactory(
                InputCursorClassName,
                in InputCursorStaticsInteropIid,
                out IntPtr factoryPtr,
                out failureReason))
        {
            return false;
        }

        try
        {
            IntPtr* vtable = *(IntPtr**)factoryPtr;
            var createFromHCursor = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)vtable[CreateFromHCursorVtableSlot];
            IntPtr result = IntPtr.Zero;
            int hr = createFromHCursor(factoryPtr, hCursor, &result);
            if (hr < 0 || result == IntPtr.Zero)
            {
                failureReason = $"IInputCursorStaticsInterop::CreateFromHCursor failed (HRESULT 0x{hr:X8}).";
                return false;
            }

            inputCursorAbi = result;
            return true;
        }
        finally
        {
            _ = Marshal.Release(factoryPtr);
        }
    }

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateBitmap(int width, int height, uint planes, uint bitCount, byte* bits);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr hObject);

    [LibraryImport("user32.dll")]
    private static partial IntPtr CreateIconIndirect(ref IconInfo iconInfo);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyCursor(IntPtr hCursor);
}

