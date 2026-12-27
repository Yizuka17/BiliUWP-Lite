// 对应 Richasy/danmaku-kernel 的 src/Danmaku.Core/DanmakuRenderer.cs（MIT，Copyright (c) Richasy）：
// 职责相同；图形栈（SharpDX）、线程模型与对外契约由本仓库重写。
using System;
using System.Collections.Generic;

namespace DanmakuDirectX
{
    /// <summary>
    /// DirectX 弹幕渲染器：对外唯一的入口，内部由「调度器 + 渲染引擎」组成。
    ///
    /// 与 Win2D 那一类实现不同，这里不创建任何 XAML 子元素来画弹幕：
    /// 面板上只有一个 <see cref="SwapChainPanel"/>，所有文字都被光栅化成纹理后
    /// 由渲染线程用 Direct3D 交换链直接 Present，因此弹幕数量再多也不会产生
    /// 成千上万个 UIElement 带来的布局 / 命中测试开销。
    /// </summary>
    /// <example>
    /// <code>
    /// // 两个平台用法一致（命名空间都是 DanmakuDirectX）
    /// var renderer = new DanmakuDirectXRenderer(rootGrid);
    /// renderer.SetDanmakuList(items);
    /// renderer.UpdateTime((uint)player.Position.TotalMilliseconds);
    /// </code>
    /// </example>
    public sealed class DanmakuDirectXRenderer : IDisposable
    {
        private readonly SwapChainPanel _panel;
        private readonly bool _ownsPanel;
        private readonly DanmakuRenderEngine _engine;
        private readonly DanmakuScheduler _scheduler;

        private bool _disposed;

        private struct PanelBinding
        {
            public SwapChainPanel Panel;
            public bool Owned;
        }

        /// <summary>
        /// 在指定容器里创建一个充满容器的弹幕层。若容器里已经有 SwapChainPanel，则直接复用。
        /// 必须在 UI 线程构造。
        /// </summary>
        /// <param name="rootGrid">承载弹幕的容器。</param>
        /// <param name="initialConfig">初始配置，null 使用默认值。</param>
        public DanmakuDirectXRenderer(Grid rootGrid, DanmakuConfiguration initialConfig = null)
            : this(AttachPanel(rootGrid), initialConfig)
        {
        }

        /// <summary>
        /// 使用宿主自己的 SwapChainPanel 作为渲染目标。必须在 UI 线程构造。
        /// </summary>
        /// <param name="swapChainPanel">目标面板。</param>
        /// <param name="initialConfig">初始配置，null 使用默认值。</param>
        public DanmakuDirectXRenderer(SwapChainPanel swapChainPanel, DanmakuConfiguration initialConfig = null)
            : this(
                new PanelBinding
                {
                    Panel = swapChainPanel ?? throw new ArgumentNullException(nameof(swapChainPanel)),
                    Owned = false,
                },
                initialConfig)
        {
        }

        private DanmakuDirectXRenderer(PanelBinding binding, DanmakuConfiguration initialConfig)
        {
            _panel = binding.Panel;
            _ownsPanel = binding.Owned;

            _scheduler = new DanmakuScheduler();
            _scheduler.ItemReady += OnSchedulerItemReady;

            _engine = new DanmakuRenderEngine(_panel, initialConfig);

            _panel.SizeChanged += OnPanelSizeChanged;
            _panel.CompositionScaleChanged += OnCompositionScaleChanged;
            _panel.Loaded += OnPanelLoaded;
            _panel.Unloaded += OnPanelUnloaded;

            SyncPanelSize();

            Logger.Log(string.Format(
                "[renderer] 创建完成：面板 {0:F0}x{1:F0}, CompositionScale={2:F2}, 可用={3}",
                _panel.ActualWidth,
                _panel.ActualHeight,
                GetPanelScale(),
                _engine.IsReady));
        }

        #region 属性

        /// <summary>渲染目标面板。</summary>
        public SwapChainPanel SwapChainPanel
        {
            get { return _panel; }
        }

        /// <summary>是否显示左上角性能面板。</summary>
        public bool DebugMode
        {
            get { return _engine.DebugMode; }
            set { _engine.DebugMode = value; }
        }

