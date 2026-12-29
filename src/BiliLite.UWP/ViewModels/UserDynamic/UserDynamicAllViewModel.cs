using AutoMapper;
using Bilibili.App.Dynamic.V2;
using BiliLite.Controls.Dialogs;
using BiliLite.Extensions;
using BiliLite.Extensions.Notifications;
using BiliLite.Models;
using BiliLite.Models.Common;
using BiliLite.Models.Common.UserDynamic;
using BiliLite.Models.Exceptions;
using BiliLite.Models.Requests.Api.User;
using BiliLite.Modules;
using BiliLite.Modules.User;
using BiliLite.Pages;
using BiliLite.Pages.User;
using BiliLite.Services;
using BiliLite.ViewModels.Common;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Newtonsoft.Json.Linq;
using Windows.UI.Xaml.Controls;
using DynamicType = Bilibili.App.Dynamic.V2.DynamicType;

namespace BiliLite.ViewModels.UserDynamic
{
    public class UserDynamicAllViewModel : BaseViewModel, IUserDynamicCommands
    {
        #region Fields

        private static readonly ILogger _logger = GlobalLogger.FromCurrentType();
        private readonly GrpcService m_grpcService;
        private readonly IMapper m_mapper;
        private readonly DynamicAPI m_dynamicApi;
        private readonly WatchLaterViewModel m_watchLaterVm;
        private readonly ContentFilterService m_contentFilterService;
        private int m_page = 1;
        private string m_offset = null;
        private string m_baseline = null;
        private UserDynamicShowType m_showType;
        private int m_feedGeneration;
        private string m_authorOffset;
        private bool m_authorsLoaded;
        private readonly HashSet<long> m_readDuringAuthorLoad = new HashSet<long>();

        #endregion

        #region Constructors

        public UserDynamicAllViewModel(GrpcService grpcService, IMapper mapper, ContentFilterService contentFilterService, WatchLaterViewModel watchLaterVm)
        {
            m_grpcService = grpcService;
            m_mapper = mapper;
            m_contentFilterService = contentFilterService;
            m_dynamicApi = new DynamicAPI();
            m_watchLaterVm = watchLaterVm;
            LoadMoreCommand = new RelayCommand(LoadMore);
            UserCommand = new RelayCommand<object>(OpenUser);
            DetailCommand = new RelayCommand<string>(OpenDetail);
            ImageCommand = new RelayCommand<object>(OpenImage);
            WebDetailCommand = new RelayCommand<string>(OpenWebDetail);
            CommentCommand = new RelayCommand<DynamicV2ItemViewModel>(OpenComment);
            LikeCommand = new RelayCommand<DynamicV2ItemViewModel>(DoLike);
            RepostCommand = new RelayCommand<DynamicV2ItemViewModel>(OpenSendDynamicDialog);
            LaunchUrlCommand = new RelayCommand<string>(LaunchUrl);
            CopyDynCommand = new RelayCommand<DynamicV2ItemViewModel>(CopyDyn);
            TagCommand = new RelayCommand<object>(OpenTag);
            WatchLaterCommand = m_watchLaterVm.AddCommandWithAvId;
        }

        #endregion

        #region Properties

        public ICommand LaunchUrlCommand { get; set; }

        public ICommand RepostCommand { get; set; }

        public ICommand LikeCommand { get; set; }

        public ICommand CommentCommand { get; set; }

        public ICommand UserCommand { get; set; }

        public ICommand LoadMoreCommand { get; private set; }

        public ICommand WebDetailCommand { get; set; }

        public ICommand DetailCommand { get; set; }

        public ICommand ImageCommand { get; set; }

        public ICommand WatchLaterCommand { get; set; }

        public ICommand CopyDynCommand { get; set; }

        public ICommand TagCommand { get; set; }

        public bool Loading { get; set; }

        public bool CanLoadMore { get; set; }

        public sealed class DynamicAuthor : BaseViewModel
        {
            public long Mid { get; set; }
            public string Name { get; set; }
            public string Face { get; set; }
            public bool HasUpdate { get; set; }
        }

