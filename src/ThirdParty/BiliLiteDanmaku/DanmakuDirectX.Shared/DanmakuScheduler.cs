// 派生自 Richasy/danmaku-kernel（MIT，Copyright (c) Richasy）：
//   src/Danmaku.Core/DanmakuScheduler.cs —— 结构与算法沿用上游，命名与线程模型按本仓库调整。
using System;
using System.Collections.Generic;

namespace DanmakuDirectX
{
    /// <summary>
    /// 弹幕时间轴调度器：维护按开始时间排序的列表，播放时间推进时把到点的弹幕抛给渲染引擎。
    /// 本身不创建线程，<see cref="UpdateTime"/> 由宿主（通常是播放器的时间回调）驱动。
    /// </summary>
    internal sealed class DanmakuScheduler
    {
        /// <summary>时间回退或跳跃超过该阈值时，按 seek 处理而不是补发全部弹幕。</summary>
        private const uint ReseekThresholdMs = 5000;

        private readonly object _sync = new object();
        private readonly List<DanmakuItem> _items = new List<DanmakuItem>();
        private int _index;
        private uint _lastTimeMs;
        private bool _rollingEnabled = true;
        private bool _topEnabled = true;
        private bool _bottomEnabled = true;

        /// <summary>
        /// 一条弹幕到点，参数为（图层 ID，弹幕）。
        /// </summary>
        public event Action<uint, DanmakuItem> ItemReady;

        /// <summary>
        /// 推进播放时间（毫秒）。
        /// </summary>
        public void UpdateTime(uint currentMs)
        {
            lock (_sync)
            {
                // 回退或大跨度跳跃（拖进度条、长时间暂停后恢复）直接重定位。
                if (currentMs < _lastTimeMs || currentMs - _lastTimeMs > ReseekThresholdMs)
                {
                    SeekCore(currentMs);
                    return;
                }

                _lastTimeMs = currentMs;

                while (_index < _items.Count && _items[_index].StartMs <= currentMs)
                {
                    var item = _items[_index];
                    _index++;

                    if (item.IsRealtime)
                    {
                        // 实时弹幕单独走 AddRealtimeDanmaku，不再重复上屏。
                        item.IsRealtime = false;
                        continue;
                    }

                    if (!IsModeEnabled(item.Mode))
                    {
                        continue;
                    }

                    var handler = ItemReady;
                    if (handler != null)
                    {
                        handler(GetLayerId(item.Mode), item);
                    }
                }
            }
        }

        /// <summary>
        /// 跳转到指定时间。
        /// </summary>
        public void Seek(uint targetMs)
        {
            lock (_sync)
            {
                SeekCore(targetMs);
            }
        }

        /// <summary>
        /// 替换整个弹幕列表（内部会按 StartMs 排序）。
        /// </summary>
        public void SetDanmakuList(IEnumerable<DanmakuItem> items)
        {
            lock (_sync)
            {
                _items.Clear();
                if (items != null)
                {
                    foreach (var item in items)
                    {
                        if (item != null)
                        {
                            _items.Add(item);
                        }
                    }

                    _items.Sort(CompareByStartTime);
                }

                _index = 0;
                _lastTimeMs = 0;

                Logger.Log(string.Format(
                    "[scheduler] 载入弹幕 {0} 条{1}",
                    _items.Count,
                    _items.Count > 0
                        ? string.Format("（{0} ms ~ {1} ms）", _items[0].StartMs, _items[_items.Count - 1].StartMs)
                        : string.Empty));
            }
        }

