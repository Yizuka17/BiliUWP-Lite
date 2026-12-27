// 对应 Richasy/danmaku-kernel 的 src/Danmaku.Core/DanmakuDirectXRender.cs（MIT，Copyright (c) Richasy）：
// 职责相同；图形栈（SharpDX）、线程模型与对外契约由本仓库重写。
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using SharpDX.DirectWrite;

namespace DanmakuDirectX
{
    /// <summary>
    /// DirectX 弹幕渲染引擎。
    ///
    /// 线程模型（与 XAML 完全解耦）：
    ///   * 构造、<see cref="Dispose"/>、尺寸变化通知在 UI 线程；
    ///   * 所有 Direct3D / Direct2D / DirectWrite 调用，以及图层的增删改，都发生在渲染线程；
    ///   * 其它线程只投递命令（<see cref="EnqueueItem"/> 等）或标记待处理尺寸，不做任何绘制。
    /// 这样既不需要 UI 线程承担绘制开销，也不存在跨线程访问 XAML 对象的风险。
    /// </summary>
    internal sealed partial class DanmakuRenderEngine : IDisposable
    {
        private const float TopBottomDurationMs = 3000f;
        private const float RollingSpeedWidthFactor = 0.0015f;
        private const float RollingSpeedWidthCap = 0.2f;
        private const int MaxDanmakuSize = 16384;

        private enum CommandKind
        {
            AddItem,
            Clear,
            ClearLayer,
            SetLayerEnabled,
            UpdateConfiguration,
            SetDebugMode,
        }

        private struct RenderCommand
        {
            public CommandKind Kind;
            public DanmakuItem Item;
            public uint LayerId;
            public bool Flag;
            public DanmakuConfiguration Configuration;
        }

        private readonly SwapChainPanel _panel;
        private readonly DanmakuConfigurationState _configState;
        private readonly SharpDX.DirectWrite.Factory _dwriteFactory;
        private readonly TextureCache _textureCache = new TextureCache();
        private readonly RenderLayer[] _layers;
        private readonly ConcurrentQueue<RenderCommand> _commands = new ConcurrentQueue<RenderCommand>();
        private readonly Stack<RenderItem> _pool = new Stack<RenderItem>();
        private readonly Dictionary<string, SharpDX.DirectWrite.TextFormat> _textFormats =
            new Dictionary<string, SharpDX.DirectWrite.TextFormat>(StringComparer.Ordinal);
        private readonly Action<int> _updateLayerAction;

        private readonly object _sizeLock = new object();
        private readonly ManualResetEventSlim _threadStarted = new ManualResetEventSlim(false);
        private readonly AutoResetEvent _renderWake = new AutoResetEvent(false);
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private DirectXResourceManager _resources;
        private DebugOverlay _debugOverlay;
        private Thread _renderThread;

        private double _rollingSpeedBase = 5.0;
        private float _scale = 1f;
        private float _canvasWidth = 1f;
        private float _canvasHeight = 1f;
        private float _pendingLogicalWidth;
        private float _pendingLogicalHeight;
        private float _pendingScale = 1f;
        private volatile bool _sizeDirty;

        private TimeSpan _lastFrameTime;
        private TimeSpan _totalTime;
        private volatile bool _resetClock = true;
        private volatile int _frameRateLimit = 60;

        private volatile bool _disposed;
        private volatile bool _paused;
        private int _clearPending;
        private volatile bool _suspended;
        private volatile bool _debugMode;
        private volatile bool _dirty;
        private volatile bool _needsClear;
        private volatile bool _rebindRequested;
        private bool _notReadyLogged;
        private bool _firstFrameLogged;
        private int _addedCount;
        private int _dropCount;
        private int _rasterFailCount;
        private TimeSpan _lastStatusTime;
        private double _frameRate = 60.0;
        private volatile int _activeCount;

