using System.Runtime.InteropServices;

namespace Cero.Native.Win32;

/// <summary>Minimal Native AOT-safe User32/GDI32 lifetime and bitmap extraction helpers.</summary>
public static unsafe partial class GdiNative
{
    private const uint BiRgb = 0;
    private const uint DibRgbColors = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint BiSize;
        public int BiWidth;
        public int BiHeight;
        public ushort BiPlanes;
        public ushort BiBitCount;
        public uint BiCompression;
        public uint BiSizeImage;
        public int BiXPelsPerMeter;
        public int BiYPelsPerMeter;
        public uint BiClrUsed;
        public uint BiClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapObject
    {
        public int BmType;
        public int BmWidth;
        public int BmHeight;
        public int BmWidthBytes;
        public ushort BmPlanes;
        public ushort BmBitsPixel;
        public IntPtr BmBits;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyIcon(IntPtr icon);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetDC(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteObject(IntPtr hObject);

    [LibraryImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static partial int GetObjectW(IntPtr hObject, int cbBuffer, out BitmapObject lpvObject);

    [LibraryImport("gdi32.dll")]
    private static partial int GetDIBits(
        IntPtr hdc,
        IntPtr hbm,
        uint start,
        uint cLines,
        byte* lpvBits,
        ref BitmapInfoHeader lpbmi,
        uint usage);

    /// <summary>Copies an HBITMAP into top-down tightly packed BGRA8 pixels.</summary>
    public static bool TryExtractBgraPixels(IntPtr hBitmap, out byte[] pixels, out int width, out int height)
    {
        pixels = [];
        width = 0;
        height = 0;
        if (hBitmap == IntPtr.Zero)
            return false;

        if (GetObjectW(hBitmap, sizeof(BitmapObject), out BitmapObject bmp) <= 0 ||
            bmp.BmWidth <= 0 || bmp.BmHeight <= 0 || bmp.BmWidth > 4096 || bmp.BmHeight > 4096)
        {
            return false;
        }

        int w = bmp.BmWidth;
        int h = bmp.BmHeight;
        int byteCount = checked(w * h * 4);
        byte[] buffer = new byte[byteCount];

        var header = new BitmapInfoHeader
        {
            BiSize = (uint)sizeof(BitmapInfoHeader),
            BiWidth = w,
            BiHeight = -h, // top-down scanline order
            BiPlanes = 1,
            BiBitCount = 32,
            BiCompression = BiRgb,
            BiSizeImage = (uint)byteCount
        };

        IntPtr hdc = GetDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero)
            return false;

        try
        {
            fixed (byte* bufferPtr = buffer)
            {
                int lines = GetDIBits(hdc, hBitmap, 0, (uint)h, bufferPtr, ref header, DibRgbColors);
                if (lines != h)
                    return false;
            }
        }
        finally
        {
            _ = ReleaseDC(IntPtr.Zero, hdc);
        }

        pixels = buffer;
        width = w;
        height = h;
        return true;
    }
}

