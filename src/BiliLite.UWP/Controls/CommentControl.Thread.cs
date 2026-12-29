using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using BiliLite.Extensions;
using BiliLite.Extensions.Notifications;
using BiliLite.Models.Common;
using BiliLite.Models.Common.Comment;
using BiliLite.Services;
using BiliLite.ViewModels.Comment;
using CommunityToolkit.WinUI;
using Newtonsoft.Json.Linq;
using Microsoft.Extensions.DependencyInjection;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace BiliLite.Controls
{
    public sealed partial class CommentControl
    {
        private sealed class ReplyPageState
        {
            public Bilibili.Main.Community.Reply.V1.CursorReply Cursor;
            public Bilibili.Pagination.FeedPaginationReply Pagination;
            public int RestPage;
        }

        private readonly Dictionary<long, ReplyPageState> m_replyCursors = new Dictionary<long, ReplyPageState>();
        private bool m_threadHotSort;
        private int m_threadGeneration;

        // A Pivot realizes adjacent pages during a live swipe. Keep the thread's
        // data and position, but wait until selection before laying out its replies.
        private Pivot m_threadPivot;
        private PivotItem m_threadItem;

        private void ObserveThreadPage()
        {
            if (m_viewModel.DetailRoot == null) return;
            if (m_threadPivot == null)
            {
                m_threadItem = this.FindAscendant<PivotItem>();
                m_threadPivot = m_threadItem?.FindAscendant<Pivot>();
                if (m_threadPivot != null) m_threadPivot.SelectionChanged += ThreadPageChanged;
            }
            UpdateThreadVisibility();
        }

        private void ThreadPageChanged(object sender, SelectionChangedEventArgs e) => UpdateThreadVisibility();

        private void UpdateThreadVisibility()
        {
            var selected = m_threadPivot == null || m_threadPivot.SelectedItem == m_threadItem ||
                (m_threadPivot.SelectedIndex >= 0 && m_threadPivot.ContainerFromIndex(m_threadPivot.SelectedIndex) == m_threadItem);
            ThreadPanel.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        }

        private void DetachThreadPage()
        {
            if (m_threadPivot != null) m_threadPivot.SelectionChanged -= ThreadPageChanged;
            m_threadPivot = null;
            m_threadItem = null;
            ThreadPanel.Visibility = Visibility.Collapsed;
        }

        private void CloseThread()
        {
            m_threadGeneration++;
            var root = m_viewModel.DetailRoot;
            if (root != null) { root.IsThreadRoot = false; root.ShowReplyBtn = false; root.ShowReplies = false; }
            DetachThreadPage();
            CommentsRefresh.Visibility = Visibility.Visible;
            BtnOpenSendComment.Visibility = Visibility.Visible;
            m_viewModel.DetailRoot = null;
            ThreadReplies.ItemsSource = null;
        }

        private void CloseThread_Click(object sender, RoutedEventArgs e) => CloseThread();

        private async Task LocateNotificationThreadAsync(long rootId, long target)
        {
            var context = m_loadCommentInfo;
            var generation = m_commentGeneration;
            var threadGeneration = m_threadGeneration;
            try
            {
                var root = m_viewModel.Comments?.FirstOrDefault(x => x.RpId == rootId);
                if (root == null)
                {
                    var user = new BiliLite.gRPC.Api.GrpcBiliUserInfo(SettingService.Account.AccessKey,
                        SettingService.Account.UserID, SettingService.Account.GetLoginAppKeySecret().Appkey);
                    var request = new Bilibili.Main.Community.Reply.V1.ReplyInfoReq { Rpid = rootId };
                    var result = await BiliLite.gRPC.Api.GrpcRequest.Instance.SendMessage(
                        "https://app.bilibili.com/bilibili.main.community.reply.v1.Reply/ReplyInfo", request, user);
                    if (result.status)
                    {
                        var info = Bilibili.Main.Community.Reply.V1.ReplyInfoReply.Parser.ParseFrom(result.results).Reply;
                        if (info != null && info.Id != 0 && info.Root == 0) root = MapLocatedReply(info);
                        else if (info != null && info.Root > 0)
                        {
                            if (target == 0) target = info.Id;
                            rootId = info.Root;
                        }
                    }
                }
                if (root?.Member?.HasAvatar != true)
                {
                    var rest = await m_commentApi.Reply(context.Oid, rootId.ToString(), 1, context.CommentMode).Request();
                    if (rest.status)
                    {
                        var data = JObject.Parse(rest.results);
                        var dto = data["data"]?["root"]?.ToObject<CommentItem>();
                        if (dto != null && (root == null || dto.Member?.HasAvatar == true))
                            root = m_mapper.Map<CommentViewModel>(dto);
                    }
                }
                if (context != m_loadCommentInfo || generation != m_commentGeneration || threadGeneration != m_threadGeneration) return;
                if (root == null) { NotificationShowExtensions.ShowMessageToast("无法定位该评论，可能已删除"); return; }
                await OpenThread(root, target == root.RpId ? 0 : target);
            }
            catch (Exception ex)
            {
                _logger.Warn("定位通知评论失败", ex);
                if (generation == m_commentGeneration) NotificationShowExtensions.ShowMessageToast("定位评论失败");
            }
        }

        private async Task OpenThread(CommentViewModel root, long target = 0)
        {
            if (root == null || m_loadCommentInfo == null) return;
            if (m_viewModel.DetailRoot != root) CloseThread();
            var generation = ++m_threadGeneration;
            m_threadHotSort = false;
            ThreadSortButton.Content = "按时间";
            root.IsThreadRoot = true;
            root.IsExpanded = true;
            root.ShowReplies = false;
            root.ShowReplyBtn = true;
            root.ShowReplyBox = false;
            root.Replies = new ObservableCollection<CommentViewModel>();
            root.ShowReplyMore = false;
            m_replyCursors.Remove(root.RpId);
            m_viewModel.DetailRoot = root;
            m_viewModel.DetailReplyCount = $"相关回复 共{root.Rcount}条";
            ThreadReplies.ItemsSource = root.Replies;
            CommentsRefresh.Visibility = Visibility.Collapsed;
            ObserveThreadPage();
            BtnOpenSendComment.Visibility = Visibility.Collapsed;
            App.ServiceProvider.GetRequiredService<ThemeService>().PrepareTypographyBranch(ThreadPanel);
            await GetReply(root, target);
            if (generation != m_threadGeneration) return;
            if (target > 0)
            {
                var selected = root.Replies.FirstOrDefault(x => x.RpId == target);
                if (selected != null)
                {
                    selected.IsLocatedReply = true;
                    await Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => {
                        if (generation != m_threadGeneration) return;
                        ThreadReplies.ScrollIntoView(selected, ScrollIntoViewAlignment.Leading);
                        ThreadReplies.UpdateLayout();
                        (ThreadReplies.ContainerFromItem(selected) as FrameworkElement)?.StartBringIntoView(
                            new BringIntoViewOptions { VerticalAlignmentRatio = 0.25, AnimationDesired = true });
                    });
                }
            }
        }

        private async void HotReply_ItemClick(object sender, ItemClickEventArgs e)
        {
            var target = e.ClickedItem is HotReply hot ? hot.RpId : (e.ClickedItem as CommentViewModel)?.RpId ?? 0;
            var root = (sender as FrameworkElement)?.DataContext as CommentViewModel;
            if (root == null && e.ClickedItem is CommentViewModel reply)
                root = m_viewModel.Comments.FirstOrDefault(x => x.RpId == reply.Root);
            await OpenThread(root, target);
        }

        private async void ThreadSort_Click(object sender, RoutedEventArgs e)
        {
            var root = m_viewModel.DetailRoot;
            if (root == null || root.ShowLoading) return;
            m_threadHotSort = !m_threadHotSort;
            ThreadSortButton.Content = m_threadHotSort ? "按热度" : "按时间";
            root.Replies.Clear();
            m_replyCursors.Remove(root.RpId);
            await GetReply(root);
        }

        private async void ThreadLoadMore_Click(object sender, RoutedEventArgs e)
        {
            var root = m_viewModel.DetailRoot;
            if (root != null && root.ShowReplyMore) await GetReply(root);
        }

        private async void CommentsPullRequested(Microsoft.UI.Xaml.Controls.RefreshContainer sender, Microsoft.UI.Xaml.Controls.RefreshRequestedEventArgs args)
        {
            await PullToRefresh.RunAsync(sender, args, async () => {
                if (!m_viewModel.Loading && m_loadCommentInfo != null)
                    await LoadCommentAsync(m_loadCommentInfo, m_disableShowPicture);
            });
        }

        private async void ThreadPullRequested(Microsoft.UI.Xaml.Controls.RefreshContainer sender, Microsoft.UI.Xaml.Controls.RefreshRequestedEventArgs args)
        {
            await PullToRefresh.RunAsync(sender, args, async () => {
                var root = m_viewModel.DetailRoot;
                if (root == null || root.ShowLoading) return;
                root.Replies.Clear();
                m_replyCursors.Remove(root.RpId);
                await GetReply(root);
            });
        }

        private async void ThreadPrevious_Click(object sender, RoutedEventArgs e)
        {
            var root = m_viewModel.DetailRoot;
            if (root != null) await GetReply(root, previous: true);
        }

        private async void BtnPreviousReply_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is CommentViewModel root) await GetReply(root, previous: true);
        }

        private async Task GetReply(CommentViewModel root, long target = 0, bool previous = false)
        {
            if (root == null || root.ShowLoading || m_loadCommentInfo == null) return;
            root.ShowLoading = true;
            root.ReplyLoadFailed = false;
            root.ShowReplyMore = false;
            try { await LoadThreadPage(root, target, previous); }
            catch (Exception ex)
            {
                _logger.Error("加载回复详情失败", ex);
                if (m_viewModel.DetailRoot == root)
                {
                    root.ReplyLoadFailed = true;
                    root.ShowReplyMore = true;
                    NotificationShowExtensions.ShowMessageToast("回复加载失败，可点击重试：" + ex.Message);
                }
            }
            finally { root.ShowLoading = false; }
        }

        private async Task LoadThreadPage(CommentViewModel root, long target, bool previous)
        {
            var context = m_loadCommentInfo;
            var generation = m_threadGeneration;
            bool IsCurrent() => context == m_loadCommentInfo && generation == m_threadGeneration;
            m_replyCursors.TryGetValue(root.RpId, out var page);
            root.Replies ??= new ObservableCollection<CommentViewModel>();
            if (page?.RestPage > 0)
            {
                await LoadRestThreadPage(root, page, context, IsCurrent);
                return;
            }

            var offset = previous ? page?.Pagination?.PrevOffset : page?.Pagination?.NextOffset;
            var request = new Bilibili.Main.Community.Reply.V1.DetailListReq {
                Oid = long.Parse(context.Oid), Type = context.CommentMode, Root = root.RpId, Rpid = target,
                Scene = Bilibili.Main.Community.Reply.V1.DetailListScene.Reply,
                Mode = (Bilibili.Main.Community.Reply.V1.Mode)(m_threadHotSort ? 3 : 2)
            };
            if (!string.IsNullOrEmpty(offset)) request.Pagination = new Bilibili.Pagination.FeedPagination { Offset = offset };
            else if (page?.Cursor != null)
                request.Cursor = new Bilibili.Main.Community.Reply.V1.CursorReq {
                    Next = previous ? page.Cursor.Prev : page.Cursor.Next, Mode = request.Mode
                };
            var user = new BiliLite.gRPC.Api.GrpcBiliUserInfo(SettingService.Account.AccessKey,
                SettingService.Account.UserID, SettingService.Account.GetLoginAppKeySecret().Appkey);
            var result = await BiliLite.gRPC.Api.GrpcRequest.Instance.SendMessage(
                "https://app.bilibili.com/bilibili.main.community.reply.v1.Reply/DetailList", request, user);
            if (!IsCurrent()) return;
            if (!result.status)
            {
                page = new ReplyPageState { RestPage = 1 };
                m_replyCursors[root.RpId] = page;
                await LoadRestThreadPage(root, page, context, IsCurrent);
                return;
            }
            var response = Bilibili.Main.Community.Reply.V1.DetailListReply.Parser.ParseFrom(result.results);
            var replies = response.Root?.Replies.Select(MapLocatedReply).ToList() ?? new List<CommentViewModel>();
            var oldCount = root.Replies.Count;
            MergeThreadReplies(root, replies, previous);
            root.Rcount = Math.Max(root.Rcount, (int)(response.Root?.Count ?? 0));
            if (page == null) page = new ReplyPageState { Cursor = response.Cursor, Pagination = response.PaginationReply };
            else if (previous)
            {
                if (page.Cursor != null && response.Cursor != null) { page.Cursor.Prev = response.Cursor.Prev; page.Cursor.IsBegin = response.Cursor.IsBegin; }
                if (response.PaginationReply != null) { page.Pagination ??= new Bilibili.Pagination.FeedPaginationReply(); page.Pagination.PrevOffset = response.PaginationReply.PrevOffset; }
            }
            else
            {
                if (page.Cursor != null && response.Cursor != null) { page.Cursor.Next = response.Cursor.Next; page.Cursor.IsEnd = response.Cursor.IsEnd; }
                if (response.PaginationReply != null) { page.Pagination ??= new Bilibili.Pagination.FeedPaginationReply(); page.Pagination.NextOffset = response.PaginationReply.NextOffset; }
            }
            m_replyCursors[root.RpId] = page;
            root.ShowReplyPrevious = page.Cursor?.IsBegin == false;
            root.ShowReplyMore = page.Cursor?.IsEnd == false || !string.IsNullOrEmpty(page.Pagination?.NextOffset);
            _logger.Debug($"回复详情：root={root.RpId}, target={target}, total={root.Rcount}, received={replies.Count}, loaded={root.Replies.Count}, more={root.ShowReplyMore}");
            // Some DetailList responses contain only the located preview and no usable page cursor.
            // Continue with the complete root thread rather than declaring that preview to be the whole thread.
            if ((!root.ShowReplyMore && !root.ShowReplyPrevious && root.Replies.Count < root.Rcount) ||
                (page != null && target == 0 && root.Replies.Count == oldCount && root.Rcount > root.Replies.Count))
            {
                page.RestPage = 1;
                root.ShowReplyPrevious = false;
                await LoadRestThreadPage(root, page, context, IsCurrent);
            }
            UpdateThreadHeader(root);
        }

        private void MergeThreadReplies(CommentViewModel root, IEnumerable<CommentViewModel> replies, bool previous)
        {
            var existing = new HashSet<long>(root.Replies.Select(x => x.RpId));
            var fresh = replies.Where(x => existing.Add(x.RpId)).ToList();
            if (previous) for (int i = fresh.Count - 1; i >= 0; i--) root.Replies.Insert(0, fresh[i]);
            else foreach (var reply in fresh) root.Replies.Add(reply);
        }

        private async Task LoadRestThreadPage(CommentViewModel root, ReplyPageState page,
            BiliLite.Models.Common.Comment.LoadCommentInfo context, Func<bool> isCurrent)
        {
            var result = await m_commentApi.Reply(context.Oid, root.RpId.ToString(), page.RestPage, context.CommentMode).Request();
            if (!isCurrent()) return;
            if (!result.status) throw new Exception(result.message);
            var json = JObject.Parse(result.results);
            if (json.Value<int>("code") != 0) throw new Exception(json.Value<string>("message"));
            var data = json["data"];
            var replies = (data?["replies"] as JArray)?.ToObject<List<CommentItem>>() ?? new List<CommentItem>();
            MergeThreadReplies(root, replies.Select(x => m_mapper.Map<CommentViewModel>(x)), false);
            root.Rcount = Math.Max(root.Rcount, data?["page"]?.Value<int>("count") ?? 0);
            page.RestPage++;
            root.ShowReplyPrevious = false;
            root.ShowReplyMore = replies.Count > 0 && (page.RestPage - 1) * 30 < root.Rcount;
            // Keep a located reply in its chronological position while missing pages arrive.
            var ordered = (m_threadHotSort ? root.Replies.OrderByDescending(x => x.Like).ThenBy(x => x.Ctime) : root.Replies.OrderBy(x => x.Ctime).ThenBy(x => x.RpId)).ToList();
            for (int i = 0; i < ordered.Count; i++)
                if (!ReferenceEquals(root.Replies[i], ordered[i])) root.Replies.Move(root.Replies.IndexOf(ordered[i]), i);
            UpdateThreadHeader(root);
        }

        private void UpdateThreadHeader(CommentViewModel root)
        {
            if (m_viewModel.DetailRoot != root) return;
            m_viewModel.DetailReplyCount = $"相关回复 共{root.Rcount}条";
            ThreadPrevious.Visibility = root.ShowReplyPrevious ? Visibility.Visible : Visibility.Collapsed;
        }

        private CommentViewModel MapLocatedReply(Bilibili.Main.Community.Reply.V1.ReplyInfo reply)
        {
            var emotes = new JObject();
            if (reply.Content != null)
                foreach (var emote in reply.Content.Emote) emotes[emote.Key] = new JObject { ["url"] = emote.Value.Url, ["meta"] = new JObject { ["size"] = 1 } };
            var basic = reply.MemberV2?.Basic;
            var name = !string.IsNullOrWhiteSpace(basic?.Name) ? basic.Name : reply.Member?.Name;
            var face = !string.IsNullOrWhiteSpace(basic?.Face) ? basic.Face : reply.Member?.Face;
            var dto = new CommentItem {
                RpId = reply.Id, RpidStr = reply.Id.ToString(), Root = reply.Root, Parent = reply.Parent,
                Oid = reply.Oid, Type = (int)reply.Type, Mid = reply.Mid, Ctime = reply.Ctime, Like = (int)reply.Like,
                Count = (int)Math.Min(reply.Count, int.MaxValue), Rcount = (int)Math.Min(reply.Count, int.MaxValue),
                Member = new CommentMemberModel { Mid = reply.Mid.ToString(), Uname = string.IsNullOrWhiteSpace(name) ? "用户" : name, Avatar = face,
                    LevelInfo = new CommentMemberModel { CurrentLevel = (int)(basic?.Level ?? reply.Member?.Level ?? 0) },
                    Vip = new CommentMemberModel { VipType = (int)(reply.MemberV2?.Vip?.Type ?? reply.Member?.VipType ?? 0) } },
                Content = new CommentContentModel { Message = reply.Content?.Message ?? "", Emote = emotes,
                    Pictures = reply.Content?.Pictures.Select(x => JObject.FromObject(new { img_src=x.ImgSrc, img_width=x.ImgWidth, img_height=x.ImgHeight }).ToObject<NotePicture>()).ToList() ?? new List<NotePicture>() },
                ReplyControl = new CommentReplyControlModel { Location = reply.ReplyControl?.Location }, UpAction = new CommentUPActionModel()
            };
            return m_mapper.Map<CommentViewModel>(dto);
        }

    }
}