        public DanmakuRenderEngine(SwapChainPanel panel, DanmakuConfiguration initialConfig)
        {
            _panel = panel ?? throw new ArgumentNullException(nameof(panel));

            var configuration = initialConfig ?? DanmakuConfiguration.CreateDefault();
            var scale = ReadPanelScale();
            _scale = scale;
            _configState = DanmakuConfigurationState.FromConfiguration(configuration, scale);

            _dwriteFactory = new SharpDX.DirectWrite.Factory(SharpDX.DirectWrite.FactoryType.Shared);

            var layerCount = (int)DanmakuDefaultLayerDef.DefaultLayerCount;
            _layers = new RenderLayer[layerCount];
            for (var i = 0; i < layerCount; i++)
            {
                _layers[i] = new RenderLayer((uint)i);
            }

            _pendingLogicalWidth = ReadPanelLength(panel.ActualWidth);
            _pendingLogicalHeight = ReadPanelLength(panel.ActualHeight);
            _pendingScale = scale;
            _canvasWidth = Math.Max(1f, _pendingLogicalWidth * scale);
            _canvasHeight = Math.Max(1f, _pendingLogicalHeight * scale);

            _updateLayerAction = new Action<int>(UpdateLayerAt);

            _resources = new DirectXResourceManager(panel, scale);
            var initialized = _resources.Initialize(_pendingLogicalWidth, _pendingLogicalHeight);
            Logger.Log(initialized
                ? "[engine] DirectX 资源就绪"
                : "[engine] DirectX 资源初始化失败（后续不会有任何绘制），原因：" + _resources.LastError);

            UpdateLayerSlotLengths();

            _renderThread = new Thread(RenderThreadProc)
            {
                IsBackground = true,
                Name = "DanmakuDirectXRender",
            };
            _renderThread.Start();
            _threadStarted.Wait(2000);
            Logger.Log("[engine] 渲染线程已启动");
        }

        /// <summary>最近一秒的平均帧率。</summary>
        public double FrameRate
        {
            get { return _frameRate; }
        }

        /// <summary>当前屏上的弹幕数量。</summary>
        public int ActiveCount
        {
            get { return _activeCount; }
        }

        /// <summary>DirectX 资源是否可用。</summary>
        public bool IsReady
        {
            get
            {
                var resources = _resources;
                return resources != null && resources.IsReady;
            }
        }

        /// <summary>最近一次 DirectX 错误描述。</summary>
        public string LastError
        {
            get
            {
                var resources = _resources;
                return resources != null ? resources.LastError : string.Empty;
            }
        }

        /// <summary>是否显示调试面板。</summary>
        public bool DebugMode
        {
            get { return _debugMode; }
            set
            {
                if (_debugMode != value)
                {
                    _debugMode = value;
                    _dirty = true;
                    _renderWake.Set();
                }
            }
        }

        #region 外部命令（任意线程）

        /// <summary>投递一条待上屏的弹幕。</summary>
        public void EnqueueItem(uint layerId, DanmakuItem item)
        {
            if (_disposed || item == null)
            {
                return;
            }

            _commands.Enqueue(new RenderCommand { Kind = CommandKind.AddItem, LayerId = layerId, Item = item });
            _dirty = true;
            _renderWake.Set();
        }

        /// <summary>清空全部弹幕。</summary>
        public void RequestClear()
        {
            _commands.Enqueue(new RenderCommand { Kind = CommandKind.Clear });
            Interlocked.Exchange(ref _clearPending, 1);
            _dirty = true;
            _renderWake.Set();
        }

        /// <summary>清空指定图层。</summary>
        public void RequestClearLayer(uint layerId)
        {
            _commands.Enqueue(new RenderCommand { Kind = CommandKind.ClearLayer, LayerId = layerId });
            _dirty = true;
            _renderWake.Set();
        }

        /// <summary>启用 / 禁用图层。</summary>
        public void SetLayerEnabled(uint layerId, bool enabled)
        {
            _commands.Enqueue(new RenderCommand { Kind = CommandKind.SetLayerEnabled, LayerId = layerId, Flag = enabled });
            _dirty = true;
            _renderWake.Set();
        }

