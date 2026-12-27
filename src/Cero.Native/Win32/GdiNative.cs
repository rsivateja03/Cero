using System.Runtime.InteropServices;

namespace Cero.Native.Win32;

/// <summary>Minimal Native AOT-safe User32 icon lifetime helper.</summary>
public static partial class GdiNative
{
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyIcon(IntPtr icon);
}

