using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Cero.Native.Mpv;

/// <summary>Raw AOT-safe libmpv-2.dll C API declarations.</summary>
public static partial class MpvNative
{
    private const string LibraryName = "libmpv-2.dll";

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr mpv_create();

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int mpv_initialize(IntPtr ctxHandle);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void mpv_terminate_destroy(IntPtr ctxHandle);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void mpv_wakeup(IntPtr ctxHandle);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int mpv_set_option_string(IntPtr ctxHandle, IntPtr namePtr, IntPtr dataPtr);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int mpv_observe_property(IntPtr ctxHandle, ulong replyUserdata, IntPtr namePtr, MpvFormat format);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int mpv_request_log_messages(IntPtr ctxHandle, IntPtr minLevelPtr);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr mpv_wait_event(IntPtr ctxHandle, double timeoutSeconds);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int mpv_set_property_async(IntPtr ctxHandle, ulong replyUserdata, IntPtr namePtr, MpvFormat format, IntPtr dataPtr);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int mpv_set_property_string(IntPtr ctxHandle, IntPtr namePtr, IntPtr dataPtr);

    [LibraryImport(LibraryName, EntryPoint = "mpv_get_property")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int mpv_get_property_int64(IntPtr ctxHandle, IntPtr namePtr, MpvFormat format, out long data);

    [LibraryImport(LibraryName, EntryPoint = "mpv_get_property")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int mpv_get_property_double(IntPtr ctxHandle, IntPtr namePtr, MpvFormat format, out double data);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr mpv_get_property_string(IntPtr ctxHandle, IntPtr namePtr);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void mpv_free(IntPtr dataPtr);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static unsafe partial int mpv_command_async(IntPtr ctxHandle, ulong replyUserdata, IntPtr* argsPtr);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr mpv_error_string(int error);
}

