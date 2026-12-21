// 派生自 Richasy/danmaku-kernel（MIT，Copyright (c) Richasy）：
//   src/Danmaku.Core/DanmakuConfiguration.cs —— 结构与算法沿用上游，命名与线程模型按本仓库调整。
using System;
using Windows.UI;

namespace DanmakuDirectX
{
    /// <summary>
    /// 弹幕外观与行为配置。所有属性可空，<see cref="DanmakuDirectXRenderer.UpdateConfiguration"/>
    /// 只应用非空项，便于局部更新。
    /// </summary>
    public sealed class DanmakuConfiguration
    {
        /// <summary>默认字体。</summary>
        public const string DefaultFontFamilyName = "Microsoft YaHei";

        /// <summary>是否自动控制密度（丢字）。</summary>
        public bool? AutoControlDensity { get; set; }

        /// <summary>是否全局加粗。</summary>
        public bool? IsTextBold { get; set; }

        /// <summary>底部弹幕是否避开字幕区域。</summary>
        public bool? NoOverlapSubtitle { get; set; }

        /// <summary>是否多线程更新各层位置。</summary>
        public bool? EnableParallelUpdate { get; set; }

        /// <summary>滚动弹幕同屏上限，-1 表示不限。</summary>
        public int? RollingDensity { get; set; }

        /// <summary>字号缩放系数。</summary>
        public double? FontSizeScale { get; set; }

        /// <summary>滚动区域占画布高度的比例（0-1）。</summary>
        public float? RollingAreaRatio { get; set; }

        /// <summary>滚动速度档位（1-10），内部会换算成像素/毫秒。</summary>
        public double? RollingSpeedBase { get; set; }

        /// <summary>文字不透明度（0-1）。</summary>
        public double? TextOpacity { get; set; }

        /// <summary>描边宽度（逻辑像素）。</summary>
        public double? OutlineSize { get; set; }

        /// <summary>边框颜色（调试模式用）。</summary>
        public Color? BorderColor { get; set; }

        /// <summary>字体名。</summary>
        public string FontFamilyName { get; set; }

        /// <summary>
        /// 生成一份带全部默认值的配置。
        /// </summary>
        public static DanmakuConfiguration CreateDefault()
        {
            return new DanmakuConfiguration
            {
                AutoControlDensity = true,
                IsTextBold = false,
                NoOverlapSubtitle = false,
                EnableParallelUpdate = false,
                RollingDensity = -1,
                FontSizeScale = 1.0,
                RollingAreaRatio = 0.8f,
                RollingSpeedBase = 5.0,
                TextOpacity = 1.0,
                OutlineSize = 2.0,
                BorderColor = Color.FromArgb(255, 0, 0, 255),
                FontFamilyName = DefaultFontFamilyName,
            };
        }

        /// <summary>
        /// 深拷贝。
        /// </summary>
        public DanmakuConfiguration Clone()
        {
            return new DanmakuConfiguration
            {
                AutoControlDensity = AutoControlDensity,
                IsTextBold = IsTextBold,
                NoOverlapSubtitle = NoOverlapSubtitle,
                EnableParallelUpdate = EnableParallelUpdate,
                RollingDensity = RollingDensity,
                FontSizeScale = FontSizeScale,
                RollingAreaRatio = RollingAreaRatio,
                RollingSpeedBase = RollingSpeedBase,
                TextOpacity = TextOpacity,
                OutlineSize = OutlineSize,
                BorderColor = BorderColor,
                FontFamilyName = FontFamilyName,
            };
        }
    }
}
