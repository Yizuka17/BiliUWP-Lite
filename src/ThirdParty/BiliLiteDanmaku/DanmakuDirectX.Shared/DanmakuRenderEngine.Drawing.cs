// 对应 Richasy/danmaku-kernel 的 src/Danmaku.Core/DanmakuDirectXRender.Methods.cs（MIT，Copyright (c) Richasy）：
// 职责相同；图形栈（SharpDX）、线程模型与对外契约由本仓库重写。
using System;
using System.Collections.Generic;
using SharpDX;
using SharpDX.DirectWrite;
using SharpDX.Mathematics.Interop;
using D2DBitmap = SharpDX.Direct2D1.Bitmap1;
using D2DBitmapInterpolationMode = SharpDX.Direct2D1.BitmapInterpolationMode;
using D2DBitmapOptions = SharpDX.Direct2D1.BitmapOptions;
using D2DBitmapProperties1 = SharpDX.Direct2D1.BitmapProperties1;
using D2DDeviceContext = SharpDX.Direct2D1.DeviceContext;
using D2DPixelFormat = SharpDX.Direct2D1.PixelFormat;
using D2DSolidColorBrush = SharpDX.Direct2D1.SolidColorBrush;
using D2DTextAntialiasMode = SharpDX.Direct2D1.TextAntialiasMode;
using DxgiFormat = SharpDX.DXGI.Format;

namespace DanmakuDirectX
{
    /// <summary>
    /// 渲染引擎的「上屏」部分：建项、文字光栅化、逐帧绘制。
    /// 全部方法只在渲染线程调用。
    /// </summary>
    internal sealed partial class DanmakuRenderEngine
    {
        /// <summary>
        /// 预计算 8 方向描边偏移，保证笔画转折处不留缝。
        /// </summary>
        private static readonly float[] OutlineOffsetX = { -1f, 1f, 0f, 0f, -1f, 1f, -1f, 1f };
        private static readonly float[] OutlineOffsetY = { 0f, 0f, -1f, 1f, -1f, -1f, 1f, 1f };

        /// <summary>
        /// D2D1_DRAW_TEXT_OPTIONS_ENABLE_COLOR_FONT（Win10+，SharpDX 未定义枚举值）。
        /// </summary>
        private const SharpDX.Direct2D1.DrawTextOptions EnableColorFontOption = (SharpDX.Direct2D1.DrawTextOptions)4;

        #region 建项

        private void AddItem(uint layerId, DanmakuItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.Text) || layerId >= _layers.Length)
            {
                return;
            }

            if (!IsRenderableMode(item.Mode))
            {
                LogDrop("模式不可渲染(" + item.Mode + ")", item);
                return;
            }

            var layer = _layers[layerId];
            if (!layer.IsEnabled) return;

            if (_configState.RollingDensity > 0
                && item.Mode == DanmakuMode.Rolling
                && layer.Items.Count >= _configState.RollingDensity)
            {
                LogDrop("同屏数量超过 RollingDensity=" + _configState.RollingDensity, item);
                return;
            }

            var baseFontSize = item.BaseFontSize > 0f ? item.BaseFontSize : DanmakuItem.DefaultBaseFontSize;
            var fontSize = item.KeepDefinedFontSize ? baseFontSize : baseFontSize * _scale * _configState.FontSizeScale;
            if (fontSize < 1f)
            {
                LogDrop("计算出的字号 < 1（BaseFontSize=" + baseFontSize + ", scale=" + _scale + "）", item);
                return;
            }

            var fontFamily = string.IsNullOrEmpty(item.FontFamilyName) ? _configState.FontFamilyName : item.FontFamilyName;
            var isBold = item.IsBold ?? _configState.IsTextBold;
            var outlineSize = item.HasOutline ? Math.Max(0f, item.OutlineSize) : 0f;

