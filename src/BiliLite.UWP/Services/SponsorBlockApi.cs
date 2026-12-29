using System;
using System.Net.Http;
using BiliLite.Models.Common;

namespace BiliLite.Services
{
    internal static class SponsorBlockApi
    {
        public const string DefaultBaseUrl = "https://bsb.prts.cc/api";
        private const string PreviousBaseUrl = "https://www.bsbsb.top/api";

        // Older installations and imported settings may contain the previous default
        // explicitly. Resolve it on read without overwriting a user's mirror.
        public static string BaseUrl
        {
            get
            {
                SettingService.TryGetValue(SettingConstants.Player.SPONSOR_BLOCK_API, "", out string address);
                return Normalize(address);
            }
        }

        public static string Normalize(string address)
        {
            // Older backups declared this string setting as a boolean.
            if (string.IsNullOrWhiteSpace(address) || bool.TryParse(address, out _)) return DefaultBaseUrl;
            var value = address.Trim().TrimEnd('/');
            if (!value.EndsWith("/api", StringComparison.OrdinalIgnoreCase)) value += "/api";
            return value.Equals(PreviousBaseUrl, StringComparison.OrdinalIgnoreCase) ? DefaultBaseUrl : value;
        }

        public static bool IsValid(string address) =>
            Uri.TryCreate(address, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
            string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);

        public static Uri Endpoint(string path)
        {
            var server = BaseUrl;
            if (!IsValid(server)) throw new InvalidOperationException("空降助手服务器地址无效");
            return new Uri(server + "/" + path);
        }

        public static Uri Segments(string bvid, string cid) =>
            Endpoint($"skipSegments?videoID={Uri.EscapeDataString(bvid)}&cid={Uri.EscapeDataString(cid)}");

        public static Uri Ready => Endpoint("ready");

        public static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "BiliLite/4.8");
            return client;
        }
    }
}
