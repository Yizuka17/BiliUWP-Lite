using System.Linq;

namespace BiliLite.Models.Common
{
    public static class DefaultVideoTypeOptions
    {
        public static readonly string[] FallbackOrders =
        {
            "AVC → HEVC → AV1", "AVC → AV1 → HEVC",
            "HEVC → AVC → AV1", "HEVC → AV1 → AVC",
            "AV1 → AVC → HEVC", "AV1 → HEVC → AVC"
        };

        private static string GetLegacyCodecOrder(PlayUrlCodecMode preferred)
        {
            switch (preferred)
            {
                case PlayUrlCodecMode.DASH_H265: return FallbackOrders[2];
                case PlayUrlCodecMode.DASH_AV1: return FallbackOrders[5];
                default: return FallbackOrders[0];
            }
        }

        public static string GetPlaybackCodecOrder()
        {
            var preferred = (PlayUrlCodecMode)Services.SettingService.GetValue(SettingConstants.Player.DEFAULT_VIDEO_TYPE, (int)DEFAULT_VIDEO_TYPE);
            var saved = Services.SettingService.GetValue(SettingConstants.Player.CODEC_PRIORITY, "");
            return FallbackOrders.Contains(saved) ? saved : GetLegacyCodecOrder(preferred);
        }

        public static System.Collections.Generic.IEnumerable<int> GetCodecPriority(PlayUrlCodecMode preferred, bool useSavedPriority = true)
        {
            var saved = useSavedPriority ? Services.SettingService.GetValue(SettingConstants.Player.CODEC_PRIORITY, "") : "";
            var order = FallbackOrders.Contains(saved) ? saved : GetLegacyCodecOrder(preferred);
            return order.Split('→').Select(x => x.Trim() == "AV1" ? 13 : x.Trim() == "HEVC" ? 12 : 7);
        }

        public static DefaultVideoTypeOption[] Options = new[]
        {
            new DefaultVideoTypeOption(){Name = "AVC/H.264",Value = PlayUrlCodecMode.DASH_H264},
            new DefaultVideoTypeOption(){Name = "HEVC/H.265",Value = PlayUrlCodecMode.DASH_H265},
            new DefaultVideoTypeOption(){Name = "AV1",Value = PlayUrlCodecMode.DASH_AV1},
        };

        public const PlayUrlCodecMode DEFAULT_VIDEO_TYPE = PlayUrlCodecMode.DASH_H264;

        public static DefaultVideoTypeOption GetOption(PlayUrlCodecMode type)
        {
            return Options.FirstOrDefault(x => x.Value == type);
        }
    }

    public class DefaultVideoTypeOption
    {
        public string Name { get; set; }

        public PlayUrlCodecMode Value { get; set; }
    }
}