            var renderItem = _pool.Count > 0 ? _pool.Pop() : new RenderItem();
            renderItem.Reset();
            renderItem.Item = item;
            renderItem.FontSize = fontSize;
            renderItem.BitmapOffset = outlineSize;
            renderItem.Key = new TextureKey(
                item.Text,
                PackRgb(item.TextColor),
                PackRgb(item.OutlineColor),
                fontSize,
                outlineSize,
                outlineSize > 0f,
                isBold,
                fontFamily);

            try
            {
                var textFormat = GetOrCreateTextFormat(fontFamily, fontSize, isBold);
                renderItem.TextLayout = new TextLayout(
                    _dwriteFactory,
                    item.Text,
                    textFormat,
                    Math.Max(64f, _canvasWidth),
                    Math.Max(64f, _canvasHeight));

                var metrics = renderItem.TextLayout.Metrics;
                renderItem.Width = metrics.Width + 8f;
                renderItem.Height = metrics.Height;
            }
            catch (Exception ex)
            {
                Logger.LogError("[item] 创建文字布局失败", ex);
                ReturnToPool(renderItem);
                return;
            }

            if (renderItem.Width <= 0f || renderItem.Height <= 0f
                || renderItem.Width >= MaxDanmakuSize || renderItem.Height >= MaxDanmakuSize)
            {
                LogDrop(string.Format("排版尺寸非法 ({0:F1}x{1:F1})", renderItem.Width, renderItem.Height), item);
                ReturnToPool(renderItem);
                return;
            }

            switch (item.Mode)
            {
                case DanmakuMode.Rolling:
                case DanmakuMode.ReverseRolling:
                case DanmakuMode.Top:
                case DanmakuMode.Bottom:
                    if (!TryPlace(layer, renderItem))
                    {
                        ReturnToPool(renderItem);
                        return;
                    }
                    if (item.Mode == DanmakuMode.Rolling) renderItem.StartX = _canvasWidth;
                    if (item.Mode == DanmakuMode.ReverseRolling) renderItem.StartX = -renderItem.Width;
                    break;

                case DanmakuMode.Subtitle:
                    renderItem.StartX = (_canvasWidth - renderItem.Width) * 0.5f;
                    renderItem.StartY = Math.Max(0f, _canvasHeight - renderItem.Height - 24f);
                    break;

                case DanmakuMode.Advanced:
                    CalculateAdvancedPosition(renderItem);
                    break;
            }

            renderItem.X = renderItem.StartX;
            renderItem.Y = renderItem.StartY;

            layer.Items.Add(renderItem);
            _dirty = true;

