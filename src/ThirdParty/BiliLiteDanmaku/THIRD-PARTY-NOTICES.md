# 第三方声明与许可

本仓库只发布一个 NuGet 包 `BiliLite.Danmaku`，包内包含多个库。各库的来源、许可以及本仓库的改动范围汇总如下。

## DanmakuDirectX（本仓库维护）

`src/DanmakuDirectX.Shared`（程序集 `DanmakuDirectX.dll` / `DanmakuDirectX.WinUI.dll`）派生自
[Richasy/danmaku-kernel](https://github.com/Richasy/danmaku-kernel) 的 `src/Danmaku.Core`。

- 上游许可：MIT。上游 `LICENSE.txt` 的版权人写的是占位符 `[year] [fullname]`，上游源码文件头为
  `// Copyright (c) Richasy. All rights reserved.`，此处按后者署名。
- 沿用上游的部分：时间轴调度与重定位规则、图层划分与默认图层常量、Y 槽分配算法、纹理缓存思路、
  配置模型（可空属性做部分更新）、弹幕模式/对齐模式等枚举，以及若干速度与阈值常数。
- 本仓库重写的部分：图形栈由 Vortice 换成 SharpDX 4.2.0（UWP 只能用它）、交换链绑定
  （两平台 `ISwapChainPanelNative` 的 IID 不同，且实现了 castclass → IUnknown 手工 QI 的多策略）、
  线程模型（单渲染线程 + 命令队列）、设备丢失恢复、离屏文本位图与 LRU 纹理缓存、诊断日志。
  上述改动使同一份源码可同时编译为 UWP 与 WinUI3 两个程序集。

```
MIT License

Copyright (c) Richasy

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## NSDanmaku（上游 [xiaoyaocz/NSDanmaku](https://github.com/xiaoyaocz/NSDanmaku)）

`src/NSDanmaku`（UWP）与 `src/NSDanmaku.WinUI`（WinUI3）为该库的上游源码，仅做双平台整理，
程序集名与命名空间保持原样。上游仓库未附带授权文件，使用前请自行确认上游的授权条款。

## DanmakuFrostMaster（上游 [cotaku/DanmakuFrostMaster](https://github.com/cotaku/DanmakuFrostMaster)）

`src/DanmakuFrostMaster`（UWP）与 `src/DanmakuFrostMaster.WinUI`（WinUI3）为该库的上游源码，
上游许可见仓库根的 `LICENSE`（MIT，`Copyright (c) 2021 cotaku`）。

## 依赖的第三方包

由本包依赖传入，许可声明以其 NuGet 包内文件为准：

| 包 | 许可 |
| --- | --- |
| SharpDX / SharpDX.DXGI / SharpDX.Direct3D11 / SharpDX.Direct2D1（4.2.0） | MIT |
| Win2D.uwp（UWP）/ Microsoft.Graphics.Win2D（WinUI3） | MIT |
| Microsoft.WindowsAppSDK / Microsoft.Windows.SDK.BuildTools | Microsoft 许可条款 |
| Newtonsoft.Json | MIT |
