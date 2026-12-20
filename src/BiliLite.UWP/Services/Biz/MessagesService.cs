using AutoMapper;
using Bilibili.App.Dynamic.V2;
using BiliLite.Extensions;
using BiliLite.Extensions.Notifications;
using BiliLite.Models.Attributes;
using BiliLite.Models.Common;
using BiliLite.Models.Common.Msg;
using BiliLite.Models.Common.Msg.MsgContent;
using BiliLite.Models.Common.UserDynamic;
using BiliLite.Models.Exceptions;
using BiliLite.Models.Requests;
using BiliLite.Models.Requests.Api;
using BiliLite.Models.Requests.Api.User;
using BiliLite.Modules;
using BiliLite.ViewModels.Messages;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

namespace BiliLite.Services.Biz
{
    [RegisterTransientService]
    public class MessagesService : BaseBizService
    {
        private readonly MessageApi m_messageApi;
        private readonly CommentApi m_commentApi;
        private readonly IMapper m_mapper;
        private static readonly ILogger _logger = GlobalLogger.FromCurrentType();
        private string m_selfFace;
        private readonly string m_selfDevId;
        private long m_selfId;
        private readonly Dictionary<long, UserInfo> m_userCards = new Dictionary<long, UserInfo>();
        private readonly Dictionary<(int Type, string Id), ChatHistory> m_chatHistory = new Dictionary<(int, string), ChatHistory>();
        private int m_chatRequestVersion;

        private sealed class ChatHistory
        {
            public ObservableCollection<ChatMessage> Messages { get; set; }
            public string FirstSeqno { get; set; }
            public string LastSeqno { get; set; }
            public bool HasMore { get; set; }
            public DateTime UpdatedAt { get; set; }
        }

        public MessagesService(IMapper mapper)
        {
            m_mapper = mapper;
            m_selfDevId =
                SettingService.GetValue(SettingConstants.Account.MESSAGE_DEVICE_ID, Guid.NewGuid().ToString());
            m_messageApi = new MessageApi();
            m_commentApi = new CommentApi();
            m_selfId = SettingService.Account.UserID;
            try { m_selfFace = SettingService.Account.Profile?.face; }
            catch { m_selfFace = null; }
        }

        private async Task<List<UserInfo>> GetUserList(List<long> userIdList)
        {
            var missing = userIdList.Append(m_selfId).Where(id => id > 0 && !m_userCards.ContainsKey(id)).Distinct().ToList();
            if (missing.Count > 0)
            {
                var results = await m_messageApi.UserList(missing).Request();
                if (!results.status) throw new CustomizedErrorException(results.message);
                var data = await results.GetData<JObject>();
                if (data == null || !data.success) throw new CustomizedErrorException(data?.message ?? "用户信息加载失败");

                foreach (var id in missing)
                {
                    var card = data.data?[id.ToString()]?.ToObject<UserInfo>();
                    if (card != null) m_userCards[id] = card;
                }
            }
            if (m_userCards.TryGetValue(m_selfId, out var self)) m_selfFace = self.Face;
            return userIdList.Distinct().Where(m_userCards.ContainsKey).Select(id => m_userCards[id]).ToList();
        }

        private List<ChatContextViewModel> ConstructChatContexts(BiliMessageSessionResponse sessionResponse, List<UserInfo> UserList)
        {
            var chatContexts = m_mapper.Map<List<ChatContextViewModel>>(sessionResponse.SessionList);
            var chatContextsDict = chatContexts.Where(x => x.Type == 1).GroupBy(x => x.ChatContextId).ToDictionary(x => x.Key, x => x.First());

            foreach (var userInfo in UserList)
            {
                if (!chatContextsDict.TryGetValue(userInfo.Mid.ToString(), out var context)) continue;
                context.Cover = userInfo.Face;
                context.Title = userInfo.Name;
            }

            return chatContexts;
        }