        public ObservableCollection<DynamicAuthor> Authors { get; } = new ObservableCollection<DynamicAuthor>();
        public long SelectedAuthorMid { get; private set; } = -1;
        public bool AuthorsLoading { get; set; }
        public bool AuthorsHaveMore { get; set; }

        public async Task LoadAuthors(bool refresh = false)
        {
            if (AuthorsLoading || (!refresh && m_authorsLoaded && !AuthorsHaveMore)) return;
            AuthorsLoading = true;
            try
            {
                if (refresh || !m_authorsLoaded) m_authorOffset = null;
                var result = await m_dynamicApi.FollowUpList(m_authorOffset).Request();
                if (!result.status) throw new Exception(result.message);
                var json = JObject.Parse(result.results);
                if (json.Value<int>("code") != 0) throw new Exception(json.Value<string>("message"));
                var data = m_authorOffset == null ? json["data"]?["up_list"] : json["data"];
                if (m_authorOffset == null)
                {
                    Authors.Clear();
                    Authors.Add(new DynamicAuthor { Mid = -1, Name = "全部动态", Face = "ms-appx:///Assets/Square150x150Logo.png" });
                    if (SettingService.Account.Logined)
                        Authors.Add(new DynamicAuthor { Mid = SettingService.Account.UserID, Name = "我", Face = SettingService.Account.Profile?.face });
                }
                foreach (var item in data?["items"] as JArray ?? new JArray())
                {
                    var mid = item.Value<long>("mid");
                    if (!Authors.Any(x => x.Mid == mid)) Authors.Add(new DynamicAuthor {
                        Mid = mid, Name = item.Value<string>("uname"), Face = item.Value<string>("face"),
                        HasUpdate = item.Value<bool?>("has_update") == true && !m_readDuringAuthorLoad.Contains(mid)
                    });
                }
                var next = data?.Value<string>("offset");
                AuthorsHaveMore = data?.Value<bool?>("has_more") == true && !string.IsNullOrEmpty(next) && next != m_authorOffset;
                m_authorOffset = next;
                m_authorsLoaded = true;
            }
            catch (Exception ex) { _logger.Error("关注 UP 列表加载失败", ex); }
            finally
            {
                m_readDuringAuthorLoad.Clear();
                AuthorsLoading = false;
            }
        }

        public void SelectAuthor(DynamicAuthor author)
        {
            SelectedAuthorMid = author.Mid;
        }

        private void MarkAuthorRead(long mid)
        {
            // The sidebar and feed refresh in parallel. Ignore only the stale response
            // already in flight, so a later update from this author remains visible.
            if (AuthorsLoading) m_readDuringAuthorLoad.Add(mid);
            var author = Authors.FirstOrDefault(x => x.Mid == mid);
            if (author != null) author.HasUpdate = false;
        }

        public ObservableCollection<DynamicV2ItemViewModel> DynamicItems { get; set; }

        public double CommentControlWidth => SettingService.GetValue(SettingConstants.UI.DYNAMIC_COMMENT_WIDTH, SettingConstants.UI.DEFAULT_DYNAMIC_COMMENT_WIDTH);

        #endregion

        #region Events

        public event EventHandler<DynamicV2ItemViewModel> OpenCommentEvent;

        #endregion

        #region Private Methods

        private void OpenUser(object parameter)
        {
            this.OpenUserEx(parameter);
        }

        private void OpenComment(DynamicV2ItemViewModel data)
        {
            OpenCommentEvent?.Invoke(this, data);
        }

        private void OpenWebDetail(string dynId)
        {
            var url = $"https://www.bilibili.com/opus/{dynId}";
            MessageCenter.NavigateToPage(null, new NavigationInfo()
            {
                icon = Symbol.World,
                page = typeof(WebPage),
                title = "加载中...",
                parameters = url
            });
        }

        private void OpenTag(object name)
        {
            //TODO 打开话题
            MessageCenter.NavigateToPage(this, new NavigationInfo()
            {
                icon = Symbol.World,
                page = typeof(WebPage),
                title = name.ToString(),
                parameters = "https://t.bilibili.com/topic/name/" + Uri.EscapeDataString(name.ToString())
            });
        }

