// 对应 Richasy/danmaku-kernel 的 src/Danmaku.Core/DebugRenderer.cs（MIT，Copyright (c) Richasy）：
// 职责相同；图形栈（SharpDX）、线程模型与对外契约由本仓库重写。
using System;
using System.Globalization;
using SharpDX;
using SharpDX.Mathematics.Interop;
using D2DDeviceContext = SharpDX.Direct2D1.DeviceContext;
using D2DSolidColorBrush = SharpDX.Direct2D1.SolidColorBrush;
using DWriteFactory = SharpDX.DirectWrite.Factory;
using DWriteTextFormat = SharpDX.DirectWrite.TextFormat;

namespace DanmakuDirectX
{
    /// <summary>
    /// 简易性能面板：黑色半透明背景 + 若干行文本。
    /// 只在渲染线程使用，资源随缩放变化重建。
    /// </summary>
    internal sealed class DebugOverlay : IDisposable
    {
        private readonly DWriteFactory _factory;
        private DWriteTextFormat _textFormat;
        private float _formatScale = -1f;
        private bool _disposed;

        public DebugOverlay(DWriteFactory factory)
        {
            _factory = factory;
        }

        public void Render(D2DDeviceContext context, float canvasWidth, float canvasHeight, float scale, int danmakuCount, double frameRate, TimeSpan uptime, int textureCount)
        {
            if (_disposed || context == null)
            {
                return;
            }

            EnsureTextFormat(scale);

            var lines = new[]
            {
                "DanmakuDirectX",
                "画布: " + ((int)canvasWidth).ToString(CultureInfo.InvariantCulture) + " x " + ((int)canvasHeight).ToString(CultureInfo.InvariantCulture),
                "缩放: " + scale.ToString("F2", CultureInfo.InvariantCulture),
                "弹幕: " + danmakuCount.ToString(CultureInfo.InvariantCulture),
                "纹理: " + textureCount.ToString(CultureInfo.InvariantCulture),
                "帧率: " + frameRate.ToString("F1", CultureInfo.InvariantCulture) + " FPS",
                "时长: " + uptime.ToString(@"mm\:ss", CultureInfo.InvariantCulture),
            };

            var padding = 8f * scale;
            var lineHeight = 18f * scale;
            var panelWidth = 190f * scale;
            var panelHeight = (lines.Length * lineHeight) + (padding * 2f);

            using (var background = new D2DSolidColorBrush(context, new RawColor4(0f, 0f, 0f, 0.6f)))
            using (var foreground = new D2DSolidColorBrush(context, new RawColor4(1f, 1f, 1f, 0.95f)))
            {
                context.FillRectangle(new RawRectangleF(padding, padding, padding + panelWidth, padding + panelHeight), background);

                var y = padding * 1.5f;
                var textWidth = panelWidth - (padding * 2f);
                for (var i = 0; i < lines.Length; i++)
                {
                    context.DrawText(
                        lines[i],
                        _textFormat,
                        new RawRectangleF(padding * 1.5f, y, padding * 1.5f + textWidth, y + lineHeight),
                        foreground);

                    y += lineHeight;
                }
            }
        }

        private void EnsureTextFormat(float scale)
        {
            if (_textFormat != null && Math.Abs(_formatScale - scale) < 0.01f)
            {
                return;
            }

            SafeDispose(_textFormat);

            _textFormat = new DWriteTextFormat(
                _factory,
                "Consolas",
                SharpDX.DirectWrite.FontWeight.Bold,
                SharpDX.DirectWrite.FontStyle.Normal,
                SharpDX.DirectWrite.FontStretch.Normal,
                12f * scale);

            _formatScale = scale;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            SafeDispose(_textFormat);
            _textFormat = null;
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
                // 忽略释放异常。
            }
        }
    }
}