        /// <summary>更新配置（只应用非空项）。</summary>
        public void ApplyConfiguration(DanmakuConfiguration configuration)
        {
            if (configuration == null)
            {
                return;
            }

            _commands.Enqueue(new RenderCommand { Kind = CommandKind.UpdateConfiguration, Configuration = configuration });
            _dirty = true;
            _renderWake.Set();
        }

        public void SetFrameRateLimit(int framesPerSecond)
        {
            int limit = Math.Max(1, Math.Min(60, framesPerSecond));
            if (_frameRateLimit == limit) return;
            _frameRateLimit = limit;
            _renderWake.Set();
        }

        /// <summary>暂停 / 恢复渲染循环。</summary>
        public void SetPaused(bool paused)
        {
            if (_paused == paused) return;
            _paused = paused;
            _resetClock = true;
            _renderWake.Set();
        }

        /// <summary>面板不可见时挂起（不销毁资源）。</summary>
        public void SetSuspended(bool suspended)
        {
            if (_suspended == suspended) return;
            _suspended = suspended;
            _resetClock = true;
            _renderWake.Set();
        }

        /// <summary>
        /// 请求把交换链重新挂到面板上。宿主面板刚挂进可视树（Loaded）时调用一次，
        /// 避免构造期面板还没有合成节点、SetSwapChain 静默失败后一直黑屏。
        /// </summary>
        public void RequestPanelRebind()
        {
            _rebindRequested = true;
            _dirty = true;
            _renderWake.Set();
        }

        /// <summary>
        /// 面板尺寸 / DPI 变化。UI 线程调用，实际重建在渲染线程执行。
        /// </summary>
        public void NotifySizeChanged(double logicalWidth, double logicalHeight, double scale)
        {
            var width = ReadPanelLength(logicalWidth);
            var height = ReadPanelLength(logicalHeight);
            var newScale = (float)scale;

            if (width <= 0 || height <= 0)
            {
                return;
            }

            lock (_sizeLock)
            {
                if (Math.Abs(width - _pendingLogicalWidth) < 0.5
                    && Math.Abs(height - _pendingLogicalHeight) < 0.5
                    && Math.Abs(newScale - _pendingScale) < 0.001)
                {
                    return;
                }

                _pendingLogicalWidth = width;
                _pendingLogicalHeight = height;
                _pendingScale = newScale > 0.1 ? newScale : 1f;
                _sizeDirty = true;
            }

            _dirty = true;
            _renderWake.Set();
        }

        #endregion

        #region 渲染线程

        private void RenderThreadProc()
        {
            _threadStarted.Set();
            var nextFrameTime = TimeSpan.Zero;
            var currentFrameRateLimit = 0;

            try
            {
                while (!_disposed)
                {
                    try
                    {
                        if (_paused || _suspended)
                        {
                            _resetClock = true;
                            if (!_suspended && Interlocked.Exchange(ref _clearPending, 0) != 0)
                            {
                                RenderFrame(TimeSpan.Zero);
                                continue;
                            }
                            _renderWake.WaitOne();
                            continue;
                        }

                        var now = _clock.Elapsed;
                        var frameRateLimit = _frameRateLimit;
                        var frameInterval = TimeSpan.FromSeconds(1.0 / frameRateLimit);
                        if (_resetClock)
                        {
                            _lastFrameTime = now;
                            nextFrameTime = now + frameInterval;
                            _resetClock = false;
                        }

                        if (currentFrameRateLimit != frameRateLimit)
                        {
                            currentFrameRateLimit = frameRateLimit;
                            nextFrameTime = _lastFrameTime + frameInterval;
                        }

                        if (now < nextFrameTime)
                        {
                            _renderWake.WaitOne((int)Math.Ceiling((nextFrameTime - now).TotalMilliseconds));
                            continue;
                        }

                        var elapsed = now - _lastFrameTime;
                        _lastFrameTime = now;
                        _totalTime += elapsed;
                        // Keep the nominal cadence even when the Windows scheduler wakes us late.
                        // Skip missed frames instead of issuing a burst of catch-up draws.
                        nextFrameTime += frameInterval;
                        if (nextFrameTime <= now)
                        {
                            nextFrameTime = now + frameInterval;
                        }

                        Interlocked.Exchange(ref _clearPending, 0);
                        RenderFrame(elapsed);
                    }
                    catch (Exception ex)
                    {
                        Logger.LogError("渲染线程异常：" + ex.Message);
                        Thread.Sleep(16);
                    }
                }
            }
            finally
            {
                ReleaseRenderingResources();
            }
        }