        public async Task<List<ChatContextViewModel>> GetChatContexts(MessagesViewModel viewModel,
            bool loadMore = false)
        {
            if (viewModel.ChatContextLoading) return new List<ChatContextViewModel>();
            viewModel.ChatContextLoading = true;
            viewModel.HasMoreContexts = false;
            try
            {
                var api = m_messageApi.MessageSessions();
                if (loadMore && viewModel.ChatContexts?.Any() == true)
                {
                    api = m_messageApi.MessageSessions(endTime: viewModel.ChatContexts.Last().Time);
                }
                var results = await api.Request();
                if (!results.status)
                    throw new CustomizedErrorException(results.message);
                var data = await results.GetData<BiliMessageSessionResponse>();
                if (!data.success)
                    throw new CustomizedErrorException(data.message);
                var userIdList = data.data.SessionList
                    .Where(x => x.SessionType == 1 && x.SystemMsgType == 0)
                    .Select(x => x.TalkerId).ToList();
                var userList = await GetUserList(userIdList);
                var chatContexts = await Task.Run(() => ConstructChatContexts(data.data, userList));
                if (loadMore && viewModel.ChatContexts?.Any() == true)
                {
                    var existing = new HashSet<(int, string)>(viewModel.ChatContexts.Select(x => (x.Type, x.ChatContextId)));
                    viewModel.ChatContexts.AddRange(chatContexts.Where(x => existing.Add((x.Type, x.ChatContextId))).ToList());
                }
                else
                {
                    viewModel.ChatContexts = new ObservableCollection<ChatContextViewModel>(chatContexts);
                }
                viewModel.HasMoreContexts = data.data.HasMore == 1;
                return chatContexts;
            }
            catch (Exception ex)
            {
                HandleError(ex);
                return new List<ChatContextViewModel>();
            }
            finally
            {
                viewModel.ChatContextLoading = false;
            }
        }

        public bool IsCurrentChat(MessagesViewModel viewModel, ChatContextViewModel chatContext)
            => chatContext != null && viewModel.SelectedChatContext is ChatContextViewModel selected &&
               selected.ChatContextId == chatContext.ChatContextId && selected.Type == chatContext.Type &&
               m_selfId == SettingService.Account.UserID;

        private static void ApplyHistory(MessagesViewModel viewModel, ChatHistory history)
        {
            viewModel.ChatMessages = history.Messages;
            viewModel.LastMsgId = history.FirstSeqno;
            viewModel.NewMsgId = history.LastSeqno;
            viewModel.HasMoreMessages = history.HasMore;
        }

