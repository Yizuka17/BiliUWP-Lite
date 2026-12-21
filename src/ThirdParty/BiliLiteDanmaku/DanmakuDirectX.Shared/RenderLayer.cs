// 派生自 Richasy/danmaku-kernel（MIT，Copyright (c) Richasy）：
//   src/Danmaku.Core/Models/RenderLayer.cs、Models/DanmakuDirectXRenderItem.cs —— 结构与算法沿用上游，命名与线程模型按本仓库调整。
using System;
using SharpDX.Direct2D1;
using SharpDX.DirectWrite;
using DWriteTextLayout = SharpDX.DirectWrite.TextLayout;

namespace DanmakuDirectX
{
    /// <summary>
    /// 一条正在屏上（或即将上屏）的弹幕的渲染状态。
    /// 由对象池复用，字段全部可变。
    /// </summary>
    internal sealed class RenderItem
    {
        /// <summary>原始数据。</summary>
        public DanmakuItem Item;

        /// <summary>槽位占用 / 释放用的标识（取文本哈希）。</summary>
        public uint Id;

        /// <summary>实际字号（已乘 DPI 缩放与全局字号系数）。</summary>
        public float FontSize;

        /// <summary>文本排版对象，随弹幕生命周期存在。</summary>
        public DWriteTextLayout TextLayout;

        /// <summary>文本宽度（物理像素，不含描边留白）。</summary>
        public float Width;

        /// <summary>文本高度（物理像素，不含描边留白）。</summary>
        public float Height;

        /// <summary>当前左上角 X。</summary>
        public float X;

        /// <summary>当前左上角 Y。</summary>
        public float Y;

        /// <summary>起始 X。</summary>
        public float StartX;

        /// <summary>起始 Y。</summary>
        public float StartY;

        /// <summary>结束 X（高级弹幕）。</summary>
        public float EndX;

        /// <summary>结束 Y（高级弹幕）。</summary>
        public float EndY;

        /// <summary>X 方向平移速度（像素 / 毫秒，高级弹幕）。</summary>
        public float TranslationSpeedX;

        /// <summary>Y 方向平移速度（像素 / 毫秒，高级弹幕）。</summary>
        public float TranslationSpeedY;

        /// <summary>首次上屏时间（相对引擎时钟）。</summary>
        public TimeSpan FirstRenderTime;

        /// <summary>是否已经记录首次上屏时间。</summary>
        public volatile bool IsFirstRenderTimeSet;

        /// <summary>是否需要释放 Y 槽位。</summary>
        public volatile bool NeedToReleaseYSlot;

        /// <summary>透明度覆盖（&lt;0 表示使用全局配置）。</summary>
        public float OpacityOverride = -1f;

        /// <summary>当前使用的纹理键。</summary>
        public TextureKey Key;

        /// <summary>是否已经持有纹理引用。</summary>
        public bool HasTexture;

        /// <summary>已光栅化好的位图（由纹理缓存持有生命周期）。</summary>
        public Bitmap1 Bitmap;

        /// <summary>位图相对文本左上角的偏移（描边留白，非负）。</summary>
        public float BitmapOffset;

        /// <summary>
        /// 重置为可复用状态。
        /// </summary>
        public void Reset()
        {
            if (TextLayout != null)
            {
                try
                {
                    TextLayout.Dispose();
                }
                catch
                {
                    // 忽略释放异常。
                }

                TextLayout = null;
            }

            Item = null;
            Bitmap = null;
            Key = default(TextureKey);
            HasTexture = false;
            Id = 0;
            FontSize = 0f;
            Width = 0f;
            Height = 0f;
            X = 0f;
            Y = 0f;
            StartX = 0f;
            StartY = 0f;
            EndX = 0f;
            EndY = 0f;
            TranslationSpeedX = 0f;
            TranslationSpeedY = 0f;
            FirstRenderTime = TimeSpan.Zero;
            IsFirstRenderTimeSet = false;
            NeedToReleaseYSlot = false;
            OpacityOverride = -1f;
            BitmapOffset = 0f;
        }
    }

    /// <summary>
    /// 一个渲染图层：独立的弹幕列表 + 独立的 Y 槽位分配。
    /// 只在渲染线程上读写，因此不需要加锁。
    /// </summary>
    internal sealed class RenderLayer
    {
        private readonly uint _layerId;

        public RenderLayer(uint layerId)
        {
            _layerId = layerId;
            YSlotManager = new DanmakuYSlotManager(0);
            Items = new System.Collections.Generic.List<RenderItem>(64);
        }

        public System.Collections.Generic.List<RenderItem> Items { get; private set; }

        public DanmakuYSlotManager YSlotManager { get; private set; }

        public bool IsEnabled { get; set; } = true;

        public int Count
        {
            get { return Items.Count; }
        }

        /// <summary>
        /// 按画布高度与滚动区域比例调整槽位数量。
        /// </summary>
        public void UpdateSlotLength(uint canvasHeight, float rollingAreaRatio)
        {
            if (canvasHeight == 0)
            {
                return;
            }

            if (_layerId == DanmakuDefaultLayerDef.RollingLayerId || _layerId == DanmakuDefaultLayerDef.ReverseRollingLayerId)
            {
                YSlotManager.UpdateLength((uint)Math.Floor(canvasHeight * rollingAreaRatio));
            }
            else if (_layerId == DanmakuDefaultLayerDef.TopLayerId)
            {
                YSlotManager.UpdateLength((uint)Math.Floor(canvasHeight * Math.Min(rollingAreaRatio, 0.75f)));
            }
            else if (_layerId == DanmakuDefaultLayerDef.BottomLayerId)
            {
                YSlotManager.UpdateLength(canvasHeight / 2);
            }
            else
            {
                YSlotManager.UpdateLength(canvasHeight);
            }
        }

        /// <summary>
        /// 清空列表，把每条弹幕的纹理引用归还给缓存。
        /// </summary>
        public void Clear(TextureCache textures, System.Collections.Generic.Stack<RenderItem> pool)
        {
            for (var i = 0; i < Items.Count; i++)
            {
                var item = Items[i];
                if (item.HasTexture && textures != null)
                {
                    textures.Release(item.Key);
                }

                item.Reset();
                if (pool != null)
                {
                    pool.Push(item);
                }
            }

            Items.Clear();
            YSlotManager.Clear();
        }
    }
}
