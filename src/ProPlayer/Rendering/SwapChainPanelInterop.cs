using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;

namespace ProPlayer.Rendering;

/// <summary>
/// ISwapChainPanelNative is not projected by CsWinRT, so we QI and call the
/// vtable entry directly. Works for WinUI 3 SwapChainPanel (same IID as UWP).
/// </summary>
internal static unsafe class SwapChainPanelInterop
{
    private static readonly Guid IID_ISwapChainPanelNative = new("63AAD0B8-7C24-40FF-85A8-640D944CC325");
    private static readonly Guid IID_ISwapChainPanelNativeUwp = new("F92F19D2-3ADE-45A6-A20C-F6F1EA90554B");

    public static void SetSwapChain(SwapChainPanel panel, IntPtr swapChain)
    {
        IntPtr native;
        if (panel is WinRT.IWinRTObject winrt)
        {
            native = winrt.NativeObject.ThisPtr;
        }
        else
        {
            throw new InvalidOperationException("SwapChainPanel is not a WinRT object");
        }

        var iid = IID_ISwapChainPanelNative;
        int hr = Marshal.QueryInterface(native, ref iid, out IntPtr pv);
        if (hr < 0)
        {
            iid = IID_ISwapChainPanelNativeUwp;
            hr = Marshal.QueryInterface(native, ref iid, out pv);
        }
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);

        try
        {
            void** vtbl = *(void***)pv;
            // HRESULT SetSwapChain(IDXGISwapChain*)
            var setSwapChain = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)vtbl[3];
            int r = setSwapChain(pv, swapChain);
            if (r < 0) Marshal.ThrowExceptionForHR(r);
        }
        finally
        {
            Marshal.Release(pv);
        }
    }
}
