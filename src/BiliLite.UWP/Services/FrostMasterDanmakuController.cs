using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Windows.Graphics.Display;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using BiliLite.DanmakuFrost;
using AutoMapper;
using BiliLite.Models.Common;
using BiliLite.Models.Common.Danmaku;
using BiliLite.Services.Interfaces;
using BiliLite.ViewModels.Video;
using Microsoft.Graphics.Canvas.UI.Xaml;

namespace BiliLite.Services
{
    public class FrostMasterDanmakuController : IDanmakuController
    {
        private readonly IMapper m_mapper;
        private CanvasAnimatedControl m_danmakuCanvas;
        private DanmakuFrostMaster m_danmakuMaster;
        private List<DanmakuItem> m_danmakuItems = new List<DanmakuItem>();

        public FrostMasterDanmakuController(IMapper mapper)
        {
            m_mapper = mapper;
            DanmakuViewModel = new DanmakuViewModel()
            {
                ShowAreaControl = true,
                ShowBoldControl = true,
                ShowBoldStyleControl = false,
                IsHide = false,
            };
        }

        public bool IsShow => DanmakuViewModel.IsHide;

        public override void Init(FrameworkElement danmakuElement)
        {
            m_danmakuCanvas = danmakuElement as CanvasAnimatedControl;
            m_danmakuMaster = new DanmakuFrostMaster(m_danmakuCanvas);
            m_danmakuMaster.SetAutoControlDensity(true);
            m_danmakuMaster.SetRollingDensity(-1);
            m_danmakuMaster.SetIsTextBold(true);
            m_danmakuMaster.SetBorderColor(Colors.Blue);
            if (SettingService.GetValue(SettingConstants.VideoDanmaku.DANMAKU_DEBUG_MODE, false))
            {
                m_danmakuMaster.DebugMode = true;
            }
        }

        public override void Clear()
        {
            m_danmakuItems.Clear();
            m_danmakuMaster.Clear();
            m_danmakuMaster.ClearScreen();
        }

        public override void Hide()
        {
            base.Hide();
            m_danmakuMaster.Pause();
            m_danmakuMaster.ClearScreen();
            m_danmakuCanvas.Visibility = Visibility.Collapsed;
        }

        public override void Show()
        {
            base.Show();
            m_danmakuCanvas.Visibility = Visibility.Visible;
        }

        public override void Dispose()
        {
            m_danmakuMaster?.Close();
            m_danmakuItems.Clear();
        }

        public override void HideTop()
        {
            m_danmakuMaster.SetLayerRenderState(DanmakuDefaultLayerDef.TopLayerId, false);
        }

        public override void HideBottom()
        {
            m_danmakuMaster.SetLayerRenderState(DanmakuDefaultLayerDef.BottomLayerId, false);
        }

        public override void HideScroll()
        {
            m_danmakuMaster.SetLayerRenderState(DanmakuDefaultLayerDef.RollingLayerId, false);
            m_danmakuMaster.SetLayerRenderState(DanmakuDefaultLayerDef.ReverseRollingLayerId, false);
        }

        public override void ShowTop()
        {
            m_danmakuMaster.SetLayerRenderState(DanmakuDefaultLayerDef.TopLayerId, true);
        }

        public override void ShowBottom()
        {
            m_danmakuMaster.SetLayerRenderState(DanmakuDefaultLayerDef.BottomLayerId, true);
        }

        public override void ShowScroll()
        {
            m_danmakuMaster.SetLayerRenderState(DanmakuDefaultLayerDef.RollingLayerId, true);
            m_danmakuMaster.SetLayerRenderState(DanmakuDefaultLayerDef.ReverseRollingLayerId, true);
        }

        public override void SetFontWeight(int weight) => m_danmakuMaster?.SetFontWeight(weight);

        public override void SetFont(string fontName)
        {
            m_danmakuMaster?.SetFontFamilyName(FontCatalog.ResolveDanmaku(fontName));
        }

