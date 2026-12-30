using System;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Windows.Graphics.Display;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using AutoMapper;
using BiliLite.Models.Common;
using BiliLite.Models.Common.Danmaku;
using BiliLite.Services.Interfaces;
using BiliLite.ViewModels.Video;
using NSDanmaku.Controls;
using NSDanmaku.Model;

namespace BiliLite.Services
{
    public class NsDanmakuController : IDanmakuController
    {
        private readonly IMapper m_mapper;
        private string m_fontFamily = "Microsoft YaHei UI";
        private int m_fontWeight = 400;
        private int m_renderStyle = 2;
        private Danmaku m_danmakuControl;
        private bool m_paused;
        private int m_powerSavingFrameRate = SettingConstants.VideoDanmaku.DEFAULT_POWER_SAVING_FRAME_RATE;
        private int m_motionBlurFrameRate;
        private int m_motionBlurStrength;
        private int m_renderBatchVersion;
        private IDictionary<int, List<NSDanmaku.Model.DanmakuModel>> m_danmakuPool;

        public NsDanmakuController(IMapper mapper)
        {
            m_mapper = mapper;
            DanmakuViewModel = new DanmakuViewModel()
            {
                ShowAreaControl = true,
                ShowBoldControl = true,
                ShowBoldStyleControl = true,
                IsHide = false,
            };
        }

        public override void Init(FrameworkElement danmakuElement)
        {
            m_danmakuControl = danmakuElement as Danmaku;
            m_motionBlurStrength = (int)SettingService.GetValue<double>(
                SettingConstants.VideoDanmaku.MOTION_BLUR, SettingConstants.VideoDanmaku.DEFAULT_MOTION_BLUR);
            m_danmakuControl.ItemFactory = model => DrawDanmakuItem(new Grid { Tag = model }, model);
            m_danmakuControl.DanmakuStyle = (DanmakuBorderStyle)1;
            RefreshPowerMode();
        }

        public override void Clear()
        {
            m_renderBatchVersion++;
            m_danmakuControl.ClearAll();
        }

        public override void Hide()
        {
            base.Hide();
            Pause();
            Clear();
            m_danmakuControl.Visibility = Visibility.Collapsed;
        }

        public override void Show()
        {
            base.Show();
            m_danmakuControl.Visibility = Visibility.Visible;
        }

        public override void HideTop()
        {
            m_danmakuControl.HideDanmaku(DanmakuLocation.Top);
        }

        public override void HideBottom()
        {
            m_danmakuControl.HideDanmaku(DanmakuLocation.Bottom);
        }

        public override void HideScroll()
        {
            m_danmakuControl.HideDanmaku(DanmakuLocation.Scroll);
        }

        public override void ShowTop()
        {
            m_danmakuControl.ShowDanmaku(DanmakuLocation.Top);
        }

        public override void ShowBottom()
        {
            m_danmakuControl.ShowDanmaku(DanmakuLocation.Bottom);
        }

        public override void ShowScroll()
        {
            m_danmakuControl.ShowDanmaku(DanmakuLocation.Scroll);
        }

        public override void SetFont(string fontName)
        {
            var family = FontCatalog.ResolveDanmaku(fontName);
            if (family == m_fontFamily && m_danmakuControl.DanmakuFontFamily == family) return;
            m_fontFamily = family;
            m_danmakuControl.DanmakuFontFamily = family;
            m_danmakuControl.FontFamily = new FontFamily(family);
            RepaintVisibleDanmaku();
        }

        public override void SetFontWeight(int weight)
        {
            if (m_fontWeight == weight) return;
            m_fontWeight = weight;
            m_danmakuControl.FontWeight = new Windows.UI.Text.FontWeight { Weight = (ushort)weight };
            m_danmakuControl.DanmakuBold = weight >= 600;
            RepaintVisibleDanmaku();
        }

        public override void SetFontZoom(double fontZoom)
        {
            base.SetFontZoom(fontZoom);
            m_danmakuControl.DanmakuSizeZoom = fontZoom;
            RepaintVisibleDanmaku();
        }

        public override void SetArea(double area)
        {
            base.SetArea(area);
            m_danmakuControl.DanmakuArea = area;
        }

        public override void SetSpeed(int speed)
        {
            base.SetSpeed(speed);
            ApplyDanmakuDuration();
        }

        public override void SetPlaybackRate(double rate)
        {
            base.SetPlaybackRate(rate);
            ApplyDanmakuDuration();
        }

        private void ApplyDanmakuDuration()
        {
            if (m_danmakuControl == null) return;
            var seconds = 10d / (DanmakuViewModel.SpeedMultiplier * PlaybackRate);
            if (m_danmakuControl.DanmakuDuration == seconds) return;
            m_danmakuControl.DanmakuDuration = seconds;
            if (m_motionBlurFrameRate > 0 && m_motionBlurStrength > 0)
                RepaintVisibleDanmaku(scrollingOnly: true);
        }

