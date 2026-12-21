// 本仓库独立实现，不涉及 Richasy/danmaku-kernel 的代码。
using System;
using SharpDX.Direct2D1;
using SharpDX.DirectWrite;

namespace DanmakuDirectX
{
    /// <summary>
    /// 纹理缓存键：文本内容 + 渲染参数。命中即可直接复用已光栅化的位图，
    /// 省掉每帧的文字排版与字形绘制。
    /// </summary>
    internal struct TextureKey : IEquatable<TextureKey>
    {
        public readonly string Text;
        public readonly uint TextColorRgb;
        public readonly uint OutlineColorRgb;
        public readonly float FontSize;
        public readonly float OutlineSize;
        public readonly bool HasOutline;
        public readonly bool IsBold;
        public readonly string FontFamily;

        public TextureKey(string text, uint textColorRgb, uint outlineColorRgb, float fontSize, float outlineSize, bool hasOutline, bool isBold, string fontFamily)
        {
            Text = text ?? string.Empty;
            TextColorRgb = textColorRgb;
            OutlineColorRgb = outlineColorRgb;
            FontSize = fontSize;
            OutlineSize = outlineSize;
            HasOutline = hasOutline;
            IsBold = isBold;
            FontFamily = fontFamily ?? string.Empty;
        }

        public bool Equals(TextureKey other)
        {
            return TextColorRgb == other.TextColorRgb
                && OutlineColorRgb == other.OutlineColorRgb
                && FontSize.Equals(other.FontSize)
                && OutlineSize.Equals(other.OutlineSize)
                && HasOutline == other.HasOutline
                && IsBold == other.IsBold
                && string.Equals(FontFamily, other.FontFamily, StringComparison.Ordinal)
                && string.Equals(Text, other.Text, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is TextureKey && Equals((TextureKey)obj);
        }

        public override int GetHashCode()
        {
            // 不用 HashCode.Combine（UWP 的 .NET Native 只有 netstandard2.0）。
            unchecked
            {
                var hash = 17;
                hash = (hash * 31) + (Text != null ? Text.GetHashCode() : 0);
                hash = (hash * 31) + (int)TextColorRgb;
                hash = (hash * 31) + (int)OutlineColorRgb;
                hash = (hash * 31) + FontSize.GetHashCode();
                hash = (hash * 31) + OutlineSize.GetHashCode();
                hash = (hash * 31) + (HasOutline ? 1 : 0);
                hash = (hash * 31) + (IsBold ? 1 : 0);
                hash = (hash * 31) + (FontFamily != null ? FontFamily.GetHashCode() : 0);
                return hash;
            }
        }

        public override string ToString()
        {
            return string.Format("[{0}|{1:X6}|{2:X6}|{3:F1}|{4:F1}|{5}|{6}]", Text, TextColorRgb, OutlineColorRgb, FontSize, OutlineSize, HasOutline, IsBold);
        }
    }

    /// <summary>
    /// 文本位图缓存。每个键对应一张已光栅化的位图，引用计数为 0 时仍保留供复用，
    /// 超过上限按最近最少使用淘汰。
    /// </summary>
    internal sealed class TextureCache : IDisposable
    {
        private const int MaxEntries = 512;

        private readonly object _sync = new object();
        private readonly System.Collections.Generic.Dictionary<TextureKey, Entry> _entries =
            new System.Collections.Generic.Dictionary<TextureKey, Entry>();

        private long _frame;
        private bool _disposed;

        /// <summary>当前缓存条目数。</summary>
        public int Count
        {
            get
            {
                lock (_sync)
                {
                    return _entries.Count;
                }
            }
        }

        /// <summary>
        /// 开始新的一帧（用于 LRU 统计）。
        /// </summary>
        public void BeginFrame()
        {
            _frame++;
        }