        public async Task<List<ChatMessage>> GetChatMessages(MessagesViewModel viewModel, ChatContextViewModel chatContext,
            bool loadMore = false, bool preferCache = false)
        {
            if (!IsCurrentChat(viewModel, chatContext)) return new List<ChatMessage>();
            if (loadMore && (viewModel.ChatMessagesLoading || !viewModel.HasMoreMessages)) return new List<ChatMessage>();

            var key = (chatContext.Type, chatContext.ChatContextId);
            var version = ++m_chatRequestVersion;
            m_chatHistory.TryGetValue(key, out var cached);
            if (!loadMore)
            {
                ApplyHistory(viewModel, cached ?? new ChatHistory { Messages = new ObservableCollection<ChatMessage>() });
                if (preferCache && cached != null && chatContext.UnreadMsgCount == 0 &&
                    (DateTime.UtcNow - cached.UpdatedAt).TotalSeconds < 60)
                {
                    viewModel.ChatMessagesLoading = false;
                    return cached.Messages.ToList();
                }
            }

            viewModel.ChatMessagesLoading = true;
            try
            {
                var api = m_messageApi.SessionMsgs(chatContext.ChatContextId, chatContext.Type);
                if (loadMore && cached?.Messages.Count > 0)
                    api = m_messageApi.SessionMsgs(chatContext.ChatContextId, chatContext.Type, beginSeqno: "0", endSeqno: cached.FirstSeqno);

                var result = await api.Request();
                if (!result.status) throw new CustomizedErrorException(result.message);
                var data = await result.GetData<BiliSessionMessagesResponse>();
                if (data == null || !data.success) throw new CustomizedErrorException(data?.message ?? "加载私信失败");

                var selfId = m_selfId.ToString();
                var selfFace = m_selfFace;
                var chatMessages = await Task.Run(() =>
                {
                    var messages = new List<ChatMessage>();
                    foreach (var message in data.data.Messages ?? new List<BiliSessionPrivateMessage>())
                    {
                        if (message.SysCancel || message.MsgType == ChatMsgType.SystemRevoke) continue;
                        try
                        {
                            var chatMessage = m_mapper.Map<ChatMessage>(message);
                            if (chatMessage.UserId == chatContext.ChatContextId)
                            {
                                chatMessage.Face = chatContext.Cover;
                                chatMessage.UserName = chatContext.Title;
                            }
                            if (chatMessage.UserId == selfId)
                            {
                                chatMessage.IsSelf = true;
                                chatMessage.Face = selfFace;
                                chatMessage.RevokeCommand = new RelayCommand<ChatMessage>(CommandRevoke);
                            }
                            chatMessage.ImageCommand = new RelayCommand<object>(OpenImage);
                            chatMessage.NotificationActionCommand = new RelayCommand<object>(NotificationMsgDoAction);
                            chatMessage.UpdateContent();
                            messages.Add(chatMessage);
                        }
                        catch (Exception ex) { _logger.Warn("私信解析失败", ex); }
                    }
                    messages.Reverse();
                    return messages;
                });

                if (version != m_chatRequestVersion || !IsCurrentChat(viewModel, chatContext)) return new List<ChatMessage>();

                var allMessages = loadMore && cached != null
                    ? chatMessages.Concat(cached.Messages).GroupBy(x => x.ChatMessageId).Select(x => x.First())
                    : chatMessages;
                var history = new ChatHistory
                {
                    Messages = new ObservableCollection<ChatMessage>(allMessages),
                    FirstSeqno = data.data.MinSeqno.ToString(),
                    LastSeqno = loadMore && cached != null ? cached.LastSeqno : data.data.MaxSeqno.ToString(),
                    HasMore = data.data.HasMore,
                    UpdatedAt = DateTime.UtcNow,
                };
                m_chatHistory[key] = history;
                if (m_chatHistory.Count > 12)
                {
                    var oldest = m_chatHistory.Where(entry => entry.Key != key).OrderBy(entry => entry.Value.UpdatedAt).First();
                    m_chatHistory.Remove(oldest.Key);
                }
                ApplyHistory(viewModel, history);
                _logger.Debug($"私信加载 {chatMessages.Count} 条，类型: {string.Join(", ", chatMessages.GroupBy(item => item.MsgType).Select(group => $"{(int)group.Key}:{group.Count()}"))}");
                return chatMessages;
            }
            catch (Exception ex)
            {
                if (version == m_chatRequestVersion && IsCurrentChat(viewModel, chatContext)) HandleError(ex);
                return new List<ChatMessage>();
            }
            finally
            {
                if (version == m_chatRequestVersion && IsCurrentChat(viewModel, chatContext))
                    viewModel.ChatMessagesLoading = false;
            }
        }

        public async Task SetReaded(MessagesViewModel viewModel, ChatContextViewModel chatContext)
        {
            if (!IsCurrentChat(viewModel, chatContext) || chatContext.UnreadMsgCount == 0 || string.IsNullOrWhiteSpace(viewModel.NewMsgId) || viewModel.NewMsgId == "0") return;
            var seqno = viewModel.NewMsgId;
            try
            {
                var api = m_messageApi.UpdateAck(chatContext.ChatContextId, chatContext.Type, seqno);
                var results = await api.Request();
                if (!results.status)
                    throw new CustomizedErrorException(results.message);
                chatContext.UnreadMsgCount = 0;
                _ = RefreshUnreadAsync(viewModel);
            }
            catch (Exception ex)
            {
                HandleError(ex);
            }
        }

