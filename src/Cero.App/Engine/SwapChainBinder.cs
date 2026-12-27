using Microsoft.UI.Xaml.Controls;
using Cero.Native.Dxgi;
using WinRT;

namespace Cero.App.Engine;

/// <summary>Attaches, detaches, and scales libmpv's DXGI swapchain on a WinUI SwapChainPanel.</summary>
public static class SwapChainBinder
{
    public static int Attach(SwapChainPanel panel, IntPtr swapChainPtr)
    {
        ArgumentNullException.ThrowIfNull(panel);

        IntPtr panelThisPtr = ((IWinRTObject)panel).NativeObject.ThisPtr;
        int hr = SwapChainNative.SetSwapChain(panelThisPtr, swapChainPtr);
        GC.KeepAlive(panel);
        return hr;
    }

    public static int Detach(SwapChainPanel panel) => Attach(panel, IntPtr.Zero);

    public static int ApplyScale(IntPtr swapChainPtr, float scaleX, float scaleY) =>
        SwapChainNative.SetMatrixTransform(swapChainPtr, scaleX, scaleY);
}