        public override void SetTopMargin(double topMargin)
        {
            base.SetTopMargin(topMargin);
            m_danmakuControl.Margin = new Thickness(0, topMargin, 0, 0);
        }

        public override void SetOpacity(double opacity)
        {
            base.SetOpacity(opacity);
            m_danmakuControl.Opacity = opacity;
        }

        public override void SetBold(bool bold)
        {
            base.SetBold(bold);
            SetFontWeight(bold ? 700 : 400);
        }

        public override void SetBolderStyle(int bolderStyle)
        {
            base.SetBolderStyle(bolderStyle);
            m_renderStyle = bolderStyle;
            m_danmakuControl.DanmakuStyle = (DanmakuBorderStyle)1;
            RepaintVisibleDanmaku();
        }

        public override void LoadDanmakuPool(IDictionary<int, List<NSDanmaku.Model.DanmakuModel>> danmakuPool)
        {
            m_danmakuPool = danmakuPool;
        }

        public override async void Load(IEnumerable danmakuList)
        {
            var realDanmakuList = (danmakuList as IEnumerable<DanmakuModel>).ToList();
            await RenderBatch(realDanmakuList, false);
        }

        public override async void Add(BiliDanmakuItem danmakuItem,bool owner)
        {
            var realDanmakuItem = m_mapper.Map<DanmakuModel>(danmakuItem);
            await RenderBatch(new[] { realDanmakuItem }, owner);
        }

        public override void AddLiveDanmaku(string text, bool owner, Color color)
        {
            Add(new BiliDanmakuItem { Text = text, Color = color, Size = 25 }, owner);
        }

        // Retain NSDanmaku scheduling, collision detection and animations. Render each glyph surface
        // with one Win2D measurement/drawing path so XAML font metrics cannot crop the ink bitmap.
        private async Task RenderBatch(IEnumerable<DanmakuModel> models, bool own)
        {
            try
            {
                var version = m_renderBatchVersion;
                foreach (var model in models)
                {
                    if (DanmakuViewModel.IsHide || version != m_renderBatchVersion) return;
                    await m_danmakuControl.AddDanmu(model, own);
                }
            }
            catch (Exception ex) { GlobalLogger.FromCurrentType().Warn("弹幕绘制失败", ex); }
        }

        private void RepaintVisibleDanmaku(bool scrollingOnly = false)
        {
            if (DanmakuViewModel.IsHide) return;
            void Visit(DependencyObject node)
            {
                if (node is Grid item && item.Tag is DanmakuModel model)
                {
                    if (model.location != DanmakuLocation.Position && !string.IsNullOrEmpty(model.text)
                        && (!scrollingOnly || model.location == DanmakuLocation.Scroll))
                        DrawDanmakuItem(item, model);
                    return;
                }
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Visit(VisualTreeHelper.GetChild(node, i));
            }
            if (m_danmakuControl != null) Visit(m_danmakuControl);
        }

        public void SetMotionBlurStrength(int value)
        {
            if (m_motionBlurStrength == value) return;
            m_motionBlurStrength = value;
            if (m_motionBlurFrameRate > 0) RepaintVisibleDanmaku(scrollingOnly: true);
        }

        private float GetMotionBlurAmount(double travel, double duration, int frameRate, float fontSize)
        {
            if (frameRate <= 0 || duration <= 0) return 0;
            // 按每帧位移调整，满档时也不超过 1.6 DIP 和字号的 6%。
            var maximum = Math.Min(1.6, fontSize * 0.06);
            return (float)(Math.Min(travel / duration / frameRate * 0.25, maximum) * m_motionBlurStrength / 100);
        }

