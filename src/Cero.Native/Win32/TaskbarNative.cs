using System.Runtime.InteropServices;

namespace Cero.Native.Win32;

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public unsafe struct ThumbButton
{
    public uint Mask;
    public uint Id;
    public uint Bitmap;
    public IntPtr Icon;
    public fixed char Tip[260];
    public uint Flags;
}

/// <summary>Native AOT-safe COM vtable interop for ITaskbarList3 thumbnail buttons and Win32 icon loading.</summary>
public static unsafe partial class TaskbarNative
{
    public const uint ClsCtxInprocServer = 0x1;
    public const uint ThbIcon = 0x2;
    public const uint ThbTooltip = 0x4;
    public const uint ThbFlags = 0x8;
    public const uint ThbfEnabled = 0x0;
    public const uint ThbfDisabled = 0x1;
    public const uint ThbfHidden = 0x8;
    public const uint ThbnClicked = 0x1800;
    public const uint WmCommand = 0x0111;

    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x0010;
    private const int HrInitVtableSlot = 3;
    private const int SetProgressValueVtableSlot = 9;
    private const int SetProgressStateVtableSlot = 10;
    private const int ThumbBarAddButtonsVtableSlot = 15;
    private const int ThumbBarUpdateButtonsVtableSlot = 16;

    public const uint TbpfNoProgress = 0x0;
    public const uint TbpfNormal = 0x2;
    public const uint TbpfPaused = 0x8;

    public static readonly Guid ClsidTaskbarList = new("56FDF344-FD6D-11d0-958A-006097C9A090");
    public static readonly Guid IidTaskbarList3 = new("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF");

    [LibraryImport("ole32.dll")]
    public static partial int CoCreateInstance(
        in Guid clsid,
        IntPtr outerUnknown,
        uint classContext,
        in Guid iid,
        out IntPtr instance);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint RegisterWindowMessage(string message);

    [LibraryImport("user32.dll")]
    public static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll", EntryPoint = "LoadImageW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial IntPtr LoadImageW(
        IntPtr instance,
        string name,
        uint type,
        int cx,
        int cy,
        uint loadFlags);

    public static bool TryCreate(out IntPtr taskbarPtr)
    {
        Guid clsid = ClsidTaskbarList;
        Guid iid = IidTaskbarList3;
        int hr = CoCreateInstance(in clsid, IntPtr.Zero, ClsCtxInprocServer, in iid, out taskbarPtr);
        if (hr < 0 || taskbarPtr == IntPtr.Zero)
        {
            taskbarPtr = IntPtr.Zero;
            return false;
        }

        IntPtr* vtable = *(IntPtr**)taskbarPtr;
        var hrInit = (delegate* unmanaged[Stdcall]<IntPtr, int>)vtable[HrInitVtableSlot];
        if (hrInit(taskbarPtr) < 0)
        {
            Marshal.Release(taskbarPtr);
            taskbarPtr = IntPtr.Zero;
            return false;
        }

        return true;
    }

    public static int SetProgressValue(IntPtr taskbarPtr, IntPtr hwnd, ulong completed, ulong total)
    {
        if (taskbarPtr == IntPtr.Zero || hwnd == IntPtr.Zero)
            return -1;

        IntPtr* vtable = *(IntPtr**)taskbarPtr;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, ulong, ulong, int>)vtable[SetProgressValueVtableSlot];
        return fn(taskbarPtr, hwnd, completed, total);
    }

    public static int SetProgressState(IntPtr taskbarPtr, IntPtr hwnd, uint flags)
    {
        if (taskbarPtr == IntPtr.Zero || hwnd == IntPtr.Zero)
            return -1;

        IntPtr* vtable = *(IntPtr**)taskbarPtr;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int>)vtable[SetProgressStateVtableSlot];
        return fn(taskbarPtr, hwnd, flags);
    }

    public static int AddButtons(IntPtr taskbarPtr, IntPtr hwnd, ThumbButton[] buttons)
    {
        if (taskbarPtr == IntPtr.Zero || hwnd == IntPtr.Zero || buttons.Length == 0)
            return -1;

        fixed (ThumbButton* ptr = buttons)
        {
            IntPtr* vtable = *(IntPtr**)taskbarPtr;
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, ThumbButton*, int>)vtable[ThumbBarAddButtonsVtableSlot];
            return fn(taskbarPtr, hwnd, (uint)buttons.Length, ptr);
        }
    }

    public static int UpdateButtons(IntPtr taskbarPtr, IntPtr hwnd, ThumbButton[] buttons)
    {
        if (taskbarPtr == IntPtr.Zero || hwnd == IntPtr.Zero || buttons.Length == 0)
            return -1;

        fixed (ThumbButton* ptr = buttons)
        {
            IntPtr* vtable = *(IntPtr**)taskbarPtr;
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, ThumbButton*, int>)vtable[ThumbBarUpdateButtonsVtableSlot];
            return fn(taskbarPtr, hwnd, (uint)buttons.Length, ptr);
        }
    }

    public static void SetTooltip(ref ThumbButton button, string text)
    {
        fixed (char* dest = button.Tip)
        {
            int len = Math.Min(text.Length, 259);
            for (int i = 0; i < len; i++)
                dest[i] = text[i];
            dest[len] = '\0';
        }
    }

    /// <summary>Loads an HICON of the requested pixel size from a multi-size .ico file via Win32 LoadImageW.</summary>
    public static IntPtr LoadIconFromFile(string path, int sizePx)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return IntPtr.Zero;

        int clamped = Math.Clamp(sizePx, 16, 48);
        return LoadImageW(IntPtr.Zero, path, ImageIcon, clamped, clamped, LrLoadFromFile);
    }
}