        public async Task<ChatMessage> SendTextMsg(MessagesViewModel viewModel, ChatContextViewModel chatContext, string text)
        {
            var message = new TextChatMessageContent()
            {
                Content = text,
            };
            var chatMessage = await SendMessageAsync(viewModel, chatContext, message, 1);
            viewModel.ChatMessageInput = "";
            return chatMessage;
        }

        public async Task<ChatMessage> SendImageMsg(MessagesViewModel viewModel, ChatContextViewModel chatContext, UploadFileInfo fileInfo)
        {
            var imageResult = await UploadImage(fileInfo);

            var message = new ImageChatMessageContent()
            {
                Url = imageResult.ImageUrl,
                Height = imageResult.ImageHeight,
                Width = imageResult.ImageWidth,
                Size = imageResult.ImgSize,
                Original = 1,
                ImageType = fileInfo.FileName.GetImageTypeFromFileName(),
            };
            var chatMessage = await SendMessageAsync(viewModel, chatContext, message, 2);
            chatMessage.ImageCommand = new RelayCommand<object>(OpenImage);
            return chatMessage;
        }

        public async Task<ChatMessage> RevokeMsg(MessagesViewModel viewModel, ChatContextViewModel chatContext, string chatMessageId)
        {
            var message = chatMessageId;
            return await SendMessageAsync(viewModel, chatContext, message, 5);
        }

        public async Task<List<ReplyMeMessageViewModel>> GetReplyMeMsgs(MessagesViewModel viewModel, bool loadMore = false)
        {
            if (viewModel.ReplyMeLoading) return new List<ReplyMeMessageViewModel>();
            viewModel.ReplyMeLoading = true;
            try
            {
                var api = m_messageApi.ReplyMe(null, null);
                if (loadMore)
                {
                    api = m_messageApi.ReplyMe(viewModel.ReplyMeCurseId, viewModel.ReplyMeCurseTime);
                }
                var results = await api.Request();
                if (!results.status)
                    throw new CustomizedErrorException(results.message);
                var data = await results.GetData<BiliReplyMeResponse>();
                if (!data.success)
                    throw new CustomizedErrorException(data.message);

                var messages = m_mapper.Map<List<ReplyMeMessageViewModel>>(data.data.Items);
                if (!loadMore)
                    viewModel.ReplyMeMessages = new ObservableCollection<ReplyMeMessageViewModel>(messages);
                else
                {
                    viewModel.ReplyMeMessages.AddRange(messages);
                }

                viewModel.HasMoreReplyMe = !data.data.Cursor.IsEnd;
                viewModel.ReplyMeCurseId = data.data.Cursor.Id;
                viewModel.ReplyMeCurseTime = data.data.Cursor.Time;
                viewModel.ReplyUpdatedAt = DateTime.UtcNow;
                _ = RefreshUnreadAsync(viewModel);
                return messages;
            }
            catch (Exception ex)
            {
                HandleError(ex);
                return new List<ReplyMeMessageViewModel>();
            }
            finally
            {
                viewModel.ReplyMeLoading = false;
            }
        }

        private async Task<JObject> GetNotificationData(ApiModel api)
        {
            var result = await api.Request();
            if (!result.status) return null;
            var response = await result.GetData<JObject>();
            return response.success ? response.data : null;
        }

        private static int GetUnreadCount(JObject data, params string[] keys)
            => (int)Math.Min(int.MaxValue, keys.Sum(key => Math.Max(0, data.Value<long?>(key) ?? 0)));

