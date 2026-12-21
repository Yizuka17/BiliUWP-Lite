// 对应 Richasy/danmaku-kernel 的 src/Danmaku.Core/DirectXResourceManager.cs（MIT，Copyright (c) Richasy）：
// 职责相同；图形栈（SharpDX）、线程模型与对外契约由本仓库重写。
using System;
using SharpDX;
using SharpDX.Mathematics.Interop;
using D2DBitmap = SharpDX.Direct2D1.Bitmap1;
using D2DBitmapOptions = SharpDX.Direct2D1.BitmapOptions;
using D2DBitmapProperties1 = SharpDX.Direct2D1.BitmapProperties1;
using D2DDevice = SharpDX.Direct2D1.Device;
using D2DDeviceContext = SharpDX.Direct2D1.DeviceContext;
using D2DDeviceContextOptions = SharpDX.Direct2D1.DeviceContextOptions;
using D2DFactory = SharpDX.Direct2D1.Factory1;
using D2DFactoryType = SharpDX.Direct2D1.FactoryType;
using D2DPixelFormat = SharpDX.Direct2D1.PixelFormat;
using D3D11Device = SharpDX.Direct3D11.Device;
using D3D11DeviceContext = SharpDX.Direct3D11.DeviceContext;
using D3D11DeviceCreationFlags = SharpDX.Direct3D11.DeviceCreationFlags;
using D3DFeatureLevel = SharpDX.Direct3D.FeatureLevel;
using DxgiAlphaMode = SharpDX.DXGI.AlphaMode;
using DxgiDevice = SharpDX.DXGI.Device;
using DxgiFactory2 = SharpDX.DXGI.Factory2;
using DxgiFormat = SharpDX.DXGI.Format;
using DxgiPresentFlags = SharpDX.DXGI.PresentFlags;
using DxgiSampleDescription = SharpDX.DXGI.SampleDescription;
using DxgiScaling = SharpDX.DXGI.Scaling;
using DxgiSurface = SharpDX.DXGI.Surface;
using DxgiSwapChain1 = SharpDX.DXGI.SwapChain1;
using DxgiSwapChain2 = SharpDX.DXGI.SwapChain2;
using DxgiSwapChainDescription1 = SharpDX.DXGI.SwapChainDescription1;
using DxgiSwapChainFlags = SharpDX.DXGI.SwapChainFlags;
using DxgiSwapEffect = SharpDX.DXGI.SwapEffect;
using DxgiUsage = SharpDX.DXGI.Usage;

namespace DanmakuDirectX
{
    /// <summary>
    /// DirectX 资源管理器：D3D11 设备 + DXGI 交换链 + Direct2D 设备上下文。
    ///
    /// 线程模型：
    ///   * <see cref="Initialize"/> 与面板绑定在 UI 线程完成（SwapChainPanel 有线程亲和性）；
    ///   * 之后所有绘制、<see cref="Resize"/>、<see cref="Present"/> 只在渲染线程执行，
    ///     渲染线程不触碰任何 XAML 对象；
    ///   * 设备丢失后通过 <see cref="PlatformUi"/> 把重新绑定切回 UI 线程。
    /// </summary>
    internal sealed class DirectXResourceManager : IDisposable
    {
        private readonly object _sync = new object();
        private readonly SwapChainPanel _panel;

        private D3D11Device _device;
        private D3D11DeviceContext _d3dContext;
        private DxgiFactory2 _dxgiFactory;
        private DxgiSwapChain1 _swapChain;
        private D2DFactory _d2dFactory;
        private D2DDevice _d2dDevice;
        private D2DDeviceContext _d2dContext;
        private D2DBitmap _targetBitmap;

        private float _scale = 1f;
        private float _canvasWidth = 1f;
        private float _canvasHeight = 1f;
        private bool _disposed;
        private bool _deviceLost;
        private bool _firstPresentLogged;
        private string _lastError;

        public DirectXResourceManager(SwapChainPanel panel, float scale)
        {
            _panel = panel ?? throw new ArgumentNullException(nameof(panel));
            _scale = scale > 0.1f ? scale : 1f;
        }

        /// <summary>Direct2D 设备上下文（绘制入口）。</summary>
        public D2DDeviceContext Context
        {
            get { return _d2dContext; }
        }

        /// <summary>画布宽度（物理像素）。</summary>
        public float CanvasWidth
        {
            get { return _canvasWidth; }
        }

        /// <summary>画布高度（物理像素）。</summary>
        public float CanvasHeight
        {
            get { return _canvasHeight; }
        }

        /// <summary>DPI 缩放。</summary>
        public float Scale
        {
            get { return _scale; }
        }

        /// <summary>资源是否可用。</summary>
        public bool IsReady
        {
            get { return !_disposed && _d2dContext != null && _swapChain != null; }
        }

