using BiliLite.Extensions;
using BiliLite.Services;
using BiliLite.Models.Common;
using BiliLite.Models.Requests.Api;
using BiliLite.Services.Biz;
using BiliLite.Services.Interfaces;
using BiliLite.ViewModels;
using BiliLite.ViewModels.Messages;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.IO;
using System.Linq;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

// https://go.microsoft.com/fwlink/?LinkId=234238 上介绍了“空白页”项模板

namespace BiliLite.Pages
{
    /// <summary>
    /// 可用于自身或导航至 Frame 内部的空白页。
    /// </summary>
    public sealed partial class MessagesPage : BasePage, IUpdatePivotLayout
    {
        private readonly MessagesService m_messagesService;
        private readonly MessagesViewModel m_viewModel;
        private readonly EmoteViewModel m_emoteViewModel;
        private bool m_chatHistoryArmed;
        private readonly DispatcherTimer m_unreadTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };

        public MessagesPage()
        {
            m_viewModel = App.ServiceProvider.GetRequiredService<MessagesViewModel>();
            m_emoteViewModel = App.ServiceProvider.GetService<EmoteViewModel>();
            m_messagesService = App.ServiceProvider.GetRequiredService<MessagesService>();
            this.InitializeComponent();
            pivot.SelectionChanged += MessagePivot_SelectionChanged;
            Loaded += (_, _) => { m_unreadTimer.Start(); _ = m_messagesService.RefreshUnreadAsync(m_viewModel); };
            Unloaded += (_, _) => m_unreadTimer.Stop();
            m_unreadTimer.Tick += (_, _) => _ = m_messagesService.RefreshUnreadAsync(m_viewModel);
            ChatMessageListView.AddHandler(UIElement.PointerPressedEvent,
                new Windows.UI.Xaml.Input.PointerEventHandler((_, _) => m_chatHistoryArmed = true), true);
            ChatMessageListView.AddHandler(UIElement.PointerWheelChangedEvent,
                new Windows.UI.Xaml.Input.PointerEventHandler((_, _) => m_chatHistoryArmed = true), true);
        }

        private async void MessagePivot_SelectionChanged(object sender, SelectionChangedEventArgs args)
        {
            // Loading a notification feed can mark it read on the server. Fetch it only when its tab is selected.
            switch (pivot.SelectedIndex)
            {
                case 1 when m_viewModel.ReplyUnreadCount > 0 || m_viewModel.ReplyMeMessages == null || (DateTime.UtcNow - m_viewModel.ReplyUpdatedAt).TotalSeconds >= 60:
                    await m_messagesService.GetReplyMeMsgs(m_viewModel); break;
                case 2 when m_viewModel.AtUnreadCount > 0 || m_viewModel.AtMessages == null || (DateTime.UtcNow - m_viewModel.AtUpdatedAt).TotalSeconds >= 60:
                    await m_messagesService.GetNotificationsAsync(m_viewModel, false); break;
                case 3 when m_viewModel.LikeUnreadCount > 0 || m_viewModel.LikeMessages == null || (DateTime.UtcNow - m_viewModel.LikeUpdatedAt).TotalSeconds >= 60:
                    await m_messagesService.GetNotificationsAsync(m_viewModel, true); break;
            }
        }

        private void ChatContext_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is ChatContextViewModel chat && !ReferenceEquals(ChatContextListView.SelectedItem, chat))
                ChatContextListView.SelectedItem = chat;
        }

        private async void ChatContextListView_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ChatContextListView.SelectedValue is not ChatContextViewModel chatContext) return;
            m_chatHistoryArmed = false;
            m_viewModel.SelectedChatContext = chatContext;
            await m_messagesService.GetChatMessages(m_viewModel, chatContext, preferCache: true);
            if (!m_messagesService.IsCurrentChat(m_viewModel, chatContext)) return;
            ScrollToLatestMessage();
#if !DEBUG
            await m_messagesService.SetReaded(m_viewModel, chatContext);
