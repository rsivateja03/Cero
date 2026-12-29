using System.Runtime.InteropServices;

namespace Cero.Native.Win32;

[StructLayout(LayoutKind.Sequential)]
public struct NativeSize
{
    public int Width;
    public int Height;
}

public static unsafe partial class ShellNative
{
    private const int GetImageVtableSlot = 3; // IUnknown(0..2) + GetImage(3)
    private const int SiigbfResizeToFit = 0x0;
    private const int SiigbfThumbnailOnly = 0x8;

    public static readonly Guid IidShellItemImageFactory = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int SetCurrentProcessExplicitAppUserModelID(string appId);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(
        string pszPath,
        IntPtr pbc,
        in Guid riid,
        out IntPtr ppv);

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int StrCmpLogicalW(string left, string right);

    /// <summary>Extracts a Shell thumbnail HBITMAP without creating WinRT StorageFile broker proxies. Caller must free with GdiNative.DeleteObject.</summary>
    public static bool TryGetThumbnailBitmap(string path, int maxSize, out IntPtr hBitmap)
    {
        hBitmap = IntPtr.Zero;
        if (string.IsNullOrWhiteSpace(path) || maxSize <= 0)
            return false;

        Guid iid = IidShellItemImageFactory;
        int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, in iid, out IntPtr factoryPtr);
        if (hr < 0 || factoryPtr == IntPtr.Zero)
            return false;

        try
        {
            IntPtr* vtable = *(IntPtr**)factoryPtr;
            var getImage = (delegate* unmanaged[Stdcall]<IntPtr, NativeSize, int, out IntPtr, int>)vtable[GetImageVtableSlot];
            var size = new NativeSize { Width = maxSize, Height = maxSize };
            if (getImage(factoryPtr, size, SiigbfResizeToFit | SiigbfThumbnailOnly, out IntPtr result) >= 0 && result != IntPtr.Zero)
            {
                hBitmap = result;
                return true;
            }

            return false;
        }
        finally
        {
            Marshal.Release(factoryPtr);
        }
    }
}