        /// <summary>是否已标记设备丢失。</summary>
        public bool IsDeviceLost
        {
            get { return _deviceLost; }
        }

        /// <summary>最近一次错误描述。</summary>
        public string LastError
        {
            get { return _lastError ?? string.Empty; }
        }

        /// <summary>
        /// 创建全部资源并绑定到面板。必须在 UI 线程调用。
        /// </summary>
        public bool Initialize(double logicalWidth, double logicalHeight)
        {
            if (_disposed)
            {
                return false;
            }

            lock (_sync)
            {
                var step = "初始化开始";
                try
                {
                    _canvasWidth = Math.Max(1f, (float)logicalWidth * _scale);
                    _canvasHeight = Math.Max(1f, (float)logicalHeight * _scale);

                    Logger.Log(string.Format(
                        "[init] 面板 {0:F0}x{1:F0}, CompositionScale={2:F2}, 画布(物理像素) {3}x{4}",
                        logicalWidth,
                        logicalHeight,
                        _scale,
                        (int)_canvasWidth,
                        (int)_canvasHeight));

                    step = "D2D1CreateFactory";
                    _d2dFactory = new D2DFactory(D2DFactoryType.SingleThreaded);

                    step = "D3D11CreateDevice";
                    CreateDevice();
                    Logger.Log("[init] D3D11 设备 OK, FeatureLevel=" + _device.FeatureLevel);

                    step = "CreateSwapChainForComposition";
                    CreateSwapChain();
                    Logger.Log(string.Format("[init] 交换链 OK, BufferCount=2, {0}x{1}", (int)_canvasWidth, (int)_canvasHeight));

                    step = "D2D1CreateDevice / CreateDeviceContext";
                    CreateD2DResources();
                    Logger.Log("[init] D2D 设备上下文 OK");

                    step = "CreateBitmapFromDxgiSurface(目标位图)";
                    CreateTargetBitmap();
                    Logger.Log("[init] 目标位图 OK");

                    step = "ISwapChainPanelNative.SetSwapChain";
                    BindToPanel();

                    _deviceLost = false;
                    _lastError = null;
                    Logger.Log("[init] 初始化完成");
                    return true;
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    Logger.LogError("[init] 失败于「" + step + "」", ex);
                    ReleaseDeviceResources();
                    return false;
                }
            }
        }

        /// <summary>
        /// 调整交换链尺寸。只在渲染线程调用。
        /// </summary>
        /// <returns>是否真的做了重建。</returns>
        public bool Resize(float logicalWidth, float logicalHeight, float scale)
        {
            lock (_sync)
            {
                if (!IsReady || _disposed)
                {
                    return false;
                }

                var newScale = scale > 0.1f ? scale : 1f;
                var newBufferWidth = Math.Max(1, (int)(logicalWidth * newScale));
                var newBufferHeight = Math.Max(1, (int)(logicalHeight * newScale));
                var scaleChanged = Math.Abs(newScale - _scale) > 0.001f;

                if (!scaleChanged && newBufferWidth == (int)_canvasWidth && newBufferHeight == (int)_canvasHeight)
                {
                    return false;
                }

                try
                {
                    var oldWidth = (int)_canvasWidth;
                    var oldHeight = (int)_canvasHeight;

                    _scale = newScale;
                    _canvasWidth = newBufferWidth;
                    _canvasHeight = newBufferHeight;

                    _d2dContext.Target = null;
                    if (_targetBitmap != null)
                    {
                        _targetBitmap.Dispose();
                        _targetBitmap = null;
                    }

                    _swapChain.ResizeBuffers(2, newBufferWidth, newBufferHeight, DxgiFormat.B8G8R8A8_UNorm, DxgiSwapChainFlags.None);
                    ApplyMatrixTransform();
                    CreateTargetBitmap();

                    Logger.Log(string.Format(
                        "[resize] 交换链 {0}x{1} → {2}x{3}（逻辑 {4:F0}x{5:F0}, CompositionScale {6:F2}→{7:F2}）",
                        oldWidth,
                        oldHeight,
                        newBufferWidth,
                        newBufferHeight,
                        logicalWidth,
                        logicalHeight,
                        scale,
                        _scale));
                    return true;
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    Logger.LogError("[resize] 调整交换链失败", ex);
                    MarkDeviceLost();
                    return false;
                }
            }
        }