        private void RenderFrame(TimeSpan elapsed)
        {
            ProcessCommands();
            ApplyPendingSize();

            var resources = _resources;
            if (resources == null)
            {
                return;
            }

            if (resources.IsDeviceLost)
            {
                RecoverDevice(resources);
                return;
            }

            if (_rebindRequested)
            {
                _rebindRequested = false;
                resources.RequestPanelRebind();
            }

            if (!resources.IsReady)
            {
                // 初始化失败（例如显卡不可用）：低频重试，别空转。
                if (!_notReadyLogged)
                {
                    _notReadyLogged = true;
                    Logger.LogError("[engine] DirectX 资源不可用，渲染线程进入等待：" + resources.LastError);
                }

                Thread.Sleep(50);
                return;
            }

            UpdatePositions((float)elapsed.TotalMilliseconds);

            if (_activeCount == 0 && !_dirty && !_needsClear && !_sizeDirty &&
                !_rebindRequested && _commands.IsEmpty)
            {
                // Sleep until a new item, configuration, size or playback state arrives.
                _resetClock = true;
                _renderWake.WaitOne();
                return;
            }

            _textureCache.BeginFrame();

            try
            {
                PrepareTextures(resources);
                DrawFrame(resources);
                UpdateFrameRate(elapsed);

                if (!_firstFrameLogged)
                {
                    _firstFrameLogged = true;
                    Logger.Log(string.Format(
                        "[engine] 开始出图：画布 {0}x{1}, 刻度 {2:F2}, 屏上弹幕 {3} 条",
                        (int)_canvasWidth,
                        (int)_canvasHeight,
                        _scale,
                        _activeCount));
                }

                LogStatusIfNeeded();
            }
            catch (SharpDX.SharpDXException ex)
            {
                Logger.LogError("[engine] 绘制失败", ex);
                if (!resources.CheckDeviceState())
                {
                    resources.MarkDeviceLost();
                }
            }
        }

        /// <summary>
        /// 每 10 秒打一行状态，便于从日志判断"有没有在画、画了多少"。
        /// </summary>
        private void LogStatusIfNeeded()
        {
            if ((_totalTime - _lastStatusTime).TotalSeconds < 10)
            {
                return;
            }

            _lastStatusTime = _totalTime;

            var enabledLayers = 0;
            for (var i = 0; i < _layers.Length; i++)
            {
                if (_layers[i].IsEnabled)
                {
                    enabledLayers++;
                }
            }

            Logger.Log(string.Format(
                "[status] 屏上弹幕={0} 帧率={1:F1} 纹理缓存={2} 画布={3}x{4} 刻度={5:F2} 启用图层={6}/{7} 面板={8}x{9}",
                _activeCount,
                _frameRate,
                _textureCache.Count,
                (int)_canvasWidth,
                (int)_canvasHeight,
                _scale,
                enabledLayers,
                _layers.Length,
                (int)_pendingLogicalWidth,
                (int)_pendingLogicalHeight));
        }

