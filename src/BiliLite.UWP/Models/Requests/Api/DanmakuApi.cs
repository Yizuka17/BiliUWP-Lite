using BiliLite.Models.Common;
using BiliLite.Services;
using Microsoft.Extensions.DependencyInjection;

namespace BiliLite.Models.Requests.Api;

public class DanmakuApi : BaseApi
{
    private readonly CookieService m_cookieService;
    private static readonly ILogger _logger = GlobalLogger.FromCurrentType();

    public DanmakuApi()
    {
        m_cookieService = App.ServiceProvider.GetRequiredService<CookieService>();
    }

    /// <summary>
    /// 点赞弹幕
    /// </summary>
    /// <param name="dmid">弹幕id</param>
    /// <param name="oid">视频cid</param>
    /// <param name="op">操作（1点赞，2取消点赞）</param>
    /// <returns></returns>
    public ApiModel Like(string dmid, string oid, int op)
    {
        var csrf = m_cookieService.GetCSRFToken();
        var api = new ApiModel()
        {
            method = HttpMethods.Post,
            baseUrl = $"{ApiHelper.API_BASE_URL}/x/v2/dm/thumbup/add",
            body = $"&dmid={dmid}&oid={oid}&op={op}&csrf={csrf}",
            need_cookie = true,
        };
        return api;
    }

    public ApiModel Vote(string aid, string cid, long voteId, long commandId, int optionId, int progress, int voteType)
    {
        return new ApiModel
        {
            method = HttpMethods.Post,
            baseUrl = $"{ApiHelper.API_BASE_URL}/x/v2/dm/command/vote/post",
            need_cookie = true,
            body = $"aid={System.Uri.EscapeDataString(aid)}&cid={System.Uri.EscapeDataString(cid)}&vote_id={voteId}&cmd_id_str={commandId}&option_id={optionId}&progress={progress}&vote_type={voteType}&has_self_def=0&polaris_app_id=100&polaris_platform=5&spmid=333.788.0.0&from_spmid=333.788.0.0&csrf={m_cookieService.GetCSRFToken()}"
        };
    }

    public ApiModel Grade(string aid, string cid, long gradeId, int score, int progress)
    {
        return new ApiModel
        {
            method = HttpMethods.Post,
            baseUrl = $"{ApiHelper.API_BASE_URL}/x/v2/dm/command/grade/post",
            need_cookie = true,
            body = $"aid={System.Uri.EscapeDataString(aid)}&cid={System.Uri.EscapeDataString(cid)}&grade_id={gradeId}&grade_score={score}&progress={progress}&polaris_app_id=100&polaris_platform=5&spmid=333.788.0.0&from_spmid=333.788.0.0&csrf={System.Uri.EscapeDataString(m_cookieService.GetCSRFToken())}"
        };
    }
}