        /// <summary>
        /// 设备丢失后重建全部资源。只在渲染线程调用。
        /// </summary>
        public bool TryRecover()
        {
            if (_disposed)
            {
                return false;
            }

            lock (_sync)
            {
                Logger.LogError("[device] 检测到 D3D 设备丢失，开始重建 DirectX 资源");
                var step = "开始";
                try
                {
                    ReleaseDeviceResources();

                    if (_d2dFactory == null)
                    {
                        _d2dFactory = new D2DFactory(D2DFactoryType.SingleThreaded);
                    }

                    step = "D3D11CreateDevice";
                    CreateDevice();
                    step = "CreateSwapChainForComposition";
                    CreateSwapChain();
                    step = "D2D1CreateDevice / CreateDeviceContext";
                    CreateD2DResources();
                    step = "CreateBitmapFromDxgiSurface";
                    CreateTargetBitmap();

                    // 绑定面板必须回到 UI 线程。
                    step = "SetSwapChain(UI 线程)";
                    PlatformUi.Run(_panel, BindToPanel);

                    _deviceLost = false;
                    _lastError = null;
                    Logger.Log("[device] 资源重建完成");
                    return true;
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    Logger.LogError("[device] 资源重建失败于「" + step + "」", ex);
                    ReleaseDeviceResources();
                    return false;
                }
            }
        }

        /// <summary>
        /// 把最后绘制的一帧推到屏幕上。
        /// </summary>
        public bool Present()
        {
            if (!IsReady)
            {
                Logger.LogVerbose("[present] 资源未就绪，跳过 Present");
                return false;
            }

            try
            {
                _swapChain.Present(1, DxgiPresentFlags.None);
                if (!_firstPresentLogged)
                {
                    _firstPresentLogged = true;
                    Logger.Log("[present] 首帧已提交到交换链");
                }

                return true;
            }
            catch (SharpDXException ex)
            {
                _lastError = ex.Message;
                if (IsDeviceLostHResult(ex.HResult))
                {
                    MarkDeviceLost();
                }
                else
                {
                    Logger.LogError("[present] Present 失败", ex);
                }

                return false;
            }
        }

        /// <summary>
        /// 把交换链重新挂到面板上（面板刚进可视树时调用）。任意线程可调用，实际在 UI 线程执行。
        /// </summary>
        public void RequestPanelRebind()
        {
            if (_disposed || _swapChain == null)
            {
                return;
            }

            PlatformUi.Run(_panel, BindToPanel);
        }

        /// <summary>
        /// 标记设备丢失，等待 <see cref="TryRecover"/>。
        /// </summary>
        public void MarkDeviceLost()
        {
            _deviceLost = true;
        }

        /// <summary>
        /// 检查设备状态，必要时设置丢失标记。
        /// </summary>
        public bool CheckDeviceState()
        {
            if (_device == null)
            {
                return false;
            }

            try
            {
                if (!_device.DeviceRemovedReason.Success)
                {
                    MarkDeviceLost();
                    return false;
                }
            }
            catch
            {
                MarkDeviceLost();
                return false;
            }

            return true;
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                ReleaseDeviceResources();

                if (_d2dFactory != null)
                {
                    try
                    {
                        _d2dFactory.Dispose();
                    }
                    catch
                    {
                        // 忽略释放异常。
                    }

                    _d2dFactory = null;
                }

                _disposed = true;
            }
        }

        #region 资源创建

        private void CreateDevice()
        {
            var flags = D3D11DeviceCreationFlags.BgraSupport;
            var levels = new[]
            {
                D3DFeatureLevel.Level_11_1,
                D3DFeatureLevel.Level_11_0,
                D3DFeatureLevel.Level_10_1,
                D3DFeatureLevel.Level_10_0,
            };

#if DEBUG
            try
            {
                _device = new D3D11Device(SharpDX.Direct3D.DriverType.Hardware, flags | D3D11DeviceCreationFlags.Debug, levels);
            }
            catch (SharpDXException ex)
            {
                // 没装图形调试组件时降级为不带 Debug 层。
                Logger.LogVerbose("[init] D3D11 Debug 层不可用，降级创建：" + ex.Message);
                _device = new D3D11Device(SharpDX.Direct3D.DriverType.Hardware, flags, levels);
            }
#else
            _device = new D3D11Device(SharpDX.Direct3D.DriverType.Hardware, flags, levels);
#endif
            _d3dContext = _device.ImmediateContext;
        }

        private void CreateSwapChain()
        {
            using (var dxgiDevice = _device.QueryInterface<DxgiDevice>())
            {
                using (var adapter = dxgiDevice.Adapter)
                {
                    _dxgiFactory = adapter.GetParent<DxgiFactory2>();
                }
            }

            var description = new DxgiSwapChainDescription1
            {
                Width = Math.Max(1, (int)_canvasWidth),
                Height = Math.Max(1, (int)_canvasHeight),
                Format = DxgiFormat.B8G8R8A8_UNorm,
                Stereo = false,
                SampleDescription = new DxgiSampleDescription(1, 0),
                Usage = DxgiUsage.RenderTargetOutput,
                BufferCount = 2,
                Scaling = DxgiScaling.Stretch,
                SwapEffect = DxgiSwapEffect.FlipSequential,
                AlphaMode = DxgiAlphaMode.Premultiplied,
                Flags = DxgiSwapChainFlags.None,
            };

            // 不传 HWND / CoreWindow 的重载走 CreateSwapChainForComposition，
            // 这是 SwapChainPanel 唯一接受的交换链类型。
            _swapChain = new DxgiSwapChain1(_dxgiFactory, _device, ref description);
            ApplyMatrixTransform();
        }

