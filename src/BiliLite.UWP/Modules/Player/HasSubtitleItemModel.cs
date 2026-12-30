using System;

namespace BiliLite.Modules
{
    public enum SubtitlePreference { Off, PreferHuman, HumanOnly, Auto }

    public static class SubtitlePreferences
    {
        public static readonly string[] Labels = {
            "默认不显示字幕", "优先选择非自动生成（AI）字幕",
            "跳过自动生成（AI）字幕，选择第一个可用字幕",
            "静音时优先非 AI 字幕，非静音时跳过 AI 字幕"
        };

        public static ushort ResolveFontWeight(int pageWeight, bool bold)
        {
            var weight = pageWeight >= 1 && pageWeight <= 999 ? pageWeight : 400;
            return (ushort)(bold ? Math.Max(700, weight) : weight);
        }

        // Return -1 for no subtitle; preserve source order among equally preferred tracks.
        public static int Select(System.Collections.Generic.IEnumerable<bool> aiTracks, SubtitlePreference preference, bool muted)
        {
            if (preference == SubtitlePreference.Off) return -1;
            int index = 0, firstAi = -1;
            foreach (var ai in aiTracks)
            {
                if (!ai) return index;
                if (firstAi < 0) firstAi = index;
                index++;
            }
            return preference == SubtitlePreference.PreferHuman || (preference == SubtitlePreference.Auto && muted) ? firstAi : -1;
        }
    }

    public class HasSubtitleItemModel
    {
        public long id { get; set; }
        public string lan { get; set; }
        public string lan_doc { get; set; }
        public string subtitle_url { get; set; }
        public int ai_type { get; set; }
        public int ai_status { get; set; }
        public int type { get; set; }

        public bool IsAiGenerated => ai_type > 0 || type == 1 ||
            (lan?.StartsWith("ai-", StringComparison.OrdinalIgnoreCase) ?? false) ||
            IsAiLabel(lan_doc) ||
            (lan_doc?.Contains("自动") ?? false);
        public static bool IsAiLabel(string text) => !string.IsNullOrEmpty(text) &&
            System.Text.RegularExpressions.Regex.IsMatch(text, @"(?i)(^|[\s（(\[])AI($|[\s）)\]]|字幕|生成|翻译)");
    }
}