        /// <summary>
        /// 追加弹幕（按 Id 去重）。
        /// </summary>
        public void AddDanmakuList(IEnumerable<DanmakuItem> items)
        {
            if (items == null)
            {
                return;
            }

            lock (_sync)
            {
                var known = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < _items.Count; i++)
                {
                    var id = _items[i].Id;
                    if (!string.IsNullOrEmpty(id))
                    {
                        known.Add(id);
                    }
                }

                var startMs = _lastTimeMs;
                var appended = false;

                foreach (var item in items)
                {
                    if (item == null || (!string.IsNullOrEmpty(item.Id) && known.Contains(item.Id)))
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(item.Id))
                    {
                        known.Add(item.Id);
                    }

                    _items.Add(item);
                    appended = true;

                    // 已经播过的时间点补发一批，其余靠下次 UpdateTime 推进。
                    if (item.StartMs <= startMs)
                    {
                        _items.Sort(CompareByStartTime);
                    }
                }

                if (appended)
                {
                    _items.Sort(CompareByStartTime);
                    _index = FindIndex(startMs);
                }
            }
        }

        /// <summary>
        /// 取一份弹幕列表快照。
        /// </summary>
        public List<DanmakuItem> GetSnapshot()
        {
            lock (_sync)
            {
                return new List<DanmakuItem>(_items);
            }
        }

        /// <summary>
        /// 清空弹幕列表。
        /// </summary>
        public void Clear()
        {
            lock (_sync)
            {
                _items.Clear();
                _index = 0;
                _lastTimeMs = 0;
            }
        }

        /// <summary>
        /// 设置各类型弹幕的开关。
        /// </summary>
        public void SetEnabled(bool? rollingEnabled, bool? topEnabled, bool? bottomEnabled)
        {
            lock (_sync)
            {
                if (rollingEnabled.HasValue)
                {
                    _rollingEnabled = rollingEnabled.Value;
                }

                if (topEnabled.HasValue)
                {
                    _topEnabled = topEnabled.Value;
                }

                if (bottomEnabled.HasValue)
                {
                    _bottomEnabled = bottomEnabled.Value;
                }
            }
        }

        /// <summary>
        /// 按模式取默认图层 ID。
        /// </summary>
        public static uint GetLayerId(DanmakuMode mode)
        {
            switch (mode)
            {
                case DanmakuMode.Bottom:
                    return DanmakuDefaultLayerDef.BottomLayerId;
                case DanmakuMode.Top:
                    return DanmakuDefaultLayerDef.TopLayerId;
                case DanmakuMode.ReverseRolling:
                    return DanmakuDefaultLayerDef.ReverseRollingLayerId;
                case DanmakuMode.Advanced:
                    return DanmakuDefaultLayerDef.AdvancedLayerId;
                case DanmakuMode.Subtitle:
                    return DanmakuDefaultLayerDef.SubtitleLayerId;
                default:
                    return DanmakuDefaultLayerDef.RollingLayerId;
            }
        }

        private void SeekCore(uint targetMs)
        {
            _index = FindIndex(targetMs);
            _lastTimeMs = targetMs;
            Logger.Log(string.Format(
                "[scheduler] 重定位到 {0} ms（下一条索引 {1}，共 {2} 条）",
                targetMs,
                _index,
                _items.Count));
        }

        private int FindIndex(uint timeMs)
        {
            // 列表按 StartMs 升序，二分找到第一条 StartMs >= timeMs 的位置。
            var low = 0;
            var high = _items.Count;
            while (low < high)
            {
                var mid = low + ((high - low) / 2);
                if (_items[mid].StartMs < timeMs)
                {
                    low = mid + 1;
                }
                else
                {
                    high = mid;
                }
            }

            return low;
        }

        private bool IsModeEnabled(DanmakuMode mode)
        {
            switch (mode)
            {
                case DanmakuMode.Bottom:
                    return _bottomEnabled;
                case DanmakuMode.Top:
                    return _topEnabled;
                default:
                    return _rollingEnabled;
            }
        }

        private static int CompareByStartTime(DanmakuItem left, DanmakuItem right)
        {
            var result = left.StartMs.CompareTo(right.StartMs);
            if (result != 0)
            {
                return result;
            }

            return string.CompareOrdinal(left.Id ?? string.Empty, right.Id ?? string.Empty);
        }
    }
}