        private void CreateD2DResources()
        {
            using (var dxgiDevice = _device.QueryInterface<DxgiDevice>())
            {
                _d2dDevice = new D2DDevice(_d2dFactory, dxgiDevice);
            }

            _d2dContext = new D2DDeviceContext(_d2dDevice, D2DDeviceContextOptions.None);

            // 弹幕是叠加在视频上的透明图层，灰度抗锯齿不会有 ClearType 的彩边。
            _d2dContext.TextAntialiasMode = SharpDX.Direct2D1.TextAntialiasMode.Grayscale;
            _d2dContext.AntialiasMode = SharpDX.Direct2D1.AntialiasMode.PerPrimitive;
        }

        private void CreateTargetBitmap()
        {
            using (var surface = _swapChain.GetBackBuffer<DxgiSurface>(0))
            {
                var properties = new D2DBitmapProperties1(
                    new D2DPixelFormat(DxgiFormat.B8G8R8A8_UNorm, SharpDX.Direct2D1.AlphaMode.Premultiplied),
                    96f,
                    96f,
                    D2DBitmapOptions.Target | D2DBitmapOptions.CannotDraw);

                _targetBitmap = new D2DBitmap(_d2dContext, surface, properties);
            }

            _d2dContext.Target = _targetBitmap;
        }

        /// <summary>
        /// 交换链按物理像素创建，用矩阵把它映射回面板的逻辑像素坐标系。
        /// </summary>
        private void ApplyMatrixTransform()
        {
            if (_swapChain == null)
            {
                return;
            }

            using (var swapChain2 = _swapChain.QueryInterface<DxgiSwapChain2>())
            {
                var matrix = new RawMatrix3x2
                {
                    M11 = 1f / _scale,
                    M12 = 0f,
                    M21 = 0f,
                    M22 = 1f / _scale,
                    M31 = 0f,
                    M32 = 0f,
                };

                swapChain2.MatrixTransform = matrix;
            }
        }

        /// <summary>
        /// 把交换链交给 SwapChainPanel。必须在 UI 线程调用。
        /// </summary>
        private void BindToPanel()
        {
            if (_swapChain == null)
            {
                Logger.LogError("[bind] 交换链为空，无法绑定面板");
                return;
            }

            if (SwapChainPanelInterop.TrySetSwapChain(_panel, _swapChain.NativePointer))
            {
                Logger.Log("[bind] SetSwapChain OK（交换链已挂到面板）");
            }
            else
            {
                _lastError = "SetSwapChain 失败";
                Logger.LogError("[bind] SetSwapChain 失败：交换链没挂到面板上，后续绘制不会显示");
            }
        }

        private void ReleaseDeviceResources()
        {
            _deviceLost = false;

            if (_d2dContext != null)
            {
                try
                {
                    _d2dContext.Target = null;
                }
                catch
                {
                    // 忽略。
                }
            }

            SafeDispose(_targetBitmap);
            _targetBitmap = null;

            SafeDispose(_d2dContext);
            _d2dContext = null;

            SafeDispose(_d2dDevice);
            _d2dDevice = null;

            SafeDispose(_swapChain);
            _swapChain = null;

            SafeDispose(_dxgiFactory);
            _dxgiFactory = null;

            if (_d3dContext != null)
            {
                try
                {
                    _d3dContext.ClearState();
                    _d3dContext.Flush();
                }
                catch
                {
                    // 忽略。
                }
            }

            SafeDispose(_d3dContext);
            _d3dContext = null;

            SafeDispose(_device);
            _device = null;
        }

        private static void SafeDispose(IDisposable disposable)
        {
            if (disposable == null)
            {
                return;
            }

            try
            {
                disposable.Dispose();
            }
            catch
            {
                // 设备丢失时释放可能抛异常，忽略。
            }
        }

        private static bool IsDeviceLostHResult(int hresult)
        {
            // DXGI_ERROR_DEVICE_REMOVED / DEVICE_HUNG / DEVICE_RESET / DRIVER_INTERNAL_ERROR
            return hresult == unchecked((int)0x887A0005)
                || hresult == unchecked((int)0x887A0006)
                || hresult == unchecked((int)0x887A0007)
                || hresult == unchecked((int)0x887A0020);
        }

        #endregion
    }
}
