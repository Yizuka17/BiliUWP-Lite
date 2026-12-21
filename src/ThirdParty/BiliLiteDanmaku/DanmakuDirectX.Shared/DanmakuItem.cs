// 派生自 Richasy/danmaku-kernel（MIT，Copyright (c) Richasy）：
//   src/Danmaku.Share/Models/DanmakuItem.cs —— 结构与算法沿用上游，命名与线程模型按本仓库调整。
using System;
using Windows.UI;

namespace DanmakuDirectX
{
    /// <summary>
    /// 弹幕数据项。字段与 B 站协议一一对应，可直接由 XML/JSON 解析结果填充。
    /// </summary>
    public class DanmakuItem
    {
        /// <summary>
        /// 默认基础字号（逻辑像素）。
        /// </summary>
        public static readonly float DefaultBaseFontSize = 22f;

        /// <summary>唯一标识，用于排序相同开始时间的弹幕。</summary>
        public string Id;

        /// <summary>开始显示的时间（毫秒）。</summary>
        public uint StartMs;

        /// <summary>是否绘制边框（调试用）。</summary>
        public bool HasBorder;

        /// <summary>是否描边。</summary>
        public bool HasOutline = true;

        /// <summary>是否允许自动密度控制丢弃。</summary>
        public bool AllowDensityControl = true;

        /// <summary>是否为实时弹幕（不参与时间轴调度）。</summary>
        public bool IsRealtime;

        /// <summary>基础字号，&lt;= 0 时用 <see cref="DefaultBaseFontSize"/>。</summary>
        public float BaseFontSize;

        /// <summary>描边宽度（逻辑像素）。</summary>
        public float OutlineSize = 2f;

        /// <summary>字体名，空则用全局配置。</summary>
        public string FontFamilyName;

        /// <summary>文本内容。</summary>
        public string Text;

        /// <summary>是否加粗，null 表示跟随全局配置。</summary>
        public bool? IsBold;

        /// <summary>弹幕模式。</summary>
        public DanmakuMode Mode;

        /// <summary>文字颜色。</summary>
        public Color TextColor = Color.FromArgb(255, 255, 255, 255);

        /// <summary>描边颜色。</summary>
        public Color OutlineColor = Color.FromArgb(255, 0, 0, 0);

        /// <summary>浮动位置帧的偏移（部分协议里用来做随机 Y）。</summary>
        public float StartX;

        /// <summary>起始 Y（高级弹幕：0-1 百分比或绝对像素）。</summary>
        public float StartY;

        /// <summary>结束 X（高级弹幕）。</summary>
        public float EndX;

        /// <summary>结束 Y（高级弹幕）。</summary>
        public float EndY;

        /// <summary>左边距。</summary>
        public int MarginLeft;

        /// <summary>右边距。</summary>
        public int MarginRight;

        /// <summary>下边距。</summary>
        public int MarginBottom;

        /// <summary>对齐模式。</summary>
        public DanmakuAlignmentMode AlignmentMode = DanmakuAlignmentMode.Default;

        /// <summary>锚点模式。</summary>
        public DanmakuAlignmentMode AnchorMode = DanmakuAlignmentMode.UpperLeft;

        /// <summary>起始透明度（0-255）。</summary>
        public byte StartAlpha;

        /// <summary>结束透明度（0-255）。</summary>
        public byte EndAlpha;

        /// <summary>存活时长（毫秒），0 表示按模式默认值。</summary>
        public ulong DurationMs;

        /// <summary>平移动画时长（毫秒）。</summary>
        public ulong TranslationDurationMs;

        /// <summary>平移延迟（毫秒）。</summary>
        public ulong TranslationDelayMs;

        /// <summary>透明度动画时长（毫秒）。</summary>
        public ulong AlphaDurationMs;

        /// <summary>透明度动画延迟（毫秒）。</summary>
        public ulong AlphaDelayMs;

        /// <summary>Z 轴旋转角度（度）。当前引擎不渲染旋转，仅保留字段。</summary>
        public float RotateZ;

        /// <summary>Y 轴旋转角度（度）。当前引擎不渲染旋转，仅保留字段。</summary>
        public float RotateY;

        /// <summary>是否保持协议里定义的绝对字号（不做 DPI / 全局缩放）。</summary>
        public bool KeepDefinedFontSize;

        /// <summary>
        /// 深拷贝。
        /// </summary>
        public DanmakuItem Clone()
        {
            var copy = new DanmakuItem();
            copy.CopyFrom(this);
            return copy;
        }

        /// <summary>
        /// 从另一实例复制全部字段（对象池复用用）。
        /// </summary>
        public void CopyFrom(DanmakuItem source)
        {
            if (source == null)
            {
                return;
            }

            Id = source.Id;
            StartMs = source.StartMs;
            HasBorder = source.HasBorder;
            HasOutline = source.HasOutline;
            AllowDensityControl = source.AllowDensityControl;
            IsRealtime = source.IsRealtime;
            BaseFontSize = source.BaseFontSize;
            OutlineSize = source.OutlineSize;
            FontFamilyName = source.FontFamilyName;
            Text = source.Text;
            IsBold = source.IsBold;
            Mode = source.Mode;
            TextColor = source.TextColor;
            OutlineColor = source.OutlineColor;
            StartX = source.StartX;
            StartY = source.StartY;
            EndX = source.EndX;
            EndY = source.EndY;
            MarginLeft = source.MarginLeft;
            MarginRight = source.MarginRight;
            MarginBottom = source.MarginBottom;
            AlignmentMode = source.AlignmentMode;
            AnchorMode = source.AnchorMode;
            StartAlpha = source.StartAlpha;
            EndAlpha = source.EndAlpha;
            DurationMs = source.DurationMs;
            TranslationDurationMs = source.TranslationDurationMs;
            TranslationDelayMs = source.TranslationDelayMs;
            AlphaDurationMs = source.AlphaDurationMs;
            AlphaDelayMs = source.AlphaDelayMs;
            RotateZ = source.RotateZ;
            RotateY = source.RotateY;
            KeepDefinedFontSize = source.KeepDefinedFontSize;
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return Text ?? string.Empty;
        }
    }
}
