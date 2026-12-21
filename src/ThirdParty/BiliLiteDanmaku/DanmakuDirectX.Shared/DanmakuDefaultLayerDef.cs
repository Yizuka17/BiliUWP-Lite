// 派生自 Richasy/danmaku-kernel（MIT，Copyright (c) Richasy）：
//   src/Danmaku.Share/Models/DanmakuDefaultLayerDef.cs —— 结构与算法沿用上游，命名与线程模型按本仓库调整。
namespace DanmakuDirectX
{
    /// <summary>
    /// 默认图层 ID 定义。每种弹幕类型独占一层，层号越大越靠上（后绘制）。
    /// </summary>
    public static class DanmakuDefaultLayerDef
    {
        /// <summary>默认图层。</summary>
        public const uint DefaultLayerId = 0;

        /// <summary>滚动弹幕图层。</summary>
        public const uint RollingLayerId = 0;

        /// <summary>逆向滚动弹幕图层。</summary>
        public const uint ReverseRollingLayerId = 1;

        /// <summary>顶部弹幕图层。</summary>
        public const uint TopLayerId = 2;

        /// <summary>底部弹幕图层。</summary>
        public const uint BottomLayerId = 3;

        /// <summary>高级弹幕图层。</summary>
        public const uint AdvancedLayerId = 4;

        /// <summary>字幕弹幕图层。</summary>
        public const uint SubtitleLayerId = 5;

        /// <summary>图层总数。</summary>
        public const uint DefaultLayerCount = 6;
    }
}
