namespace BiliLite.Services
{
    public static class SettingService
    {
        private static readonly Dictionary<string, object> Values = new();
        public static T GetValue<T>(string key, T fallback) => Values.TryGetValue(key, out var value) ? (T)value : fallback;
        public static void SetValue<T>(string key, T value) => Values[key] = value;
        public static void Reset() => Values.Clear();
    }
}

namespace BiliLite.Models.Common
{
    public enum PlayUrlCodecMode { FLV, DASH_H264, DASH_H265, DASH_AV1 }
    public static class SettingConstants
    {
        public static class Player
        {
            public const string CODEC_PRIORITY = "PlayerCodecPriority";
            public const string DEFAULT_VIDEO_TYPE = "PlayerDefaultVideoType";
            public const string ENABLE_DEFAULT_MAX_SOUND_QUALITY = "PlayerEnableDefaultMaxSoundQuality";
            public const bool DEFAULT_ENABLE_DEFAULT_MAX_SOUND_QUALITY = false;
        }
    }
}

namespace BiliLite.Models.Common.Video.PlayUrlInfos
{
    public class BiliDashItem { }
}

namespace Windows.UI
{
    public struct Color
    {
        public byte A, R, G, B;
        public static Color FromArgb(byte a, byte r, byte g, byte b) => new Color { A = a, R = r, G = g, B = b };
    }
}
