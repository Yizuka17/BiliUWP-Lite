using System;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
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
            m_danmakuControl.ItemFactory = model =>
            {
                var item = new Grid { Tag = model };
                DrawDanmakuItem(item, model);
                return item.Children.Count == 0 ? null : item;
            };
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
            if (m_danmakuControl != null)
                m_danmakuControl.DanmakuDuration = Math.Max(1, (int)Math.Round(DanmakuViewModel.Speed / PlaybackRate));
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

        private void RepaintVisibleDanmaku()
        {
            if (DanmakuViewModel.IsHide) return;
            void Visit(DependencyObject node)
            {
                if (node is Grid item && item.Tag is DanmakuModel model)
                {
                    if (model.location != DanmakuLocation.Position && !string.IsNullOrEmpty(model.text))
                        DrawDanmakuItem(item, model);
                    return;
                }
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Visit(VisualTreeHelper.GetChild(node, i));
            }
            if (m_danmakuControl != null) Visit(m_danmakuControl);
        }

        private void DrawDanmakuItem(Grid item, DanmakuModel model)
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
                const float padding = 4;
                var width = (float)Math.Max(1, Math.Ceiling(ink.Width + padding * 2));
                var height = (float)Math.Max(1, Math.Ceiling(ink.Height + padding * 2));
                var source = new CanvasImageSource(device, width, height, dpi);
                using (var drawing = source.CreateDrawingSession(Colors.Transparent))
                {
                    var x = padding - (float)ink.X; var y = padding - (float)ink.Y;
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
                var image = new Image { Source = source, Width = width, Height = height, Stretch = Stretch.Fill };
                item.Children.Clear(); item.Children.Add(image);
                item.Width = width; item.Height = height;
            }
            catch (Exception ex) { GlobalLogger.FromCurrentType().Warn("弹幕绘制失败", ex); }
        }

        public override void Pause()
        {
            m_danmakuControl?.PauseDanmaku();
        }

        public override void Resume()
        {
            if (DanmakuViewModel.IsHide) return;
            RefreshPowerMode();
            m_danmakuControl?.ResumeDanmaku();
        }

        public override void RefreshPowerMode()
        {
            if (!DanmakuViewModel.IsHide) m_danmakuControl?.SetFrameRateLimit(DanmakuPowerMode.FrameRate);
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