        /// <summary>当前帧率（约值）。</summary>
        public double FrameRate
        {
            get { return _engine.FrameRate; }
        }

        private float _maximumScale = float.MaxValue;

        public void SetMaximumScale(float scale)
        {
            ThrowIfDisposed();
            if (_maximumScale == scale) return;
            _maximumScale = scale;
            SyncPanelSize();
        }

        public void SetFrameRateLimit(int framesPerSecond)
        {
            ThrowIfDisposed();
            _engine.SetFrameRateLimit(framesPerSecond);
        }

        /// <summary>当前屏上的弹幕数量。</summary>
        public int ActiveCount
        {
            get { return _engine.ActiveCount; }
        }

        /// <summary>DirectX 是否初始化成功。</summary>
        public bool IsReady
        {
            get { return _engine.IsReady; }
        }

        /// <summary>最近一次 DirectX 错误，正常时为空。</summary>
        public string LastError
        {
            get { return _engine.LastError; }
        }

        #endregion

        #region 配置与列表

        /// <summary>更新外观配置（只应用非空项）。</summary>
        public void UpdateConfiguration(DanmakuConfiguration configuration)
        {
            ThrowIfDisposed();
            _engine.ApplyConfiguration(configuration);
        }

        /// <summary>
        /// 设置整个弹幕列表（会清屏，随后从当前播放时间继续）。
        /// </summary>
        public void SetDanmakuList(IEnumerable<DanmakuItem> danmakuList, uint positionMs = 0)
        {
            ThrowIfDisposed();
            _engine.RequestClear();
            _scheduler.SetDanmakuList(danmakuList);
            if (positionMs > 0) _scheduler.Seek(positionMs);
        }

        /// <summary>
        /// 追加弹幕列表（按 Id 去重，可与 <see cref="SetDanmakuList"/> 混用）。
        /// </summary>
        public void AddDanmakuList(IEnumerable<DanmakuItem> danmakuList)
        {
            ThrowIfDisposed();
            _scheduler.AddDanmakuList(danmakuList);
        }

        /// <summary>
        /// 取一份当前弹幕列表快照。
        /// </summary>
        public List<DanmakuItem> GetDanmakuList()
        {
            ThrowIfDisposed();
            return _scheduler.GetSnapshot();
        }

        /// <summary>
        /// 立即上屏一条实时弹幕（不参与时间轴）。
        /// </summary>
        /// <param name="item">弹幕。</param>
        /// <param name="insertToList">是否同时插入内部列表。</param>
        public void AddRealtimeDanmaku(DanmakuItem item, bool insertToList = false)
        {
            ThrowIfDisposed();

            if (item == null)
            {
                return;
            }

            item.AllowDensityControl = false;
            item.IsRealtime = true;

            _engine.EnqueueItem(DanmakuScheduler.GetLayerId(item.Mode), item);

            if (insertToList)
            {
                _scheduler.AddDanmakuList(new[] { item });
            }
        }

        /// <summary>按类型开关弹幕，参数为 null 表示不改变。</summary>
        public void SetDanmakuEnabledType(bool? isRollingEnabled, bool? isTopEnabled, bool? isBottomEnabled)
        {
            ThrowIfDisposed();
            _scheduler.SetEnabled(isRollingEnabled, isTopEnabled, isBottomEnabled);
        }

        #endregion

        #region 播放控制

        /// <summary>
        /// 推进播放时间（毫秒）。由宿主的播放进度回调驱动。
        /// </summary>
        public void UpdateTime(uint currentMs)
        {
            ThrowIfDisposed();
            _scheduler.UpdateTime(currentMs);
        }

        /// <summary>暂停（画面保持在最后一帧）。</summary>
        public void Pause()
        {
            ThrowIfDisposed();
            _engine.SetPaused(true);
        }

        /// <summary>恢复。</summary>
        public void Resume()
        {
            ThrowIfDisposed();
            _engine.SetPaused(false);
        }

        /// <summary>停止并清屏。</summary>
        public void Stop()
        {
            ThrowIfDisposed();
            _engine.SetPaused(true);
            _engine.RequestClear();
        }

        /// <summary>从头开始。</summary>
        public void Restart()
        {
            ThrowIfDisposed();
            Seek(0);
        }

