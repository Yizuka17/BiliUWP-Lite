// 本仓库独立实现，不涉及 Richasy/danmaku-kernel 的代码。
using System;
using System.Runtime.InteropServices;

namespace DanmakuDirectX
{
    /// <summary>
    /// ISwapChainPanelNative：把 IDXGISwapChain 交给 SwapChainPanel 的桥。
    ///
    /// GUID 与 vtable 在 UWP / WinUI3 上完全一致，差别只在「怎么拿到这个接口」，
    /// 而且不同运行时/投影方式下可用的路径还不一样，所以这里按顺序尝试：
    ///   1) 直接强转成 [ComImport] 接口（经典 WinRT 投影 + .NET Native 可行）；
    ///   2) 取出对象的 IUnknown，手工 QueryInterface 到 ISwapChainPanelNative 再调 vtable
    ///      （CoreCLR 下 castclass 不走 COM QI，只能这样拿）；
    ///   3) WinUI3：CsWinRT 的 As&lt;T&gt;()，再退到 IWinRTObject 的原生指针 + 手工 QI。
    /// 每次尝试都写日志，谁成功/谁失败一眼可见。
    /// </summary>
    internal static class SwapChainPanelInterop
    {
        // 两个平台的 ISwapChainPanelNative 是**不同的接口**，IID 必须分开写：
        //   UWP   （Windows.UI.Xaml.Controls.SwapChainPanel）      F92F19D2-3ADE-45A6-A20C-F6F1EA90554B
        //   WinUI3（Microsoft.UI.Xaml.Controls.SwapChainPanel）    63AAD0B8-7C24-40FF-85A8-640D944CC325
        // 来源：Windows SDK 10.0.19041 um\windows.ui.xaml.media.dxinterop.h
        //       WindowsAppSDK include\microsoft.ui.xaml.media.dxinterop.h
#if WINDOWS_UWP
        private const string InterfaceGuid = "F92F19D2-3ADE-45A6-A20C-F6F1EA90554B";
#else
        private const string InterfaceGuid = "63AAD0B8-7C24-40FF-85A8-640D944CC325";
#endif

        // ISwapChainPanelNative 的 vtable 布局：0 QueryInterface / 1 AddRef / 2 Release / 3 SetSwapChain
        private const int SlotQueryInterface = 0;
        private const int SlotRelease = 2;
        private const int SlotSetSwapChain = 3;

