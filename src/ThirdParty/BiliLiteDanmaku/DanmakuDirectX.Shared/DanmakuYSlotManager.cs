// 派生自 Richasy/danmaku-kernel（MIT，Copyright (c) Richasy）：
//   src/Danmaku.Core/DanmakuYSlotManager.cs —— 结构与算法沿用上游，命名与线程模型按本仓库调整。
using System;

namespace DanmakuDirectX
{
    /// <summary>
    /// Y 轴槽位管理器：把画布纵向按像素切成槽位，保证同层弹幕不重叠。
    /// 槽位按弹幕高度整体占用，弹幕滚出安全区后释放。
    /// </summary>
    internal sealed class DanmakuYSlotManager
    {
        private readonly Random _random = new Random();
        private Slot[] _slots = new Slot[0];
        private readonly object _sync = new object();

        public DanmakuYSlotManager(uint length)
        {
            _slots = new Slot[length];
        }

        public int Length
        {
            get { return _slots.Length; }
        }

        /// <summary>
        /// 调整槽位数量（画布尺寸变化时调用）。
        /// </summary>
        public void UpdateLength(uint newLength)
        {
            lock (_sync)
            {
                if (_slots.Length == (int)newLength)
                {
                    return;
                }

                _slots = new Slot[newLength];
            }
        }

        /// <summary>
        /// 申请一段高度为 <paramref name="height"/> 的槽位。
        /// </summary>
        /// <param name="danmakuId">占用者标识。</param>
        /// <param name="height">需要的高度（像素）。</param>
        /// <param name="y">分配到的起始 Y。</param>
        /// <returns>true 表示找到空闲槽位；false 表示已满，返回的是随机 Y。</returns>
        public bool GetY(uint danmakuId, uint height, out uint y)
        {
            lock (_sync)
            {
                var length = _slots.Length;

                if (height == 0 || height > (uint)length)
                {
                    y = 0;
                    return false;
                }

                var index = 0;
                while (index + height <= (uint)length)
                {
                    var found = true;
                    for (uint i = 0; i < height; i++)
                    {
                        if (_slots[index + i].Length > 0)
                        {
                            found = false;
                            index = (int)(index + i + _slots[index + i].Length);
                            break;
                        }
                    }

                    if (found)
                    {
                        _slots[index].Id = danmakuId;
                        _slots[index].Length = height;
                        y = (uint)index;
                        return true;
                    }
                }

                var max = length - (int)height;
                y = max > 0 ? (uint)_random.Next(0, max) : 0u;
                return false;
            }
        }

        /// <summary>
        /// 释放槽位。
        /// </summary>
        public void ReleaseYSlot(uint danmakuId, uint y)
        {
            lock (_sync)
            {
                if (y < _slots.Length && _slots[y].Id == danmakuId)
                {
                    _slots[y].Id = 0;
                    _slots[y].Length = 0;
                }
            }
        }

        /// <summary>
        /// 清空所有槽位。
        /// </summary>
        public void Clear()
        {
            lock (_sync)
            {
                for (var i = 0; i < _slots.Length; i++)
                {
                    _slots[i].Id = 0;
                    _slots[i].Length = 0;
                }
            }
        }

        private struct Slot
        {
            public uint Id;
            public uint Length;
        }
    }
}
