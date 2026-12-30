// 派生自 Richasy/danmaku-kernel（MIT，Copyright (c) Richasy）：
//   src/Danmaku.Core/DanmakuYSlotManager.cs —— 结构与算法沿用上游，命名与线程模型按本仓库调整。
using System;

namespace BiliLite.DanmakuLayout
{
    // 寒霜和 DirectX 共用。只在新弹幕入场时检查活跃项，复用缓冲区，不在每帧扫描轨道。
    internal sealed class DanmakuYSlotManager
    {
        private volatile int _length;
        private int[] _occupiedUntil = new int[0];
        private int _limit;
        private float _bottom;
        private float _canvasWidth;
        private float _speedFactor;
        private int _direction;

        public DanmakuYSlotManager(uint length) => UpdateLength(length);
        public void UpdateLength(uint length) => _length = (int)length;

        public static float SpeedFactor(float width) => 1f + Math.Min(width * 0.0015f, 0.2f);

        // direction 取 -1（向左）、1（向右）或 0（固定）。底部弹幕改从底边向上找空位。
        public void Begin(float canvasWidth, float width, int direction, float? bottom)
        {
            _canvasWidth = canvasWidth;
            _speedFactor = SpeedFactor(width);
            _direction = direction;
            _bottom = bottom ?? 0;
            _limit = bottom.HasValue ? Math.Max(0, Math.Min(_length, (int)_bottom)) : _length;
            if (_occupiedUntil.Length < _limit) _occupiedUntil = new int[_limit];
            else Array.Clear(_occupiedUntil, 0, _limit);
        }

        public void Occupy(float top, float height, int direction, float x, float width)
        {
            if (direction != 0 && direction == _direction)
            {
                // 前一条尾部完全离屏前，后发的较长弹幕也不能追上它。
                var remaining = direction < 0 ? x + width : _canvasWidth - x;
                var gap = _canvasWidth - remaining;
                if (gap >= 12 && gap >= 12 + remaining * (_speedFactor / SpeedFactor(width) - 1)) return;
            }

            if (_bottom > 0) top = _bottom - top - height;
            var start = Math.Max(0, (int)Math.Floor(top));
            if (start >= _limit) return;
            var end = (int)Math.Ceiling(top + height);
            _occupiedUntil[start] = Math.Max(_occupiedUntil[start], end);
        }

        public bool TryGetY(float height, out float y)
        {
            y = 0;
            if (height <= 0 || height > _limit) return false;
            var start = 0;
            for (int i = 0; i < _limit; i++)
            {
                start = Math.Max(start, _occupiedUntil[i]);
                if (start + height > _limit) break;
                if (i + 1 - start >= height)
                {
                    y = start;
                    return true;
                }
            }
            return false;
        }
    }
}