        [ComImport]
        [Guid(InterfaceGuid)]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface ISwapChainPanelNative
        {
            [PreserveSig]
            int SetSwapChain(IntPtr swapChain);
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int QueryInterfaceDelegate(IntPtr self, ref Guid iid, out IntPtr result);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetSwapChainDelegate(IntPtr self, IntPtr swapChain);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate uint ReleaseDelegate(IntPtr self);

        /// <summary>
        /// 把交换链挂到面板上。必须在 UI 线程调用。
        /// </summary>
        public static bool TrySetSwapChain(SwapChainPanel panel, IntPtr swapChain)
        {
            if (panel == null || swapChain == IntPtr.Zero)
            {
                Logger.LogError(string.Format(
                    "[bind] 参数非法：panel={0}, swapChain=0x{1:X}",
                    panel == null ? "null" : "ok",
                    swapChain.ToInt64()));
                return false;
            }

            // ---- 路径 1：直接 castclass 到 [ComImport] 接口 ----
            var error1 = TryCast(panel, swapChain);
            if (error1 == null)
            {
                LogBound("castclass");
                return true;
            }

            Logger.Log("[bind] 直接强转失败（" + error1 + "），改走 IUnknown + 手工 QueryInterface");

            // ---- 路径 2：IUnknown + 手工 QI ----
            var error2 = TryComPointer(panel, swapChain);
            if (error2 == null)
            {
                LogBound("IUnknown/QueryInterface");
                return true;
            }

            Logger.LogError("[bind] 手工 QueryInterface 也失败：" + error2);
            Logger.LogError("[bind] SetSwapChain 失败：交换链没挂到面板上，后续绘制不会显示");
            return false;
        }

        private static void LogBound(string way)
        {
            Logger.Log("[bind] SetSwapChain OK（" + way + "）");
        }

        /// <summary>
        /// 路径 1：直接强转。经典 WinRT 投影会把 castclass 转成 COM QI。
        /// </summary>
        /// <returns>成功返回 null，失败返回失败原因。</returns>
        private static string TryCast(SwapChainPanel panel, IntPtr swapChain)
        {
            try
            {
                ISwapChainPanelNative panelNative;
#if WINDOWS_UWP
                panelNative = (ISwapChainPanelNative)(object)panel;
#else
                panelNative = WinRT.CastExtensions.As<ISwapChainPanelNative>(panel);
#endif

                if (panelNative == null)
                {
                    return "接口为空";
                }

                var hr = panelNative.SetSwapChain(swapChain);
                return hr < 0 ? string.Format("SetSwapChain HRESULT=0x{0:X8}", hr) : null;
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
        }

        /// <summary>
        /// 路径 2：先拿到对象的原生 IUnknown，再用 vtable 自己做 QI / SetSwapChain / Release。
        /// CoreCLR 下 castclass 不走 COM 层，但 IUnknown 本身是通的，所以这条路可以绕过投影差异。
        /// </summary>
        /// <returns>成功返回 null，失败返回失败原因。</returns>
        private static string TryComPointer(SwapChainPanel panel, IntPtr swapChain)
        {
            IntPtr unknown = IntPtr.Zero;
            IntPtr panelNative = IntPtr.Zero;
            var ownsUnknown = false;

            try
            {
#if WINDOWS_UWP
                unknown = Marshal.GetIUnknownForObject(panel);
                ownsUnknown = unknown != IntPtr.Zero;
#else
                // CsWinRT：投影对象背后就是原生 IInspectable 指针
                try
                {
                    var winrtObject = (WinRT.IWinRTObject)panel;
                    unknown = winrtObject.NativeObject.ThisPtr;
                }
                catch (Exception ex)
                {
                    return "取原生指针失败：" + ex.GetType().Name + ": " + ex.Message;
                }
#endif

                if (unknown == IntPtr.Zero)
                {
                    return "IUnknown 为空";
                }

                var unknownVtable = Marshal.ReadIntPtr(unknown);
                if (unknownVtable == IntPtr.Zero)
                {
                    return "IUnknown vtable 为空";
                }

                var queryInterface = Marshal.GetDelegateForFunctionPointer<QueryInterfaceDelegate>(
                    Marshal.ReadIntPtr(unknownVtable, SlotQueryInterface * IntPtr.Size));

                var iid = typeof(ISwapChainPanelNative).GUID;
                var hr = queryInterface(unknown, ref iid, out panelNative);
                if (hr < 0)
                {
                    return string.Format("QI(ISwapChainPanelNative) HRESULT=0x{0:X8}", hr);
                }

                if (panelNative == IntPtr.Zero)
                {
                    return "QI 返回空指针";
                }

                var nativeVtable = Marshal.ReadIntPtr(panelNative);
                var setSwapChain = Marshal.GetDelegateForFunctionPointer<SetSwapChainDelegate>(
                    Marshal.ReadIntPtr(nativeVtable, SlotSetSwapChain * IntPtr.Size));

                hr = setSwapChain(panelNative, swapChain);
                return hr < 0 ? string.Format("SetSwapChain HRESULT=0x{0:X8}", hr) : null;
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
            finally
            {
                if (panelNative != IntPtr.Zero)
                {
                    try
                    {
                        var nativeVtable = Marshal.ReadIntPtr(panelNative);
                        var release = Marshal.GetDelegateForFunctionPointer<ReleaseDelegate>(
                            Marshal.ReadIntPtr(nativeVtable, SlotRelease * IntPtr.Size));
                        release(panelNative);
                    }
                    catch
                    {
                        // 释放失败不影响绑定结果。
                    }
                }

                if (ownsUnknown && unknown != IntPtr.Zero)
                {
                    try
                    {
                        Marshal.Release(unknown);
                    }
                    catch
                    {
                        // 忽略。
                    }
                }
            }
        }
    }

    /// <summary>
    /// 平台差异：把动作切回 UI 线程执行。
    /// </summary>
    internal static class PlatformUi
    {
        /// <summary>
        /// 若调用方已经在 UI 线程则同步执行，否则排队到 UI 线程。
        /// </summary>
        public static void Run(SwapChainPanel panel, Action action)
        {
            if (action == null)
            {
                return;
            }

            try
            {
#if WINDOWS_UWP
                var dispatcher = panel != null ? panel.Dispatcher : null;
                if (dispatcher == null || dispatcher.HasThreadAccess)
                {
                    action();
                    return;
                }

                var ignored = dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => action());
#else
                var dispatcherQueue = panel != null ? panel.DispatcherQueue : null;
                if (dispatcherQueue == null || dispatcherQueue.HasThreadAccess)
                {
                    action();
                    return;
                }

                dispatcherQueue.TryEnqueue(() => action());
#endif
            }
            catch (Exception ex)
            {
                Logger.LogError("切回 UI 线程失败", ex);
            }
        }
    }
}