        /// <summary>跳转到指定时间。</summary>
        public void Seek(uint targetMs)
        {
            ThrowIfDisposed();
            _scheduler.Seek(targetMs);
            _engine.RequestClear();
        }

        #endregion

        #region 图层与清理

        /// <summary>清空所有弹幕（列表与屏幕）。</summary>
        public void Clear()
        {
            ThrowIfDisposed();
            _scheduler.Clear();
            _engine.RequestClear();
        }

        /// <summary>只清屏，保留列表与播放进度。</summary>
        public void ClearScreen()
        {
            ThrowIfDisposed();
            _engine.RequestClear();
        }

        /// <summary>清空指定图层。</summary>
        public void ClearLayer(uint layerId)
        {
            ThrowIfDisposed();
            _engine.RequestClearLayer(layerId);
        }

        /// <summary>启用 / 禁用某个图层。</summary>
        public void SetLayerRenderState(uint layerId, bool render)
        {
            ThrowIfDisposed();
            _engine.SetLayerEnabled(layerId, render);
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

            Logger.Log("[renderer] 开始释放");

            try
            {
                _panel.SizeChanged -= OnPanelSizeChanged;
                _panel.CompositionScaleChanged -= OnCompositionScaleChanged;
                _panel.Loaded -= OnPanelLoaded;
                _panel.Unloaded -= OnPanelUnloaded;
                _scheduler.ItemReady -= OnSchedulerItemReady;
            }
            catch
            {
                // 面板已经被回收时退订可能失败，忽略。
            }

            _engine.Dispose();

            if (_ownsPanel)
            {
                try
                {
                    var parent = _panel.Parent as Panel;
                    if (parent != null)
                    {
                        parent.Children.Remove(_panel);
                    }
                }
                catch
                {
                    // 忽略。
                }
            }
        }

        #endregion

        #region 内部

        private static PanelBinding AttachPanel(Grid rootGrid)
        {
            if (rootGrid == null)
            {
                throw new ArgumentNullException(nameof(rootGrid));
            }

            SwapChainPanel existing = null;
            for (var i = 0; i < rootGrid.Children.Count; i++)
            {
                existing = rootGrid.Children[i] as SwapChainPanel;
                if (existing != null)
                {
                    break;
                }
            }

            if (existing != null)
            {
                return new PanelBinding { Panel = existing, Owned = false };
            }

            var panel = new SwapChainPanel
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
            };

            rootGrid.Children.Add(panel);
            return new PanelBinding { Panel = panel, Owned = true };
        }

        private void OnSchedulerItemReady(uint layerId, DanmakuItem item)
        {
            _engine.EnqueueItem(layerId, item);
        }

        private void OnPanelSizeChanged(object sender, SizeChangedEventArgs e)
        {
            _engine.NotifySizeChanged(e.NewSize.Width, e.NewSize.Height, GetPanelScale());
        }

        private void OnCompositionScaleChanged(SwapChainPanel sender, object args)
        {
            _engine.NotifySizeChanged(_panel.ActualWidth, _panel.ActualHeight, GetPanelScale());
        }

        private void OnPanelLoaded(object sender, RoutedEventArgs e)
        {
            SyncPanelSize();

            // 构造期面板可能还没合成节点，SetSwapChain 会静默失败；这里补一次重绑。
            Logger.Log("[renderer] 面板 Loaded，重绑交换链");
            _engine.RequestPanelRebind();
            _engine.SetSuspended(false);
        }

        private void OnPanelUnloaded(object sender, RoutedEventArgs e)
        {
            _engine.SetSuspended(true);
        }

        private void SyncPanelSize()
        {
            try
            {
                _engine.NotifySizeChanged(_panel.ActualWidth, _panel.ActualHeight, GetPanelScale());
            }
            catch
            {
                // 面板可能还没挂到可视化树上。
            }
        }

        private float GetPanelScale()
        {
            try
            {
                var scale = (float)_panel.CompositionScaleY;
                if (scale > 0.1f && !float.IsNaN(scale) && !float.IsInfinity(scale))
                {
                    return Math.Min(scale, _maximumScale);
                }
            }
            catch
            {
                // 忽略。
            }

            return 1f;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(DanmakuDirectXRenderer));
            }
        }

        #endregion
    }
}