        /// <summary>
        /// 尝试取用一张位图，命中则引用计数 +1。
        /// </summary>
        public bool TryAcquire(TextureKey key, out Bitmap1 bitmap, out int width, out int height)
        {
            lock (_sync)
            {
                Entry entry;
                if (!_disposed && _entries.TryGetValue(key, out entry) && entry.Bitmap != null)
                {
                    entry.RefCount++;
                    entry.LastUsedFrame = _frame;
                    bitmap = entry.Bitmap;
                    width = entry.Width;
                    height = entry.Height;
                    return true;
                }
            }

            bitmap = null;
            width = 0;
            height = 0;
            return false;
        }

        /// <summary>
        /// 放入刚光栅化的位图，并以引用计数 1 开始占用；若已有同键条目则复用已有条目。
        /// </summary>
        /// <returns>缓存中实际持有的位图（可能是传入的那张，也可能是已存在的）。</returns>
        public Bitmap1 AddOrGet(TextureKey key, Bitmap1 bitmap, int width, int height)
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    SafeDispose(bitmap);
                    return null;
                }

                Entry exists;
                if (_entries.TryGetValue(key, out exists) && exists.Bitmap != null)
                {
                    // 并发下已经有人放进去了，丢弃新的这份，改用已有的。
                    SafeDispose(bitmap);
                    exists.RefCount++;
                    exists.LastUsedFrame = _frame;
                    return exists.Bitmap;
                }

                _entries[key] = new Entry
                {
                    Bitmap = bitmap,
                    Width = width,
                    Height = height,
                    RefCount = 1,
                    LastUsedFrame = _frame,
                };

                if (_entries.Count > MaxEntries)
                {
                    Trim();
                }

                return bitmap;
            }
        }

        /// <summary>
        /// 释放一次占用（引用计数 -1）。
        /// </summary>
        public void Release(TextureKey key)
        {
            lock (_sync)
            {
                Entry entry;
                if (_entries.TryGetValue(key, out entry))
                {
                    if (entry.RefCount > 0)
                    {
                        entry.RefCount--;
                    }

                    entry.LastUsedFrame = _frame;
                }
            }
        }

        /// <summary>
        /// 清空缓存（设备丢失后必须调用，位图依附于设备）。
        /// </summary>
        public void Clear()
        {
            lock (_sync)
            {
                foreach (var entry in _entries.Values)
                {
                    SafeDispose(entry.Bitmap);
                }

                _entries.Clear();
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            lock (_sync)
            {
                _disposed = true;
                foreach (var entry in _entries.Values)
                {
                    SafeDispose(entry.Bitmap);
                }

                _entries.Clear();
            }
        }

        private void Trim()
        {
            // 淘汰引用计数为 0 且最久未用的条目，直到回落到上限的 3/4。
            var target = MaxEntries * 3 / 4;
            while (_entries.Count > target)
            {
                TextureKey oldestKey = default(TextureKey);
                var oldestFrame = long.MaxValue;
                var found = false;

                foreach (var pair in _entries)
                {
                    if (pair.Value.RefCount > 0 || pair.Value.LastUsedFrame >= oldestFrame)
                    {
                        continue;
                    }

                    oldestFrame = pair.Value.LastUsedFrame;
                    oldestKey = pair.Key;
                    found = true;
                }

                if (!found)
                {
                    return;
                }

                Entry entry;
                if (_entries.TryGetValue(oldestKey, out entry))
                {
                    SafeDispose(entry.Bitmap);
                    _entries.Remove(oldestKey);
                }
            }
        }

        private static void SafeDispose(Bitmap1 bitmap)
        {
            if (bitmap == null)
            {
                return;
            }

            try
            {
                bitmap.Dispose();
            }
            catch
            {
                // 设备已被移除时释放可能失败，忽略。
            }
        }

        private sealed class Entry
        {
            public Bitmap1 Bitmap;
            public int Width;
            public int Height;
            public int RefCount;
            public long LastUsedFrame;
        }
    }
}