        private void RecoverDevice(DirectXResourceManager resources)
        {
            // 设备丢失后位图全部失效，纹理缓存必须一起丢弃。
            _textureCache.Clear();
            ClearAllItems();

            if (resources.TryRecover())
            {
                UpdateLayerSlotLengths();
                _canvasWidth = Math.Max(1f, _pendingLogicalWidth * resources.Scale);
                _canvasHeight = Math.Max(1f, _pendingLogicalHeight * resources.Scale);
                _needsClear = true;
            }
            else
            {
                Thread.Sleep(500);
            }
        }

        private void ApplyPendingSize()
        {
            float width;
            float height;
            float scale;

            lock (_sizeLock)
            {
                if (!_sizeDirty)
                {
                    return;
                }

                _sizeDirty = false;
                width = _pendingLogicalWidth;
                height = _pendingLogicalHeight;
                scale = _pendingScale;
            }

            var resources = _resources;
            if (resources == null)
            {
                return;
            }

            if (!resources.Resize(width, height, scale))
            {
                _canvasWidth = resources.CanvasWidth;
                _canvasHeight = resources.CanvasHeight;
                return;
            }

            _canvasWidth = resources.CanvasWidth;
            _canvasHeight = resources.CanvasHeight;

            if (Math.Abs(scale - _scale) > 0.001f)
            {
                // 字号是物理像素，DPI 变了必须重新排版：清掉屏上弹幕，让后续弹幕按新尺寸生成。
                _scale = scale;
                _configState.RollingSpeed = (float)(_rollingSpeedBase * 0.02 * _scale);
                ClearAllItems();
            }

            UpdateLayerSlotLengths();
            _needsClear = true;
        }

        private void UpdateLayerSlotLengths()
        {
            var height = (uint)Math.Max(1, (int)_canvasHeight);
            for (var i = 0; i < _layers.Length; i++)
            {
                _layers[i].UpdateSlotLength(height, _configState.RollingAreaRatio);
            }
        }

        private void ProcessCommands()
        {
            RenderCommand command;
            while (_commands.TryDequeue(out command))
            {
                switch (command.Kind)
                {
                    case CommandKind.AddItem:
                        AddItem(command.LayerId, command.Item);
                        break;
                    case CommandKind.Clear:
                        ClearAllItems();
                        _needsClear = true;
                        break;
                    case CommandKind.ClearLayer:
                        if (command.LayerId < _layers.Length)
                        {
                            _layers[command.LayerId].Clear(_textureCache, _pool);
                            _needsClear = true;
                        }

                        break;
                    case CommandKind.SetLayerEnabled:
                        if (command.LayerId < _layers.Length)
                        {
                            var layer = _layers[command.LayerId];
                            layer.IsEnabled = command.Flag;
                            if (!command.Flag)
                            {
                                // 关闭图层时连屏上的弹幕一起清掉，避免恢复时凭空移动。
                                layer.Clear(_textureCache, _pool);
                            }

                            _needsClear = true;
                        }

                        break;
                    case CommandKind.UpdateConfiguration:
                        ApplyConfigurationCore(command.Configuration);
                        break;
                    case CommandKind.SetDebugMode:
                        _debugMode = command.Flag;
                        _needsClear = true;
                        break;
                }
            }
        }

        /// <summary>
        /// 应用配置（渲染线程）。
        /// </summary>
        private void ApplyConfigurationCore(DanmakuConfiguration configuration)
        {
            if (configuration == null)
            {
                return;
            }

            if (configuration.RollingSpeedBase.HasValue)
            {
                _rollingSpeedBase = configuration.RollingSpeedBase.Value;
            }

            _configState.ApplyConfiguration(configuration, _scale, ratio =>
            {
                var height = (uint)Math.Max(1, (int)_canvasHeight);
                for (var i = 0; i < _layers.Length; i++)
                {
                    _layers[i].UpdateSlotLength(height, ratio);
                }
            });

            _needsClear = true;
        }

        #endregion

        #region 位置更新

