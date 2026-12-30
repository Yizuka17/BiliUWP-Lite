using System;
using System.Collections.Generic;
using System.Linq;

namespace BiliLite.Modules
{
    public class PlayerInfoViewPoint
    {
        public int Type { get; set; }
        public long From { get; set; }
        public long To { get; set; }
        public string Content { get; set; }
        public string ImgUrl { get; set; }
        public string LogoUrl { get; set; }

        public static List<PlayerInfoViewPoint> Normalize(IEnumerable<PlayerInfoViewPoint> points)
        {
            return (points ?? Array.Empty<PlayerInfoViewPoint>())
                .Where(p => p != null && p.From >= 0)
                .GroupBy(p => p.From)
                .OrderBy(group => group.Key)
                .Select(group => group.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.Content)) ?? group.First())
                .ToList();
        }

        // 分段文字按结束时间排布，跳转则使用接口提供的起点。
        public static double EndAt(IReadOnlyList<PlayerInfoViewPoint> chapters, int index, double duration)
        {
            var chapter = chapters[index];
            var end = chapter.To > chapter.From ? chapter.To :
                index + 1 < chapters.Count ? chapters[index + 1].From : duration;
            return Math.Min(end, duration);
        }
    }
}