        public async Task MarkAllReadAsync(MessagesViewModel viewModel)
        {
            if (viewModel.MarkAllReadLoading || !SettingService.Account.Logined) return;
            viewModel.MarkAllReadLoading = true;
            var account = SettingService.Account.UserID;
            try
            {
                var notifications = new[]
                {
                    GetNotificationData(m_messageApi.ReplyMe(null, null)),
                    GetNotificationData(m_messageApi.NotificationFeed(false, null, null)),
                    GetNotificationData(m_messageApi.NotificationFeed(true, null, null))
                };
                var privateRead = ClearPrivateUnreadAsync();
                var systemRead = ClearSystemUnreadAsync();
                await Task.WhenAll(notifications.Cast<Task>().Append(privateRead).Append(systemRead));
                if (SettingService.Account.UserID != account) return;
                if (await privateRead && viewModel.ChatContexts != null)
                    foreach (var context in viewModel.ChatContexts) context.UnreadMsgCount = 0;
                viewModel.ReplyUpdatedAt = viewModel.AtUpdatedAt = viewModel.LikeUpdatedAt = DateTime.MinValue;
                await RefreshUnreadAsync(viewModel);
                var complete = notifications.All(task => task.Result != null) && await privateRead && await systemRead && viewModel.UnreadCount == 0;
                NotificationShowExtensions.ShowMessageToast(complete ? "消息已读状态已更新" : "部分消息已读失败，请重试");
            }
            catch (Exception ex) { HandleError(ex); }
            finally { viewModel.MarkAllReadLoading = false; }
        }

        private async Task<bool> ClearSystemUnreadAsync()
        {
            var result = await m_messageApi.SystemNotifications().Request();
            if (!result.status) return false;
            var response = await result.GetData<JArray>();
            if (response?.success != true) return false;
            var cursor = response.data?.FirstOrDefault()?.Value<long?>("cursor") ?? 0;
            if (cursor == 0) return true;
            var ack = await m_messageApi.ReadSystemNotifications(cursor).Request();
            return ack.status && (await ack.GetData<JToken>())?.success == true;
        }

        private async Task<bool> ClearPrivateUnreadAsync()
        {
            var user = new BiliLite.gRPC.Api.GrpcBiliUserInfo(SettingService.Account.AccessKey,
                SettingService.Account.UserID, SettingService.Account.GetLoginAppKeySecret().Appkey);
            var success = true;
            foreach (var pageType in new[] { 1, 2, 3, 5 })
            {
                var result = await BiliLite.gRPC.Api.GrpcRequest.Instance.SendMessage(
                    "https://app.bilibili.com/bilibili.app.im.v1.im/ClearUnread",
                    new Bilibili.App.Im.V1.ClearUnreadReq { PageType = pageType }, user);
                // ClearUnread has an empty acknowledgement; a valid empty gRPC frame is success.
                success &= result.statusCode == 200 &&
                    (result.grpcStatus == "0" || string.IsNullOrEmpty(result.grpcStatus)) &&
                    (result.status || (result.dataLength == 5 && result.frameLength == 0));
            }
            return success;
        }

        public async Task RefreshUnreadAsync(MessagesViewModel viewModel)
        {
            if (!SettingService.Account.Logined)
            {
                viewModel.ResetUnreadCounts();
                return;
            }
            if (viewModel.UnreadLoading)
            {
                viewModel.UnreadRefreshPending = true;
                return;
            }
            viewModel.UnreadLoading = true;
            var account = SettingService.Account.UserID;
            try
            {
                do
                {
                    viewModel.UnreadRefreshPending = false;
                    var feedTask = GetNotificationData(m_messageApi.NotificationUnread());
                    var privateTask = GetNotificationData(m_messageApi.PrivateMessageUnread());
                    await Task.WhenAll(feedTask, privateTask);
                    var feed = await feedTask;
                    var chat = await privateTask;
                    if (!SettingService.Account.Logined || SettingService.Account.UserID != account) return;
                    if (feed != null)
                    {
                        viewModel.ReplyUnreadCount = GetUnreadCount(feed, "reply");
                        viewModel.AtUnreadCount = GetUnreadCount(feed, "at");
                        viewModel.LikeUnreadCount = GetUnreadCount(feed, "like");
                        viewModel.SystemUnreadCount = GetUnreadCount(feed, "sys_msg");
                    }
                    if (chat != null)
                        viewModel.PrivateUnreadCount = GetUnreadCount(chat, "follow_unread", "unfollow_unread",
                            "unfollow_push_msg", "biz_msg_follow_unread", "biz_msg_unfollow_unread", "custom_unread");
                    viewModel.UpdateUnreadTotal();
                } while (viewModel.UnreadRefreshPending);
            }
            catch (Exception ex) { _logger.Debug($"获取未读消息数失败: {ex.Message}"); }
            finally { viewModel.UnreadLoading = false; }
        }