#endif
        }

        private void ScrollToLatestMessage()
        {
            if (m_viewModel.ChatMessages == null || m_viewModel.ChatMessages.Count == 0) return;
            var lastItem = m_viewModel.ChatMessages.Last();
            ChatMessageListView.ScrollIntoView(lastItem);
        }

        private async void LoadMore_OnClick(object sender, RoutedEventArgs e)
        {
            await m_messagesService.GetChatContexts(m_viewModel, true);
        }

        private void AutoLoadOlderMessages_OnClick(object sender, RoutedEventArgs e)
        {
            if (m_chatHistoryArmed) LoadMoreMessages_OnClick(sender, e);
        }

        private async void LoadMoreMessages_OnClick(object sender, RoutedEventArgs e)
        {
            var chat = m_viewModel.SelectedChatContext;
            var currentMsg = m_viewModel.ChatMessages?.FirstOrDefault();
            if (currentMsg == null || m_viewModel.ChatMessagesLoading) return;
            await m_messagesService.GetChatMessages(m_viewModel, chat, true);
            if (m_messagesService.IsCurrentChat(m_viewModel, chat)) ChatMessageListView.ScrollIntoView(currentMsg);
        }

        private async void RefreshContexts_OnClick(object sender, RoutedEventArgs e)
        {
            await RefreshContextsAsync();
        }

        private async System.Threading.Tasks.Task RefreshContextsAsync()
        {
            if (m_viewModel.ChatContextLoading) return;
            var currentContextId = m_viewModel.SelectedChatContext?.ChatContextId;
            await m_messagesService.GetChatContexts(m_viewModel);
            var context = m_viewModel.ChatContexts.FirstOrDefault(x => x.ChatContextId == currentContextId);
            if (context != null)
            {
                var index = m_viewModel.ChatContexts.IndexOf(context);
                ChatContextListView.SelectedIndex = index;
            }
            else
            {
                ChatContextListView.SelectedIndex = 0;
            }
        }

        private async void RefreshMessages_OnClick(object sender, RoutedEventArgs e)
        {
            await RefreshMessagesAsync();
        }

        private async System.Threading.Tasks.Task RefreshMessagesAsync()
        {
            if (m_viewModel.ChatMessagesLoading || m_viewModel.SelectedChatContext == null) return;
            var chat = m_viewModel.SelectedChatContext;
            await m_messagesService.GetChatMessages(m_viewModel, chat);
            if (m_messagesService.IsCurrentChat(m_viewModel, chat)) ScrollToLatestMessage();
        }

        private async void MarkAllRead_OnClick(object sender, RoutedEventArgs e)
        {
            await m_messagesService.MarkAllReadAsync(m_viewModel);
        }

        private async void OpenWeb_OnClick(object sender, RoutedEventArgs e)
        {
            await LauncherExtensions.OpenInBrowserAsync("https://message.bilibili.com/");
        }

        private async void SendButton_OnClick(object sender, RoutedEventArgs e)
        {
            await m_messagesService.SendTextMsg(m_viewModel, m_viewModel.SelectedChatContext,
                m_viewModel.ChatMessageInput);
            ScrollToLatestMessage();
        }

        private async void BtnOpenFace_Click(object sender, RoutedEventArgs e)
        {
            FaceFlyout.ShowAt(sender as Button);
            if (m_emoteViewModel.Packages == null || m_emoteViewModel.Packages.Count == 0)
            {
                await m_emoteViewModel.GetEmote(EmoteBusiness.reply);
            }
        }

        private async void BtnSendImage_Click(object sender, RoutedEventArgs e)
        {
            var filePicker = new FileOpenPicker();
            filePicker.FileTypeFilter.Add(".jpg");
            filePicker.FileTypeFilter.Add(".png");
            filePicker.FileTypeFilter.Add(".jpeg");
            filePicker.FileTypeFilter.Add(".gif");
            var file = await filePicker.PickSingleFileAsync();
            if (file == null) return;
            using var openFile = await file.OpenAsync(FileAccessMode.Read);
            using var stream = openFile.AsStreamForRead();
            var bin = new byte[stream.Length];

            await stream.ReadAsync(bin, 0, bin.Length);
            var fileInfo = new UploadFileInfo()
            {
                Data = bin,
                FileName = file.Name,
            };
            await m_messagesService.SendImageMsg(m_viewModel, m_viewModel.SelectedChatContext, fileInfo);
            ScrollToLatestMessage();
        }

        private void GridView_ItemClick(object sender, ItemClickEventArgs e)
        {
            m_viewModel.ChatMessageInput += (e.ClickedItem as EmotePackageItemModel).text.ToString();
        }

        public void UpdatePivotLayout()
        {
            pivot.UseLayoutRounding = !pivot.UseLayoutRounding;
            pivot.UseLayoutRounding = !pivot.UseLayoutRounding;
        }

        private async void ReplyMeGrid_OnLoaded(object sender, RoutedEventArgs e)
        {
            if (pivot.SelectedIndex != 1 || m_viewModel.ReplyMeMessages != null) return;
            await m_messagesService.GetReplyMeMsgs(m_viewModel);
        }

        private async void MyMsgGrid_OnLoaded(object sender, RoutedEventArgs e)
        {
            if (m_viewModel.ChatContexts == null)
            {
                await m_messagesService.GetChatContexts(m_viewModel);
            }

            if (m_viewModel.ChatMessages != null) return;
            if (m_viewModel.ChatContexts != null && m_viewModel.ChatContexts.Any())
            {
                ChatContextListView.SelectedIndex = 0;
            }
        }

        private async void BtnLike_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is ReplyMeMessageViewModel message)
                await m_messagesService.LikeNotificationReplyAsync(message);
        }

        private async void BtnShowReplyBtn_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is ReplyMeMessageViewModel message)
                await OpenNotificationAsync(message);
        }

        private async void Notification_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is ReplyMeMessageViewModel message) await OpenNotificationAsync(message);
        }

        private async System.Threading.Tasks.Task OpenNotificationAsync(ReplyMeMessageViewModel message)
        {
            if (message.BusinessId == (int)CommentApi.CommentType.Video && message.SubjectId > 0 &&
                (message.RootId > 0 || message.SourceId > 0))
            {
                MessageCenter.NavigateToVideoComment(message.SubjectId.ToString(),
                    message.RootId > 0 ? message.RootId : message.SourceId, message.SourceId);
                return;
            }
            if (!string.IsNullOrWhiteSpace(message.Url)) await MessageCenter.HandelUrl(message.Url);
        }

        private async void RefreshReplyMeMsgs_OnClick(object sender, RoutedEventArgs e)
        {
            await RefreshRepliesAsync();
        }

        private async System.Threading.Tasks.Task RefreshRepliesAsync()
        {
            if (!m_viewModel.ReplyMeLoading) await m_messagesService.GetReplyMeMsgs(m_viewModel);
        }

        private async void PullContextsRequested(Microsoft.UI.Xaml.Controls.RefreshContainer sender, Microsoft.UI.Xaml.Controls.RefreshRequestedEventArgs args)
            => await BiliLite.Controls.PullToRefresh.RunAsync(sender, args, RefreshContextsAsync);

        private async void PullMessagesRequested(Microsoft.UI.Xaml.Controls.RefreshContainer sender, Microsoft.UI.Xaml.Controls.RefreshRequestedEventArgs args)
            => await BiliLite.Controls.PullToRefresh.RunAsync(sender, args, RefreshMessagesAsync);

        private async void PullRepliesRequested(Microsoft.UI.Xaml.Controls.RefreshContainer sender, Microsoft.UI.Xaml.Controls.RefreshRequestedEventArgs args)
            => await BiliLite.Controls.PullToRefresh.RunAsync(sender, args, RefreshRepliesAsync);

        private async void BtnLoadMoreReplyMeMsg_OnClick(object sender, RoutedEventArgs e)
        {
            await m_messagesService.GetReplyMeMsgs(m_viewModel, true);
        }

        private async void AtMeGrid_OnLoaded(object sender, RoutedEventArgs e)
        {
            if (pivot.SelectedIndex == 2 && m_viewModel.AtMessages == null) await m_messagesService.GetNotificationsAsync(m_viewModel, false);
        }

        private async void LikeMeGrid_OnLoaded(object sender, RoutedEventArgs e)
        {
            if (pivot.SelectedIndex == 3 && m_viewModel.LikeMessages == null) await m_messagesService.GetNotificationsAsync(m_viewModel, true);
        }

        private async void LoadMoreAt_Click(object sender, RoutedEventArgs e)
            => await m_messagesService.GetNotificationsAsync(m_viewModel, false, true);
        private async void LoadMoreLikes_Click(object sender, RoutedEventArgs e)
            => await m_messagesService.GetNotificationsAsync(m_viewModel, true, true);
        private async void PullAtRequested(Microsoft.UI.Xaml.Controls.RefreshContainer sender, Microsoft.UI.Xaml.Controls.RefreshRequestedEventArgs args)
            => await BiliLite.Controls.PullToRefresh.RunAsync(sender, args, () => m_messagesService.GetNotificationsAsync(m_viewModel, false));
        private async void PullLikesRequested(Microsoft.UI.Xaml.Controls.RefreshContainer sender, Microsoft.UI.Xaml.Controls.RefreshRequestedEventArgs args)
            => await BiliLite.Controls.PullToRefresh.RunAsync(sender, args, () => m_messagesService.GetNotificationsAsync(m_viewModel, true));
    }
}