        public override void SetFontZoom(double fontZoom)
        {
            base.SetFontZoom(fontZoom);
            m_danmakuMaster.SetFontScale(fontZoom);
        }

        public override void SetSpeed(int speed)
        {
            base.SetSpeed(speed);
            m_danmakuMaster.SetRollingSpeedMultiplier(DanmakuViewModel.SpeedMultiplier);
        }

        public override void SetTopMargin(double topMargin)
        {
            base.SetTopMargin(topMargin);
            m_danmakuCanvas.Margin = new Thickness(0, topMargin, 0, 0);
        }

        public override void SetOpacity(double opacity)
        {
            base.SetOpacity(opacity);
            m_danmakuMaster.SetOpacity(opacity);
        }

        public override void SetBold(bool bold)
        {
            base.SetBold(bold);
            m_danmakuMaster.SetIsTextBold(bold);
        }

        public override void SetArea(double area)
        {
            base.SetArea(area);
            m_danmakuMaster.SetRollingAreaRatio((int)(area*10));
        }

        public override void Load(IEnumerable danmakuList)
        {
            var realDanmakuList = (danmakuList as List<DanmakuItem>).ToList();
            m_danmakuItems = realDanmakuList;
            m_danmakuMaster.SetDanmakuList(realDanmakuList);
        }

        public override void Add(BiliDanmakuItem danmakuItem, bool owner)
        {
            if (DanmakuViewModel.IsHide) return;
            var realDanmakuItem = m_mapper.Map<DanmakuItem>(danmakuItem);
            if (owner) realDanmakuItem.HasBorder = true;
            m_danmakuMaster.AddRealtimeDanmaku(realDanmakuItem, false);
        }

        public override void AddLiveDanmaku(string text, bool owner, Color color)
        {
            Add(new BiliDanmakuItem()
            {
                Color = color,
                Text = text,
                Size = 25,
            }, owner);
        }

        public override void Pause()
        {
            m_danmakuMaster.Pause();
        }

        public override void Resume()
        {
            if (DanmakuViewModel.IsHide) return;
            RefreshPowerMode();
            m_danmakuMaster.Resume();
        }

        public override void RefreshPowerMode()
        {
            if (DanmakuViewModel.IsHide || m_danmakuCanvas == null) return;
            var scale = DisplayInformation.GetForCurrentView().LogicalDpi / 96f;
            var dpiScale = Math.Min(1f, DanmakuPowerMode.MaximumScale(DanmakuViewModel.Fullscreen) / scale);
            if (m_danmakuCanvas.DpiScale != dpiScale) m_danmakuCanvas.DpiScale = dpiScale;
            var target = TimeSpan.FromSeconds(1d / DanmakuPowerMode.FrameRate);
            if (m_danmakuCanvas.TargetElapsedTime != target) m_danmakuCanvas.TargetElapsedTime = target;
            if (!m_danmakuCanvas.IsFixedTimeStep) m_danmakuCanvas.IsFixedTimeStep = true;
        }

        public override void SetPlaybackRate(double rate)
        {
            base.SetPlaybackRate(rate);
            m_danmakuMaster?.SetPlaybackRate(PlaybackRate);
        }

        public override void Seek(double position)
        {
            base.UpdateTime(position);
            m_danmakuMaster.Seek((uint)(position * 1000));
        }

        public override void UpdateTime(double position)
        {
            base.UpdateTime(position);
            m_danmakuMaster.UpdateTime((uint)(position * 1000));
        }

        public override void UpdateSize(double width, double height)
        {
            base.UpdateSize(width, height);
            m_danmakuCanvas.Height = height - 1;
            m_danmakuCanvas.Width = width;
        }

        public override List<DanmakuSimpleItem> FindDanmakus(int? progress = null)
        {
            var query = m_danmakuItems.AsEnumerable();
            if (progress != null)
            {
                query = query.Where(x => x.StartMs / 1000 > progress - 10 && x.StartMs / 1000 < progress + 10);
            }

            return m_mapper.Map<List<DanmakuSimpleItem>>(query);
        }
    }
}
