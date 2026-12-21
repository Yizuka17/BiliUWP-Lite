// 派生自 Richasy/danmaku-kernel（MIT，Copyright (c) Richasy）：
//   src/Danmaku.Share/Enums/*.cs —— 结构与算法沿用上游，命名与线程模型按本仓库调整。
using System;

namespace DanmakuDirectX
{
    /// <summary>
    /// 弹幕模式。取值与 B 站协议一致。
    /// </summary>
    public enum DanmakuMode
    {
        /// <summary>未知模式（会被丢弃）。</summary>
        Unknown = 0,

        /// <summary>滚动弹幕。</summary>
        Rolling = 1,

        /// <summary>底部固定弹幕。</summary>
        Bottom = 4,

        /// <summary>顶部固定弹幕。</summary>
        Top = 5,

        /// <summary>逆向滚动弹幕。</summary>
        ReverseRolling = 6,

        /// <summary>高级弹幕（按时间平移 + 淡入淡出）。</summary>
        Advanced = 7,

        /// <summary>代码弹幕（本引擎不渲染，按未知处理）。</summary>
        Code = 8,

        /// <summary>字幕弹幕。</summary>
        Subtitle = 9,
    }

    /// <summary>
    /// 弹幕池。
    /// </summary>
    public enum DanmakuPool
    {
        /// <summary>普通弹幕池。</summary>
        Normal = 0,

        /// <summary>字幕弹幕池。</summary>
        Subtitle = 1,

        /// <summary>特殊弹幕池。</summary>
        Special = 2,
    }

    /// <summary>
    /// 弹幕字号档位（实际字号见 <see cref="DanmakuItem.BaseFontSize"/>）。
    /// </summary>
    public enum DanmakuFontSize
    {
        /// <summary>最小。</summary>
        Smallest = 1,

        /// <summary>较小。</summary>
        Smaller = 2,

        /// <summary>正常。</summary>
        Normal = 3,

        /// <summary>较大。</summary>
        Larger = 4,

        /// <summary>最大。</summary>
        Largest = 5,
    }

    /// <summary>
    /// 高级弹幕的对齐 / 锚点模式。
    /// </summary>
    public enum DanmakuAlignmentMode
    {
        /// <summary>默认（坐标为 0-1 的百分比）。</summary>
        Default = 0,

        /// <summary>左下。</summary>
        LowerLeft = 1,

        /// <summary>中下。</summary>
        LowerCenter = 2,

        /// <summary>右下。</summary>
        LowerRight = 3,

        /// <summary>左中。</summary>
        MiddleLeft = 4,

        /// <summary>正中。</summary>
        MiddleCenter = 5,

        /// <summary>右中。</summary>
        MiddleRight = 6,

        /// <summary>左上。</summary>
        UpperLeft = 7,

        /// <summary>中上。</summary>
        UpperCenter = 8,

        /// <summary>右上。</summary>
        UpperRight = 9,
    }
}
