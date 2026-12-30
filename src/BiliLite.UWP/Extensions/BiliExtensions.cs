using BiliLite.Extensions.Notifications;
using BiliLite.Models;
using BiliLite.Models.Common;
using BiliLite.Models.Common.Season;
using BiliLite.Models.Exceptions;
using BiliLite.Models.Requests.Api;
using BiliLite.Services;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;

namespace BiliLite.Extensions
{
    public static class BiliExtensions
    {
        private static readonly ILogger _logger = GlobalLogger.FromCurrentType();

        /// <summary>
        /// 根据Epid取番剧ID
        /// </summary>
        /// <returns></returns>
        public static async Task<string> BangumiEpidToSid(string epid)
        {
            try
            {
                var results = await new SeasonApi().Detail(epid, SeasonIdType.EpId).Request();
                if (!results.status)
                {
                    throw new CustomizedErrorException(results.message);
                }

                //访问番剧详情
                var data = await results.GetJson<ApiDataModel<SeasonDetailModel>>();

                if (!data.success)
                {
                    throw new CustomizedErrorException(data.message);
                }

                return data.data.SeasonId.ToString();
            }
            catch (Exception ex)
            {
                _logger.Error("转换epId到seasonId错误", ex);
                return "";
            }
        }

        /// <summary>
        /// 短链接还原
        /// </summary>
        /// <returns></returns>
        public static async Task<string> GetShortLinkLocation(string shortlink)
        {
            try
            {
                HttpMessageHandler httpMessageHandler = new HttpClientHandler()
                {
                    AllowAutoRedirect = false,
                };
                using (HttpClient client = new HttpClient(httpMessageHandler))
                {
                    var response = await client.GetAsync(shortlink);
                    return response.Headers.Location.ToString();
                }
            }
            catch (Exception)
            {
                return shortlink;
            }
        }

        /// <summary>
        /// 默认一些请求头
        /// </summary>
        /// <returns></returns>
        public static IDictionary<string, string> GetDefaultHeaders()
        {
            Dictionary<string, string> headers = new Dictionary<string, string>();
            headers.Add("user-agent", "Mozilla/5.0 BiliDroid/5.34.1 (bbcallen@gmail.com)");
            headers.Add("Referer", "https://www.bilibili.com/");
            return headers;
        }

        public static async Task<bool> ActionCheckLogin()
        {
            if (SettingService.Account.Logined || await NotificationShowExtensions.ShowLoginDialog()) return true;
            NotificationShowExtensions.ShowMessageToast("请先登录后再操作");
            return false;
        }
    }
}
