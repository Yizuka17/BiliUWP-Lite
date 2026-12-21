// 本仓库独立实现，不涉及 Richasy/danmaku-kernel 的代码。
// 本目录（DanmakuDirectX.Shared）里的源码被两个工程同时编译：
//   DanmakuDirectX       —— UWP，XAML 类型来自 Windows.UI.Xaml
//   DanmakuDirectX.WinUI —— WinUI3，XAML 类型来自 Microsoft.UI.Xaml
// 两套 XAML 的类型名完全一致，只有命名空间不同，所以平台差异全部收敛在这里，
// 其它文件直接写 SwapChainPanel / Grid / SizeChangedEventArgs 即可。
// UWP 工程通过 DefineConstants 定义了 WINDOWS_UWP（见 DanmakuDirectX.csproj）。
#if WINDOWS_UWP
global using Windows.UI.Xaml;
global using Windows.UI.Xaml.Controls;
#else
global using Microsoft.UI.Xaml;
global using Microsoft.UI.Xaml.Controls;
#endif
