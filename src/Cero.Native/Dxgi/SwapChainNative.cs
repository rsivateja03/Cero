using System.Runtime.InteropServices;

namespace Cero.Native.Dxgi;

[StructLayout(LayoutKind.Sequential)]
public struct DxgiMatrix3x2F
{
    public float M11;
    public float M12;
    public float M21;
    public float M22;
    public float M31;
    public float M32;
}

/// <summary>Native AOT-safe COM IIDs and vtable dispatch helpers for DXGI swapchains.</summary>
public static unsafe class SwapChainNative
{
    public const int EInvalidArg = unchecked((int)0x80070057);
    public const int SetSwapChainVtableSlot = 3;
    public const int SetMatrixTransformVtableSlot = 34;

    public static readonly Guid IidSwapChainPanelNative = new("63aad0b8-7c24-40ff-85a8-640d944cc325");
    public static readonly Guid IidDxgiSwapChain2 = new("a8be2ac4-199f-4946-b331-79599fb98de7");

    public static int SetSwapChain(IntPtr panelThisPtr, IntPtr swapChainPtr)
    {
        if (panelThisPtr == IntPtr.Zero)
            return EInvalidArg;

        Guid iid = IidSwapChainPanelNative;
        int hr = Marshal.QueryInterface(panelThisPtr, in iid, out IntPtr nativePanelPtr);
        if (hr < 0 || nativePanelPtr == IntPtr.Zero)
            return hr;

        try
        {
            IntPtr* vtable = *(IntPtr**)nativePanelPtr;
            var setSwapChain = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)vtable[SetSwapChainVtableSlot];
            return setSwapChain(nativePanelPtr, swapChainPtr);
        }
        finally
        {
            Marshal.Release(nativePanelPtr);
        }
    }

    public static int SetMatrixTransform(IntPtr swapChainPtr, float scaleX, float scaleY)
    {
        if (swapChainPtr == IntPtr.Zero ||
            !float.IsFinite(scaleX) || !float.IsFinite(scaleY) ||
            scaleX <= 0f || scaleY <= 0f)
        {
            return EInvalidArg;
        }

        Guid iid = IidDxgiSwapChain2;
        int hr = Marshal.QueryInterface(swapChainPtr, in iid, out IntPtr swapChain2Ptr);
        if (hr < 0 || swapChain2Ptr == IntPtr.Zero)
            return hr;

        try
        {
            var matrix = new DxgiMatrix3x2F
            {
                M11 = 1.0f / scaleX,
                M22 = 1.0f / scaleY
            };

            IntPtr* vtable = *(IntPtr**)swapChain2Ptr;
            var setMatrix = (delegate* unmanaged[Stdcall]<IntPtr, DxgiMatrix3x2F*, int>)vtable[SetMatrixTransformVtableSlot];
            return setMatrix(swapChain2Ptr, &matrix);
        }
        finally
        {
            Marshal.Release(swapChain2Ptr);
        }
    }
}
