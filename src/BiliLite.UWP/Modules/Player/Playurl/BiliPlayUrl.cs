using BiliLite.Models.Common.Video;
using BiliLite.Models.Common.Video.PlayUrlInfos;
using System.Threading.Tasks;

namespace BiliLite.Modules.Player.Playurl
{

    public class BiliPlayUrl
    {
        public bool IsDownload { get; set; } = false;
        public BiliPlayUrl(bool isDownload)
        {
            IsDownload = isDownload;
        }

        public async Task<BiliPlayUrlQualitesInfo> GetPlayUrl(PlayInfo playInfo, int qualityID, int soundQualityId = 0, System.Collections.Generic.ISet<int> excludedCodecs = null)
        {
            BiliPlayUrlRequest request;
            if (playInfo.play_mode == VideoPlayType.Season)
            {
                request = new BiliSeasonPlayUrlRequest(IsDownload);
            }
            else
            {
                request = new BiliVideoPlayUrlRequest(IsDownload);
            }
            if (excludedCodecs != null) request.ExcludedCodecs = excludedCodecs;
            return await request.GetPlayUrlInfo(playInfo, qualityID, soundQualityId);
        }

    }
  
    

}