        private Grid DrawDanmakuItem(Grid item, DanmakuModel model)
        {
            try
            {
                var device = CanvasDevice.GetSharedDevice();
                var dpi = DisplayInformation.GetForCurrentView().LogicalDpi;
                dpi = Math.Min(dpi, 96f * DanmakuPowerMode.MaximumScale(DanmakuViewModel.Fullscreen));
                using var format = new CanvasTextFormat {
                    FontFamily = m_fontFamily, FontSize = (float)(model.size * m_danmakuControl.DanmakuSizeZoom),
                    FontWeight = new Windows.UI.Text.FontWeight { Weight = (ushort)m_fontWeight },
                    WordWrapping = CanvasWordWrapping.NoWrap, HorizontalAlignment = CanvasHorizontalAlignment.Left,
                    VerticalAlignment = CanvasVerticalAlignment.Top
                };
                using var layout = new CanvasTextLayout(device, model.text, format, 0, 0);
                var ink = layout.DrawBounds;
                // 调节模糊和暂停时保持图面尺寸相同，防止动画终点漂移。
                float padding = model.location == DanmakuLocation.Scroll ? 7 : 4;
                var width = (float)Math.Max(1, Math.Ceiling(ink.Width + padding * 2));
                var height = (float)Math.Max(1, Math.Ceiling(ink.Height + 8));
                // 新条目测宽后可能仍会追尾。返回空项让调度器跳过，只有绘制错误才回退到默认控件。
                if (model.location == DanmakuLocation.Scroll && item.Children.Count == 0 &&
                    !m_danmakuControl.CanPlaceRollingItem(width)) return item;
                void DrawText(CanvasDrawingSession drawing)
                {
                    var x = padding - (float)ink.X; var y = 4 - (float)ink.Y;
                    var border = (model.color.R * 299 + model.color.G * 587 + model.color.B * 114) / 1000 > 70 ? Colors.Black : Colors.White;
                    // Draw glyph runs through DirectWrite. Converting complex custom-font glyphs
                    // into filled paths can produce broken tessellation on some GPUs.
                    if (m_renderStyle == 0) drawing.DrawTextLayout(layout, x + 1, y + 1, border);
                    if (m_renderStyle == 2) drawing.DrawTextLayout(layout, x + 2, y + 2, Color.FromArgb(180, border.R, border.G, border.B));
                    if (m_renderStyle == 3)
                        for (int dx = -1; dx <= 1; dx++)
                            for (int dy = -1; dy <= 1; dy++)
                                if (dx != 0 || dy != 0) drawing.DrawTextLayout(layout, x + dx, y + dy, border);
                    drawing.DrawTextLayout(layout, x, y, model.color);
                }
                var source = new CanvasImageSource(device, width, height, dpi);
                var blur = model.location == DanmakuLocation.Scroll
                    ? GetMotionBlurAmount(m_danmakuControl.ActualWidth + width, m_danmakuControl.DanmakuDuration,
                        m_motionBlurFrameRate, format.FontSize)
                    : 0;
                using (var drawing = source.CreateDrawingSession(Colors.Transparent))
                {
                    if (blur > 0)
                    {
                        // 生成弹幕图面时只做一次水平模糊，逐帧更新只移动图面。
                        using var text = new CanvasCommandList(device);
                        using (var commands = text.CreateDrawingSession()) DrawText(commands);
                        using var effect = new DirectionalBlurEffect { Source = text, Angle = 0, BlurAmount = blur };
                        drawing.DrawImage(effect);
                    }
                    else DrawText(drawing);
                }
                var image = new Image { Source = source, Width = width, Height = height, Stretch = Stretch.Fill };
                item.Children.Clear(); item.Children.Add(image);
                item.Width = width; item.Height = height;
                return item;
            }
            catch (Exception ex)
            {
                GlobalLogger.FromCurrentType().Warn("弹幕绘制失败", ex);
                return null;
            }
        }

        public override void Pause()
        {
            m_paused = true;
            m_danmakuControl?.PauseDanmaku();
            SetMotionBlurFrameRate(0);
        }

        public override void Resume()
        {
            if (DanmakuViewModel.IsHide) return;
            m_paused = false;
            RefreshPowerMode();
            m_danmakuControl?.ResumeDanmaku();
        }

        public void SetPowerSavingFrameRate(int value)
        {
            if (m_powerSavingFrameRate == value) return;
            m_powerSavingFrameRate = value;
            RefreshPowerMode();
        }

        public override void RefreshPowerMode()
        {
            if (DanmakuViewModel.IsHide || m_danmakuControl == null) return;
            var frameRate = DanmakuPowerMode.IsSavingPower ? m_powerSavingFrameRate : 60;
            m_danmakuControl.SetFrameRateLimit(frameRate);
            SetMotionBlurFrameRate(m_paused || frameRate >= 60 ? 0 : frameRate);
        }

        private void SetMotionBlurFrameRate(int frameRate)
        {
            if (m_motionBlurFrameRate == frameRate) return;
            m_motionBlurFrameRate = frameRate;
            if (m_motionBlurStrength > 0) RepaintVisibleDanmaku(scrollingOnly: true);
        }

        public override void Dispose()
        {
            Pause();
            m_renderBatchVersion++;
            m_danmakuControl?.ClearAll();
            if (m_danmakuControl != null) m_danmakuControl.ItemFactory = null;
            m_danmakuPool = null;
        }

        public override void UpdateSize(double width, double height)
        {
            var rectangle = new RectangleGeometry();
            rectangle.Rect = new Rect(0, 0, width, height);
            m_danmakuControl.Clip = rectangle;
        }

        public override List<DanmakuSimpleItem> FindDanmakus(int? progress = null)
        {
            if (m_danmakuPool == null) return new List<DanmakuSimpleItem>();
            var query = m_danmakuPool.AsEnumerable();
            if (progress != null)
            {
                query = query.Where(x => x.Key > progress - 10 && x.Key < progress + 10);
            }

            return m_mapper.Map<List<DanmakuSimpleItem>>(
                query
                    .SelectMany(x => x.Value)
                    .OrderBy(x => x.time));
        }
    }
}