        public async Task GetNotificationsAsync(MessagesViewModel viewModel, bool likes, bool more = false)
        {
            if (likes ? viewModel.LikeLoading : viewModel.AtLoading) return;
            if (likes) viewModel.LikeLoading = true;
            else viewModel.AtLoading = true;
            try
            {
                var cursorId = likes ? viewModel.LikeCursorId : viewModel.AtCursorId;
                var cursorTime = likes ? viewModel.LikeCursorTime : viewModel.AtCursorTime;
                var data = await GetNotificationData(m_messageApi.NotificationFeed(likes,
                    more ? cursorId : null, more ? cursorTime : null));
                if (data == null) throw new CustomizedErrorException("消息加载失败");
                var page = likes ? data["total"] : data;
                var messages = new List<ReplyMeMessageViewModel>();
                IEnumerable<JToken> items = page?["items"]?.Children() ?? Enumerable.Empty<JToken>();
                if (likes && !more)
                    items = (data["latest"]?["items"]?.Children() ?? Enumerable.Empty<JToken>()).Concat(items);
                foreach (var item in items)
                {
                    var content = item["item"];
                    if (content == null) continue;
                    var user = likes ? item["users"]?.FirstOrDefault() : item["user"];
                    var count = item.Value<int?>("counts") ?? 1;
                    var time = item.Value<long?>(likes ? "like_time" : "at_time") ?? 0;
                    messages.Add(new ReplyMeMessageViewModel
                    {
                        Id = item.Value<long?>("id")?.ToString(),
                        UserId = user?.Value<long?>("mid")?.ToString(),
                        UserName = user?.Value<string>("nickname") ?? "用户",
                        UserFace = user?.Value<string>("avatar"),
                        Content = likes ? (count > 1 ? $"等 {count} 人赞了你" : "赞了你") : content.Value<string>("source_content"),
                        Title = content.Value<string>("title") ?? content.Value<string>("business"),
                        Url = content.Value<string>("native_uri"),
                        Time = DateTimeOffset.FromUnixTimeSeconds(time),
                        SubjectId = content.Value<long?>("subject_id") ?? 0,
                        RootId = content.Value<long?>("root_id") ?? 0,
                        SourceId = content.Value<long?>("source_id") ?? 0,
                        BusinessId = content.Value<int?>("business_id") ?? 0,
                    });
                }
                var existing = likes ? viewModel.LikeMessages : viewModel.AtMessages;
                var combined = more && existing != null ? existing.Concat(messages) : messages;
                var collection = new ObservableCollection<ReplyMeMessageViewModel>(combined.GroupBy(x => x.Id).Select(x => x.First()));
                var cursor = page?["cursor"];
                var hasMore = cursor != null && !(cursor.Value<bool?>("is_end") ?? true);
                if (likes)
                {
                    viewModel.LikeMessages = collection;
                    viewModel.HasMoreLikes = hasMore;
                    viewModel.LikeCursorId = cursor?.Value<long?>("id");
                    viewModel.LikeCursorTime = cursor?.Value<long?>("time");
                    viewModel.LikeUpdatedAt = DateTime.UtcNow;
                }
                else
                {
                    viewModel.AtMessages = collection;
                    viewModel.HasMoreAt = hasMore;
                    viewModel.AtCursorId = cursor?.Value<long?>("id");
                    viewModel.AtCursorTime = cursor?.Value<long?>("time");
                    viewModel.AtUpdatedAt = DateTime.UtcNow;
                }
                _ = RefreshUnreadAsync(viewModel);
            }
            catch (Exception ex) { HandleError(ex); }
            finally
            {
                if (likes) viewModel.LikeLoading = false;
                else viewModel.AtLoading = false;
            }
        }