        private void OpenImage(object data)
        {
            if (!(data is UserDynamicItemDisplayImageInfo imageInfo))
            {
                return;
            }
            MessageCenter.OpenImageViewer(imageInfo.AllImages, imageInfo.Index);
        }

        private void OpenDetail(string dynId)
        {
            MessageCenter.NavigateToPage(this, new NavigationInfo()
            {
                icon = Symbol.Document,
                page = typeof(DynamicDetailPage),
                title = "动态详情",
                parameters = dynId
            });
        }

        private async void LaunchUrl(string url)
        {
            await this.LaunchUrlEx(url);
        }

        private async Task DoLikeCore(DynamicV2ItemViewModel item)
        {
            var results = await m_dynamicApi.Like(item.Extend.DynIdStr, item.Liked ? 2 : 1).Request();
            if (!results.status)
            {
                throw new CustomizedErrorException(results.message);
            }

            var data = await results.GetJson<ApiDataModel<object>>();
            if (!data.success)
            {
                throw new CustomizedErrorException(data.message);
            }

            if (item.Liked)
            {
                item.Liked = false;
                item.LikeCount -= 1;
            }
            else
            {
                item.Liked = true;
                item.LikeCount += 1;
            }
        }

        private async void DoLike(DynamicV2ItemViewModel item)
        {
            if (!await BiliExtensions.ActionCheckLogin()) return;

            try
            {
                await DoLikeCore(item);
            }
            catch (CustomizedErrorException ex)
            {
                NotificationShowExtensions.ShowMessageToast(ex.Message);
                _logger.Error(ex.Message);
            }
            catch (Exception ex)
            {
                var handel = HandelError<object>(ex);
                NotificationShowExtensions.ShowMessageToast(handel.message);
            }
        }

        private async void OpenSendDynamicDialog(DynamicV2ItemViewModel data)
        {
            if (!await BiliExtensions.ActionCheckLogin()) return;

            var sendDynamicDialog = App.ServiceProvider.GetRequiredService<SendDynamicV2Dialog>();
            if (data != null)
            {
                sendDynamicDialog.SetRepost(data);
            }
            await NotificationShowExtensions.ShowContentDialog(sendDynamicDialog);
        }

        private void CopyDyn(DynamicV2ItemViewModel data)
        {
            var dataStr = data.SourceJson;
            NotificationShowExtensions.ShowMessageToast(dataStr.SetClipboard() ? "已复制" : "复制失败");
        }

        private void HandleDynamicResults(DynAllReply results)
        {
            CanLoadMore = results.DynamicList.HasMore;
            m_offset = results.DynamicList.HistoryOffset;
            var items = m_mapper.Map<List<DynamicV2ItemViewModel>>(results.DynamicList.List
                .Where(x => x.CardType != DynamicType.Banner).ToList());

            items = m_contentFilterService.FilterDynamicItems(items);

            foreach (var item in items)
            {
                item.Parent = this;
            }
            if (m_page == 1)
                DynamicItems = new ObservableCollection<DynamicV2ItemViewModel>(items);
            else
            {
                DynamicItems.AddRange(items);
            }
        }

        private void HandleDynamicSeasonResults(DynVideoReply results)
        {
            CanLoadMore = false;
            var seasonItems = m_mapper.Map<List<UserDynamicSeasonInfo>>(results.VideoFollowList.List.ToList());
            var dynamicItems = seasonItems.Select(x => x.ToDynamicItem(this)).ToList();
            DynamicItems = new ObservableCollection<DynamicV2ItemViewModel>(dynamicItems);
        }

        private void HandleDynamicVideoResults(DynVideoReply results)
        {
            CanLoadMore = results.DynamicList.HasMore;
            m_offset = results.DynamicList.HistoryOffset;
            m_baseline = results.DynamicList.UpdateBaseline;
            var items = m_mapper.Map<List<DynamicV2ItemViewModel>>(results.DynamicList.List.ToList());

            foreach (var item in items)
            {
                item.Parent = this;
            }
            if (m_page == 1)
                DynamicItems = new ObservableCollection<DynamicV2ItemViewModel>(items);
            else
            {
                DynamicItems.AddRange(items);
            }
        }