            _addedCount++;
            if (_addedCount == 1)
            {
                Logger.Log(string.Format(
                    "[item] 第一条弹幕已上屏：\"{0}\" 模式={1} 字号={2:F1} 尺寸={3:F1}x{4:F1} X={5:F1} Y={6:F1}",
                    Truncate(item.Text),
                    item.Mode,
                    renderItem.FontSize,
                    renderItem.Width,
                    renderItem.Height,
                    renderItem.X,
                    renderItem.Y));
            }
        }

        /// <summary>
        /// 记录一条被丢弃的弹幕（前 5 条逐条记，之后每 200 条汇总一次，避免刷屏）。
        /// </summary>
        private void LogDrop(string reason, DanmakuItem item)
        {
            _dropCount++;
            if (_dropCount <= 5)
            {
                Logger.Log("[item] 丢弃弹幕（" + reason + "）：\"" + Truncate(item != null ? item.Text : null) + "\"");
            }
            else if (_dropCount % 200 == 0)
            {
                Logger.Log("[item] 已累计丢弃 " + _dropCount + " 条弹幕，最近原因：" + reason);
            }
        }

        private static string Truncate(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            return text.Length <= 40 ? text : text.Substring(0, 40) + "…";
        }

        private static int Direction(DanmakuMode mode) =>
            mode == DanmakuMode.Rolling ? -1 : mode == DanmakuMode.ReverseRolling ? 1 : 0;

        private bool TryPlace(RenderLayer layer, RenderItem next)
        {
            var slots = layer.YSlotManager;
            var bottom = _configState.NoOverlapSubtitle
                ? Math.Max(_canvasHeight - 100f, _canvasHeight * 0.8f) : _canvasHeight;
            slots.Begin(_canvasWidth, next.Width, Direction(next.Item.Mode),
                next.Item.Mode == DanmakuMode.Bottom ? (float?)(bottom - next.Item.MarginBottom) : null);
            foreach (var other in _layers)
            {
                if (!other.IsEnabled || (!_configState.AutoControlDensity && other != layer)) continue;
                foreach (var item in other.Items)
                {
                    var mode = item.Item.Mode;
                    if (mode == DanmakuMode.Advanced || mode == DanmakuMode.Subtitle) continue;
                    var top = mode == DanmakuMode.Bottom
                        ? bottom - item.Item.MarginBottom - item.Height - item.StartY : item.StartY;
                    slots.Occupy(top - item.BitmapOffset, item.Height + 2 * item.BitmapOffset,
                        Direction(mode), item.X, item.Width);
                }
            }
            if (!slots.TryGetY(next.Height + 2 * next.BitmapOffset, out var y)) return false;
            next.StartY = y + next.BitmapOffset;
            return true;
        }

        private void ReturnToPool(RenderItem renderItem)
        {
            if (renderItem == null)
            {
                return;
            }

            renderItem.Reset();
            _pool.Push(renderItem);
        }

        /// <summary>
        /// 计算高级弹幕的起止坐标。
        /// </summary>
        private void CalculateAdvancedPosition(RenderItem renderItem)
        {
            var item = renderItem.Item;

            if (item.AlignmentMode == DanmakuAlignmentMode.Default)
            {
                renderItem.StartX = item.StartX > 1f ? item.StartX : item.StartX * _canvasWidth;
                renderItem.StartY = item.StartY > 1f ? item.StartY : item.StartY * _canvasHeight;
                renderItem.EndX = item.EndX > 1f ? item.EndX : item.EndX * _canvasWidth;
                renderItem.EndY = item.EndY > 1f ? item.EndY : item.EndY * _canvasHeight;

                switch (item.AnchorMode)
                {
                    case DanmakuAlignmentMode.LowerCenter:
                    case DanmakuAlignmentMode.MiddleCenter:
                    case DanmakuAlignmentMode.UpperCenter:
                        renderItem.StartX -= renderItem.Width * 0.5f;
                        renderItem.EndX -= renderItem.Width * 0.5f;
                        break;
                    case DanmakuAlignmentMode.LowerRight:
                    case DanmakuAlignmentMode.MiddleRight:
                    case DanmakuAlignmentMode.UpperRight:
                        renderItem.StartX -= renderItem.Width;
                        renderItem.EndX -= renderItem.Width;
                        break;
                }

                switch (item.AnchorMode)
                {
                    case DanmakuAlignmentMode.LowerLeft:
                    case DanmakuAlignmentMode.LowerCenter:
                    case DanmakuAlignmentMode.LowerRight:
                        renderItem.StartY -= renderItem.Height;
                        renderItem.EndY -= renderItem.Height;
                        break;
                    case DanmakuAlignmentMode.MiddleLeft:
                    case DanmakuAlignmentMode.MiddleCenter:
                    case DanmakuAlignmentMode.MiddleRight:
                        renderItem.StartY -= renderItem.Height * 0.5f;
                        renderItem.EndY -= renderItem.Height * 0.5f;
                        break;
                }
            }
            else
            {
                switch (item.AlignmentMode)
                {
                    case DanmakuAlignmentMode.LowerLeft:
                    case DanmakuAlignmentMode.MiddleLeft:
                    case DanmakuAlignmentMode.UpperLeft:
                        renderItem.StartX = item.MarginLeft;
                        break;
                    case DanmakuAlignmentMode.LowerCenter:
                    case DanmakuAlignmentMode.MiddleCenter:
                    case DanmakuAlignmentMode.UpperCenter:
                        renderItem.StartX = (_canvasWidth - renderItem.Width) * 0.5f;
                        break;
                    default:
                        renderItem.StartX = _canvasWidth - renderItem.Width - item.MarginRight;
                        break;
                }

                switch (item.AlignmentMode)
                {
                    case DanmakuAlignmentMode.LowerLeft:
                    case DanmakuAlignmentMode.LowerCenter:
                    case DanmakuAlignmentMode.LowerRight:
                        renderItem.StartY = _canvasHeight - renderItem.Height - item.MarginBottom;
                        break;
                    case DanmakuAlignmentMode.MiddleLeft:
                    case DanmakuAlignmentMode.MiddleCenter:
                    case DanmakuAlignmentMode.MiddleRight:
                        renderItem.StartY = (_canvasHeight - renderItem.Height) * 0.5f;
                        break;
                    default:
                        renderItem.StartY = 0f;
                        break;
                }

                renderItem.EndX = renderItem.StartX;
                renderItem.EndY = renderItem.StartY;
            }

            renderItem.TranslationSpeedX = 0f;
            renderItem.TranslationSpeedY = 0f;
        }

        private static bool IsRenderableMode(DanmakuMode mode)
        {
            switch (mode)
            {
                case DanmakuMode.Rolling:
                case DanmakuMode.Bottom:
                case DanmakuMode.Top:
                case DanmakuMode.ReverseRolling:
                case DanmakuMode.Advanced:
                case DanmakuMode.Subtitle:
                    return true;
                default:
                    return false;
            }
        }

        #endregion

        #region 文字光栅化

        /// <summary>
        /// 补齐本帧还需要位图的弹幕。必须在 BeginDraw 之前调用（光栅化要切换渲染目标）。
        /// </summary>
        private void PrepareTextures(DirectXResourceManager resources)
        {
            var context = resources.Context;
            if (context == null)
            {
                return;
            }

            for (var i = 0; i < _layers.Length; i++)
            {
                var layer = _layers[i];
                if (!layer.IsEnabled)
                {
                    continue;
                }

                var items = layer.Items;
                for (var j = 0; j < items.Count; j++)
                {
                    var item = items[j];
                    if (item.HasTexture)
                    {
                        continue;
                    }

                    int width;
                    int height;
                    D2DBitmap cached;
                    if (_textureCache.TryAcquire(item.Key, out cached, out width, out height))
                    {
                        item.Bitmap = cached;
                        item.HasTexture = true;
                        continue;
                    }

                    var bitmap = RasterizeText(context, item, out width, out height);
                    if (bitmap == null)
                    {
                        _rasterFailCount++;
                        if (_rasterFailCount <= 5)
                        {
                            Logger.Log("[texture] 文字光栅化失败，该条弹幕不会显示：\"" + Truncate(item.Item != null ? item.Item.Text : null) + "\"");
                        }
                        else if (_rasterFailCount % 200 == 0)
                        {
                            Logger.Log("[texture] 已累计光栅化失败 " + _rasterFailCount + " 条");
                        }

                        continue;
                    }

                    item.Bitmap = _textureCache.AddOrGet(item.Key, bitmap, width, height);
                    item.HasTexture = true;
                }
            }
        }

        /// <summary>
        /// 把一条弹幕的文字（含描边）画到一张独立的透明位图上。
        /// </summary>
        private D2DBitmap RasterizeText(D2DDeviceContext context, RenderItem item, out int width, out int height)
        {
            var padding = item.BitmapOffset;
            width = (int)Math.Ceiling(item.Width + (padding * 2f));
            height = (int)Math.Ceiling(item.Height + (padding * 2f));

            if (width <= 0 || height <= 0 || width > 4096 || height > 4096)
            {
                return null;
            }

            var previousTarget = context.Target;
            D2DBitmap bitmap = null;

            try
            {
                // 注意：离屏目标只能带 Target；CannotDraw 是交换链后备缓冲专用的，
                // 两者混用会让 EndDraw 直接返回 D2DERR_BITMAP_CANNOT_DRAW。
                var properties = new D2DBitmapProperties1(
                    new D2DPixelFormat(DxgiFormat.B8G8R8A8_UNorm, SharpDX.Direct2D1.AlphaMode.Premultiplied),
                    96f,
                    96f,
                    D2DBitmapOptions.Target);

                bitmap = new D2DBitmap(context, new Size2(width, height), properties);
                context.Target = bitmap;
                context.BeginDraw();
                context.Clear(new RawColor4(0f, 0f, 0f, 0f));

                if (padding > 0f)
                {
                    var textColor = item.Item.TextColor;
                    var outlineColor = (textColor.R + textColor.G + textColor.B) < 0x20
                        ? Windows.UI.Color.FromArgb(255, 255, 255, 255)
                        : item.Item.OutlineColor;

                    using (var outlineBrush = new D2DSolidColorBrush(context, ToColor4(outlineColor)))
                    {
                        for (var i = 0; i < OutlineOffsetX.Length; i++)
                        {
                            var origin = new RawVector2(
                                padding + (OutlineOffsetX[i] * padding),
                                padding + (OutlineOffsetY[i] * padding));
                            context.DrawTextLayout(origin, item.TextLayout, outlineBrush, EnableColorFontOption);
                        }
                    }
                }

                using (var textBrush = new D2DSolidColorBrush(context, ToColor4(item.Item.TextColor)))
                {
                    context.DrawTextLayout(new RawVector2(padding, padding), item.TextLayout, textBrush, EnableColorFontOption);
                }

                context.EndDraw();
            }
            catch (Exception ex)
            {
                Logger.LogError(string.Format(
                    "[texture] 文字光栅化异常（{0}x{1}, padding={2:F1}）",
                    width,
                    height,
                    padding), ex);
                SafeDispose(bitmap);
                bitmap = null;
            }
            finally
            {
                try
                {
                    context.Target = previousTarget;
                }
                catch
                {
                    // 忽略恢复渲染目标失败。
                }
                finally
                {
                    // GetTarget returns an independently referenced COM object. Release it on
                    // the render thread instead of leaving it to the CLR finalizer thread.
                    SafeDispose(previousTarget);
                }
            }

            return bitmap;
        }

        private TextFormat GetOrCreateTextFormat(string fontFamily, float fontSize, bool isBold)
        {
            var key = fontFamily + "|" + fontSize.ToString("F1") + "|" + (isBold ? "B" : "N");

            TextFormat format;
            if (_textFormats.TryGetValue(key, out format))
            {
                return format;
            }

            if (_textFormats.Count > 256)
            {
                DisposeTextFormats();
            }

            format = new TextFormat(
                _dwriteFactory,
                fontFamily,
                isBold ? FontWeight.Bold : FontWeight.Normal,
                FontStyle.Normal,
                FontStretch.Normal,
                fontSize);

            format.WordWrapping = WordWrapping.NoWrap;
            _textFormats[key] = format;
            return format;
        }

        private void DisposeTextFormats()
        {
            foreach (var format in _textFormats.Values)
            {
                SafeDispose(format);
            }

            _textFormats.Clear();
        }

        #endregion

        #region 绘制

        private void DrawFrame(DirectXResourceManager resources)
        {
            var context = resources.Context;
            if (context == null)
            {
                return;
            }

            context.BeginDraw();
            context.Clear(new RawColor4(0f, 0f, 0f, 0f));

            D2DSolidColorBrush borderBrush = null;

            try
            {
                if (_debugMode)
                {
                    borderBrush = new D2DSolidColorBrush(context, new RawColor4(0f, 0.5f, 1f, 0.9f));
                }

                for (var i = 0; i < _layers.Length; i++)
                {
                    var layer = _layers[i];
                    if (!layer.IsEnabled)
                    {
                        continue;
                    }

                    var items = layer.Items;
                    for (var j = 0; j < items.Count; j++)
                    {
                        var item = items[j];
                        if (!item.IsFirstRenderTimeSet || item.Bitmap == null)
                        {
                            continue;
                        }

                        DrawItem(context, item, borderBrush);
                    }
                }

                if (_debugMode)
                {
                    DrawDebugOverlay(context);
                }
            }
            finally
            {
                SafeDispose(borderBrush);
            }

            var result = default(SharpDX.Result);
            try
            {
                context.EndDraw();
            }
            catch (SharpDXException ex)
            {
                result = ex.ResultCode;
                Logger.LogError("[draw] EndDraw 失败", ex);
            }

            if (result.Failure)
            {
                resources.CheckDeviceState();
                return;
            }

            _dirty = false;
            if (_activeCount == 0)
            {
                _needsClear = false;
            }

            if (!resources.Present())
            {
                resources.CheckDeviceState();
            }
        }

        private void DrawItem(D2DDeviceContext context, RenderItem item, D2DSolidColorBrush borderBrush)
        {
            var offset = item.BitmapOffset;
            var left = item.X - offset;
            var top = item.Y - offset;

            switch (item.Item.Mode)
            {
                case DanmakuMode.Bottom:
                    var bottomBase = _configState.NoOverlapSubtitle
                        ? Math.Max(_canvasHeight - 100f, _canvasHeight * 0.8f)
                        : _canvasHeight;
                    top = Math.Max(bottomBase - item.Height - item.StartY, 0f) - item.Item.MarginBottom - offset;
                    break;
            }

            var right = left + item.Width + (offset * 2f);
            var bottom = top + item.Height + (offset * 2f);
            var rect = new RawRectangleF(left, top, right, bottom);

            var opacity = item.OpacityOverride < 0f ? _configState.TextOpacity : item.OpacityOverride;
            if (opacity <= 0f)
            {
                return;
            }

            context.DrawBitmap(item.Bitmap, rect, Math.Min(1f, opacity), D2DBitmapInterpolationMode.Linear);

            if (borderBrush != null && item.Item.HasBorder)
            {
                context.DrawRectangle(rect, borderBrush, 1.5f);
            }
        }

        private void DrawDebugOverlay(D2DDeviceContext context)
        {
            if (_debugOverlay == null)
            {
                _debugOverlay = new DebugOverlay(_dwriteFactory);
            }

            _debugOverlay.Render(
                context,
                _canvasWidth,
                _canvasHeight,
                _scale,
                _activeCount,
                _frameRate,
                _totalTime,
                _textureCache.Count);
        }

        #endregion

        #region 工具

        private void UpdateFrameRate(TimeSpan elapsed)
        {
            var seconds = elapsed.TotalSeconds;
            if (seconds <= 0.0001)
            {
                return;
            }

            var instant = 1.0 / seconds;
            _frameRate = (_frameRate * 0.9) + (instant * 0.1);
        }

        private float ReadPanelScale()
        {
            try
            {
                var scale = (float)_panel.CompositionScaleY;
                if (IsValidLength(scale) && scale > 0.1f)
                {
                    return scale;
                }
            }
            catch
            {
                // 面板可能还没挂到可视化树上。
            }

            return 1f;
        }

        private static float ReadPanelLength(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0)
            {
                return 0f;
            }

            return (float)value;
        }

        private static bool IsValidLength(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static uint PackRgb(Windows.UI.Color color)
        {
            return (uint)((color.R << 16) | (color.G << 8) | color.B);
        }

        private static RawColor4 ToColor4(Windows.UI.Color color)
        {
            return new RawColor4(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);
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
                // 设备丢失时释放可能失败，忽略。
            }
        }

        #endregion
    }
}