        public async Task LikeNotificationReplyAsync(ReplyMeMessageViewModel message)
        {
            if (message.SubjectId <= 0 || message.SourceId <= 0 || message.BusinessId <= 0) return;
            try
            {
                var result = await m_commentApi.Like(message.SubjectId.ToString(), message.SourceId.ToString(),
                    message.HasLike ? 0 : 1, message.BusinessId).Request();
                if (!result.status) throw new CustomizedErrorException(result.message);
                var response = await result.GetData<JObject>();
                if (!response.success) throw new CustomizedErrorException(response.message);
                message.HasLike = !message.HasLike;
            }
            catch (Exception ex) { HandleError(ex); }
        }

        private void OpenImage(object data)
        {
            if (!(data is ImageChatMessageContent imageContent))
            {
                return;
            }

            MessageCenter.OpenImageViewer(new List<string>() { imageContent.Url }, 0);
        }

        private async void NotificationMsgDoAction(object data)
        {
            if (data is not string url)
            {
                return;
            }
            var result = await MessageCenter.HandelUrl(url);
            if (!result)
            {
                NotificationShowExtensions.ShowMessageToast("无法打开Url");
            }
        }

        private async void CommandRevoke(ChatMessage chatMessage)
        {
            if (DateTimeOffset.Now - chatMessage.Time > TimeSpan.FromMinutes(3))
            {
                NotificationShowExtensions.ShowMessageToast("发送时间超过两分钟不能撤回");
                return;
            }
            var viewModel = App.ServiceProvider.GetRequiredService<MessagesViewModel>();
            await RevokeMsg(viewModel, viewModel.SelectedChatContext, chatMessage.ChatMessageId);
        }

        private async Task<ChatMessage> SendMessageAsync(MessagesViewModel viewModel, ChatContextViewModel chatContext, object messageContent, int messageType)
        {
            try
            {
                var settings = new JsonSerializerSettings
                {
                    ContractResolver = new CamelCasePropertyNamesContractResolver()
                };

                var content = "";
                if (messageType == 5)
                {
                    content = (string)messageContent;
                }
                else
                {
                    content = JsonConvert.SerializeObject(messageContent, settings);
                }

                var api = m_messageApi.SendMsg(m_selfId.ToString(), chatContext.ChatContextId, chatContext.Type, messageType, content, m_selfDevId);
                var results = await api.Request();
                if (!results.status)
                    throw new CustomizedErrorException(results.message);

                var data = await results.GetData<JObject>();
                var codeDic = new BiliSendMessageResultCode();
                var msg = codeDic[data.code];
                NotificationShowExtensions.ShowMessageToast($"发送消息： {msg}");

                if (!data.success)
                {
                    _logger.Error($"发送消息({data.code})： {msg}");
                    return null;
                }

                var chatMessage = new ChatMessage
                {
                    UserId = m_selfId.ToString(),
                    Face = m_selfFace,
                    IsSelf = true,
                    Time = DateTimeOffset.Now,
                    MsgType = (ChatMsgType)messageType,
                    ChatMessageId = data.data["msg_key"].ToString(),
                    RevokeCommand = new RelayCommand<ChatMessage>(CommandRevoke),
                };
                chatMessage.ContentStr = messageType == 1 ? data.data["msg_content"].ToString() : content;
                chatMessage.UpdateContent();

                if (IsCurrentChat(viewModel, chatContext)) viewModel.ChatMessages?.Add(chatMessage);
                else if (m_chatHistory.TryGetValue((chatContext.Type, chatContext.ChatContextId), out var history))
                    history.Messages.Add(chatMessage);

                return chatMessage;
            }
            catch (Exception ex)
            {
                HandleError(ex);
                return null;
            }
        }

        private async Task<DynamicPicture> UploadImage(UploadFileInfo fileInfo)
        {
            var api = m_commentApi.UploadDraw(fileInfo, "im");
            var result = await api.Request();
            if (!result.status)
                throw new CustomizedErrorException(result.message);
            var uploadDrawResult = await result.GetData<DynamicPicture>();
            if (!uploadDrawResult.success)
                throw new CustomizedErrorException(uploadDrawResult.message);
            return uploadDrawResult.data;
        }
    }
}
