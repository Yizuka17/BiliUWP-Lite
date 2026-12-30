using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace BiliLite.Models.Common.Player
{
    public enum PlayerSwipeDirection { Undecided, Horizontal, Vertical }

    public static class PlayerSwipeRules
    {
        // PiliPili pl_player/view.dart: three horizontal zones, 3:1 direction lock,
        // and a 2.5 DIP cumulative vertical threshold for the center zone.
        public static PlayerSwipeDirection Direction(double x, double y)
        {
            if (double.IsNaN(x) || double.IsNaN(y) || double.IsInfinity(x) || double.IsInfinity(y) || x * x + y * y < 1)
                return PlayerSwipeDirection.Undecided;
            if (Math.Abs(x) > 3 * Math.Abs(y)) return PlayerSwipeDirection.Horizontal;
            if (Math.Abs(y) > 3 * Math.Abs(x)) return PlayerSwipeDirection.Vertical;
            return PlayerSwipeDirection.Undecided;
        }

        public static bool IsCenter(double startX, double width) => width > 0 &&
            !double.IsInfinity(width) && startX >= width / 3 && startX < width * 2 / 3;

        public static bool? FullScreenTarget(double verticalDelta, bool fullScreen, bool reverse, bool enabled)
        {
            if (!enabled || double.IsNaN(verticalDelta) || double.IsInfinity(verticalDelta) || Math.Abs(verticalDelta) <= 2.5) return null;
            var target = (verticalDelta < 0) != reverse;
            return target == fullScreen ? (bool?)null : target;
        }
    }

    public static class PlaybackTiming
    {
        public static bool HasAdvanced(ref double? start, double position, bool playing, bool seeking)
        {
            if (!playing || seeking || double.IsNaN(position) || double.IsInfinity(position) || position < 0)
            {
                start = null;
                return false;
            }

            if (!start.HasValue || position < start.Value) start = position;
            return position > start.Value;
        }

        public static bool IsInsideSegment(double position, double start, double end) =>
            !double.IsNaN(position) && !double.IsInfinity(position) && start >= 0 &&
            end > start && position >= start && position < end;
    }

    public static class DanmakuPlaybackTiming
    {
        public static bool IsBackwardJitter(uint previousMs, uint currentMs) =>
            currentMs < previousMs && previousMs - currentMs <= 250;

        public static bool IsContinuousAdvance(uint previousMs, uint currentMs, double elapsedMs, double playbackRate) =>
            currentMs >= previousMs && currentMs - previousMs <= elapsedMs * playbackRate + 500;
    }

    public static class PlaybackResumePosition
    {
        public static bool ShouldShowCover(double resumePosition, bool showCoverOnResume) =>
            showCoverOnResume || resumePosition <= 0 || double.IsNaN(resumePosition) || double.IsInfinity(resumePosition);

        public static double Resolve(double saved, double duration, double replayLastSeconds)
        {
            if (double.IsNaN(saved) || double.IsInfinity(saved) || saved <= 0) return 0;
            if (duration > 0 && saved > duration) return 0;
            if (duration > 30 && duration - saved < Math.Max(0, replayLastSeconds)) return 0;
            return saved;
        }
    }

    public static class RecommendationRefresh
    {
        public const int MinimumCount = 1;
        public const int DefaultCount = 60;
        public const int MaximumCount = 120;

        public static int NormalizeCount(double count) =>
            double.IsNaN(count) ? DefaultCount : (int)Math.Max(MinimumCount, Math.Min(MaximumCount, count));

        public static async Task<List<T>> CollectAsync<T>(int target, int maxPages, IEnumerable<string> existing,
            Func<T, string> key, Func<Task<List<T>>> nextPage)
        {
            var seen = new HashSet<string>(existing);
            var fresh = new List<T>(target);
            for (int i = 0; i < maxPages; i++)
            {
                var page = await nextPage();
                // null 表示请求失败或没有后续页。整页都被过滤时仍可继续翻页。
                if (page == null) break;
                foreach (var item in page)
                {
                    if (!seen.Add(key(item))) continue;
                    fresh.Add(item);
                    if (fresh.Count == target) return fresh;
                }
            }
            return fresh;
        }

        public static void Merge<T>(IList<T> items, IEnumerable<T> incoming, Func<T, string> key,
            Func<T, bool> isMarker, Func<T> createMarker, bool prepend)
        {
            var existing = new HashSet<string>(items.Where(x => !isMarker(x)).Select(key));
            var fresh = incoming.Where(x => existing.Add(key(x))).ToList();
            if (!prepend) { foreach (var item in fresh) items.Add(item); return; }
            if (fresh.Count == 0) return;
            for (var i = items.Count - 1; i >= 0; i--) if (isMarker(items[i])) items.RemoveAt(i);
            if (items.Count > 0) fresh.Add(createMarker());
            if (items is List<T> list)
            {
                list.InsertRange(0, fresh);
                return;
            }
            for (var i = fresh.Count - 1; i >= 0; i--) items.Insert(0, fresh[i]);
        }
    }
}