        private void UpdatePositions(float elapsedMs)
        {
            _frameElapsedMs = elapsedMs;
            for (var i = 0; i < _layers.Length; i++)
            {
                _updateCounts[i] = 0;
            }

            if (_configState.EnableParallelUpdate && _layers.Length > 1)
            {
                System.Threading.Tasks.Parallel.For(0, _layers.Length, _updateLayerAction);
            }
            else
            {
                for (var i = 0; i < _layers.Length; i++)
                {
                    UpdateLayerAt(i);
                }
            }

            var count = 0;
            for (var i = 0; i < _layers.Length; i++)
            {
                count += _updateCounts[i];
            }

            if (count == 0 && _activeCount > 0)
            {
                _needsClear = true;
            }

            _activeCount = count;

            // 弹出状态：每条弹幕第一次参与更新时记录上屏时间。
            if (count > 0)
            {
                _needsClear = false;
            }
        }

        private float _frameElapsedMs;

        private readonly int[] _updateCounts = new int[(int)DanmakuDefaultLayerDef.DefaultLayerCount];

        private void UpdateLayerAt(int layerIndex)
        {
            var layer = _layers[layerIndex];
            if (!layer.IsEnabled)
            {
                _updateCounts[layerIndex] = 0;
                return;
            }

            var items = layer.Items;
            var slotManager = layer.YSlotManager;
            var canvasWidth = _canvasWidth;
            var canvasHeight = _canvasHeight;
            var count = 0;

            for (var i = items.Count - 1; i >= 0; i--)
            {
                var item = items[i];

                if (!item.IsFirstRenderTimeSet)
                {
                    item.FirstRenderTime = _totalTime;
                    item.IsFirstRenderTimeSet = true;
                }

                var durationMs = (float)(_totalTime - item.FirstRenderTime).TotalMilliseconds;
                var remove = false;

                switch (item.Item.Mode)
                {
                    case DanmakuMode.Rolling:
                        item.X -= _frameElapsedMs * AdjustRollingSpeed(item.Width);
                        if (item.NeedToReleaseYSlot && item.X < canvasWidth - item.Width - 48f)
                        {
                            slotManager.ReleaseYSlot(item.Id, (uint)item.StartY);
                            item.NeedToReleaseYSlot = false;
                        }

                        if (item.X < -item.Width * 1.2f)
                        {
                            remove = true;
                        }

                        break;

                    case DanmakuMode.ReverseRolling:
                        item.X += _frameElapsedMs * AdjustRollingSpeed(item.Width);
                        if (item.NeedToReleaseYSlot && item.X > 48f)
                        {
                            slotManager.ReleaseYSlot(item.Id, (uint)item.StartY);
                            item.NeedToReleaseYSlot = false;
                        }

                        if (item.X >= canvasWidth)
                        {
                            remove = true;
                        }

                        break;

                    case DanmakuMode.Bottom:
                    case DanmakuMode.Top:
                        item.X = (canvasWidth - item.Width) * 0.5f;
                        var maxDuration = item.Item.DurationMs > 0 ? (float)item.Item.DurationMs : TopBottomDurationMs;
                        if (durationMs > maxDuration)
                        {
                            remove = true;
                            if (item.NeedToReleaseYSlot)
                            {
                                slotManager.ReleaseYSlot(item.Id, (uint)item.StartY);
                                item.NeedToReleaseYSlot = false;
                            }
                        }

                        break;

                    case DanmakuMode.Subtitle:
                        item.X = (canvasWidth - item.Width) * 0.5f;
                        var subtitleDuration = item.Item.DurationMs > 0 ? (float)item.Item.DurationMs : TopBottomDurationMs;
                        if (durationMs > subtitleDuration)
                        {
                            remove = true;
                        }

                        break;

                    case DanmakuMode.Advanced:
                        remove = !UpdateAdvancedItem(item, durationMs, canvasWidth, canvasHeight);
                        break;

                    default:
                        remove = true;
                        break;
                }

                if (remove)
                {
                    RemoveItemAt(layer, i);
                }
                else
                {
                    count++;
                }
            }

            _updateCounts[layerIndex] = count;
        }

