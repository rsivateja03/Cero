using System.Runtime.InteropServices;

namespace Cero.Native.Mpv;

/// <summary>Safe UTF-8 unmanaged string marshaling helpers for libmpv.</summary>
public static class MpvUtf8
{
    public static IntPtr Alloc(string value) => Marshal.StringToCoTaskMemUTF8(value);

    public static void Free(IntPtr ptr)
    {
        if (ptr != IntPtr.Zero)
            Marshal.FreeCoTaskMem(ptr);
    }

    public static string? Read(IntPtr utf8Ptr) =>
        utf8Ptr == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(utf8Ptr);
}