        private async Task<ModuleDynArticles> GetDynArticle()
        {
            if (m_offset == null)
            {
                m_baseline = "0";
            }
            var api = m_dynamicApi.ArticleV2(m_page, m_offset);
            var results = await api.Request();
            if (!results.status)
            {
                throw new CustomizedErrorException(results.message);
            }

            var data = await results.GetData<ModuleDynArticles>();

            if (!data.success)
            {
                throw new CustomizedErrorException(data.message);
            }

            return data.data;
        }

        private void HandleDynamicArticleResults(ModuleDynArticles results)
        {
            CanLoadMore = results.HasMore;
            m_offset = results.Offset;
            m_baseline = results.UpdateBaseline;
            var dynamicItems = results.Items.Select(x => x.ToDynamicItem(this)).ToList();
            DynamicItems = new ObservableCollection<DynamicV2ItemViewModel>(dynamicItems);
        }

        #endregion

        #region Public Methods

        public async void LoadMore()
        {
            if (Loading || !CanLoadMore)
            {
                return;
            }
            if (DynamicItems == null || DynamicItems.Count == 0)
            {
                return;
            }

            await GetDynamicItems(m_page + 1, m_showType);
        }

        public async Task GetDynamicItems(int page = 1, UserDynamicShowType showType = UserDynamicShowType.All)
        {
            var generation = page == 1 ? ++m_feedGeneration : m_feedGeneration;
            try
            {
                CanLoadMore = false;
                Loading = true;
                m_page = page;
                m_showType = showType;
                if (page == 1)
                {
                    m_offset = null;
                    DynamicItems?.Clear();
                }

                switch (showType)
                {
                    case UserDynamicShowType.All:
                        {
                            var results = await m_grpcService.GetDynAll(page: page, offset: m_offset);
                            if (generation != m_feedGeneration) return;
                            HandleDynamicResults(results);
                            break;
                        }
                    case UserDynamicShowType.Video:
                        {
                            var results = await m_grpcService.GetDynVideo(page, m_offset, m_baseline);
                            if (generation != m_feedGeneration) return;
                            HandleDynamicVideoResults(results);
                            break;
                        }
                    case UserDynamicShowType.Season:
                        {
                            var results = await m_grpcService.GetDynVideo(page, m_offset, m_baseline);
                            if (generation != m_feedGeneration) return;
                            HandleDynamicSeasonResults(results);
                            break;
                        }
                    case UserDynamicShowType.Article:
                        {
                            var results = await GetDynArticle();
                            if (generation != m_feedGeneration) return;
                            HandleDynamicArticleResults(results);
                            break;
                        }
                    case UserDynamicShowType.Up:
                        {
                            var mid = SelectedAuthorMid;
                            if (mid <= 0) return;
                            var results = await m_grpcService.GetDynPersonal(mid, page, m_offset);
                            if (generation != m_feedGeneration) return;
                            CanLoadMore = results.HasMore;
                            m_offset = results.Offset;
                            var items = m_contentFilterService.FilterDynamicItems(m_mapper.Map<List<DynamicV2ItemViewModel>>(results.List.ToList()));
                            foreach (var item in items) item.Parent = this;
                            if (page == 1)
                            {
                                DynamicItems = new ObservableCollection<DynamicV2ItemViewModel>(items);
                                MarkAuthorRead(mid);
                            }
                            else DynamicItems.AddRange(items);
                            break;
                        }
                }
            }
            catch (CustomizedErrorException ex)
            {
                NotificationShowExtensions.ShowMessageToast(ex.Message);
                _logger.Error(ex.Message);
            }
            catch (Exception ex)
            {
                var handel = HandelError<UserDynamicAllViewModel>(ex);
                NotificationShowExtensions.ShowMessageToast(handel.message);
            }
            finally
            {
                if (generation == m_feedGeneration) Loading = false;
            }
        }

        #endregion
    }
}