        /// <summary>
        /// 高级弹幕：按时间在 Start → End 之间平移，并按 Alpha 字段淡入淡出。
        /// </summary>
        private bool UpdateAdvancedItem(RenderItem item, float durationMs, float canvasWidth, float canvasHeight)
        {
            var totalDuration = item.Item.DurationMs > 0 ? (float)item.Item.DurationMs : 4000f;
            if (durationMs > totalDuration)
            {
                return false;
            }

            var translateElapsed = durationMs - (float)item.Item.TranslationDelayMs;
            if (translateElapsed < 0f)
            {
                translateElapsed = 0f;
            }

            var translateDuration = (float)item.Item.TranslationDurationMs;
            var progress = translateDuration > 0f ? Math.Min(1f, translateElapsed / translateDuration) : 1f;

            item.X = item.StartX + ((item.EndX - item.StartX) * progress);
            item.Y = item.StartY + ((item.EndY - item.StartY) * progress);

            // 透明度：0-255 映射到 0-1，未配置时跟随全局。
            if (item.Item.StartAlpha > 0 || item.Item.EndAlpha > 0)
            {
                var alphaElapsed = durationMs - (float)item.Item.AlphaDelayMs;
                if (alphaElapsed < 0f)
                {
                    alphaElapsed = 0f;
                }

                var alphaDuration = (float)item.Item.AlphaDurationMs;
                var alphaProgress = alphaDuration > 0f ? Math.Min(1f, alphaElapsed / alphaDuration) : 1f;
                var start = item.Item.StartAlpha / 255f;
                var end = item.Item.EndAlpha / 255f;
                item.OpacityOverride = start + ((end - start) * alphaProgress);
            }
            else
            {
                item.OpacityOverride = -1f;
            }

            return item.X > -item.Width && item.X < canvasWidth + item.Width && item.Y > -item.Height && item.Y < canvasHeight + item.Height;
        }

        private float AdjustRollingSpeed(float width)
        {
            var factor = Math.Min(width * RollingSpeedWidthFactor, RollingSpeedWidthCap) + 1f;
            return _configState.RollingSpeed * factor;
        }

        private void RemoveItemAt(RenderLayer layer, int index)
        {
            var item = layer.Items[index];

            if (item.NeedToReleaseYSlot)
            {
                layer.YSlotManager.ReleaseYSlot(item.Id, (uint)item.StartY);
                item.NeedToReleaseYSlot = false;
            }

            if (item.HasTexture)
            {
                _textureCache.Release(item.Key);
                item.HasTexture = false;
            }

            item.Reset();
            _pool.Push(item);
            layer.Items.RemoveAt(index);
        }

        private void ClearAllItems()
        {
            for (var i = 0; i < _layers.Length; i++)
            {
                _layers[i].Clear(_textureCache, _pool);
            }

            _activeCount = 0;
            _needsClear = true;
        }

        #endregion

        #region 生命周期

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _renderWake.Set();

            var thread = _renderThread;
            if (thread != null)
            {
                try
                {
                    if (thread.Join(2000))
                    {
                        _threadStarted.Dispose();
                        _renderWake.Dispose();
                    }
                    else
                        Logger.Log("[engine] 渲染线程正在结束，退出后释放资源");
                }
                catch
                {
                    // 忽略。
                }

                _renderThread = null;
            }
        }

        private void ReleaseRenderingResources()
        {
            try
            {
                ClearAllItems();
                _textureCache.Dispose();
                DisposeTextFormats();

                var overlay = _debugOverlay;
                if (overlay != null)
                {
                    overlay.Dispose();
                    _debugOverlay = null;
                }

                if (_dwriteFactory != null)
                {
                    _dwriteFactory.Dispose();
                }

                var resources = _resources;
                if (resources != null)
                {
                    resources.Dispose();
                    _resources = null;
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("释放资源失败：" + ex.Message);
            }

        }

        #endregion
    }
}
