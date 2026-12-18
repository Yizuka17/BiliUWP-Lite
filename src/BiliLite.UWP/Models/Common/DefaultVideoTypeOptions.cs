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

        public static System.Collections.Generic.IEnumerable<int> GetCodecPriority(PlayUrlCodecMode preferred, bool useSavedPriority = true)
        {
            var first = preferred == PlayUrlCodecMode.DASH_H265 ? 12 : preferred == PlayUrlCodecMode.DASH_AV1 ? 13 : 7;
            var saved = useSavedPriority ? Services.SettingService.GetValue(SettingConstants.Player.CODEC_PRIORITY, "") : "";
            var order = FallbackOrders.Contains(saved) ? saved : preferred == PlayUrlCodecMode.DASH_AV1 ? FallbackOrders[5] : FallbackOrders[0];
            var codecs = order.Split('→').Select(x => x.Trim() == "AV1" ? 13 : x.Trim() == "HEVC" ? 12 : 7);
            return FallbackOrders.Contains(saved) ? codecs : new[] { first }.Concat(codecs).Distinct();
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
