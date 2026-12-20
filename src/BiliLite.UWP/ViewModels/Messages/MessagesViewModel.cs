using System;
using System.Collections.ObjectModel;
using BiliLite.Models.Attributes;
using BiliLite.Models.Common.Msg;
using BiliLite.ViewModels.Common;
using PropertyChanged;

namespace BiliLite.ViewModels.Messages
{
    [RegisterSingletonViewModel]
    public class MessagesViewModel : BaseViewModel
    {
        public ObservableCollection<ChatContextViewModel> ChatContexts { get; set; }

        public ChatContextViewModel SelectedChatContext { get; set; }

        public ObservableCollection<ChatMessage> ChatMessages { get; set; }

        public bool HasMoreContexts { get; set; }

        public bool HasMoreMessages { get; set; }

        public bool ChatContextLoading { get; set; }

        public bool ChatMessagesLoading { get; set; }

        [DoNotNotify]
        public string LastMsgId { get; set; }

        [DoNotNotify]
        public string NewMsgId { get; set; }

        public string ChatMessageInput { get; set; }

        [DependsOn(nameof(ChatMessageInput))] public int ChatMessageInputCount => ChatMessageInput?.Length ?? 0;

        public ObservableCollection<ReplyMeMessageViewModel> ReplyMeMessages { get; set; }

        public bool ReplyMeLoading { get; set; }

        public bool HasMoreReplyMe { get; set; }
        public int UnreadCount { get; set; }
        public int PrivateUnreadCount { get; set; }
        public int ReplyUnreadCount { get; set; }
        public int AtUnreadCount { get; set; }
        public int LikeUnreadCount { get; set; }
        public int SystemUnreadCount { get; set; }

        [DependsOn(nameof(PrivateUnreadCount))]
        public string PrivateUnreadLabel => FormatUnread(PrivateUnreadCount);
        [DependsOn(nameof(ReplyUnreadCount))]
        public string ReplyUnreadLabel => FormatUnread(ReplyUnreadCount);
        [DependsOn(nameof(AtUnreadCount))]
        public string AtUnreadLabel => FormatUnread(AtUnreadCount);
        [DependsOn(nameof(LikeUnreadCount))]
        public string LikeUnreadLabel => FormatUnread(LikeUnreadCount);

        private static string FormatUnread(int count) => count > 0 ? $" ({count})" : "";

        public void ResetUnreadCounts()
        {
            PrivateUnreadCount = ReplyUnreadCount = AtUnreadCount = LikeUnreadCount = SystemUnreadCount = UnreadCount = 0;
        }

        public void UpdateUnreadTotal()
        {
            UnreadCount = (int)Math.Min(int.MaxValue,
                (long)PrivateUnreadCount + ReplyUnreadCount + AtUnreadCount + LikeUnreadCount + SystemUnreadCount);
        }
        [DependsOn(nameof(UnreadCount))]
        public bool HasUnread => UnreadCount > 0;
        [DependsOn(nameof(UnreadCount))]
        public string UnreadLabel => UnreadCount > 99 ? "99+" : UnreadCount.ToString();
        public bool UnreadLoading { get; set; }
        public bool MarkAllReadLoading { get; set; }
        [DependsOn(nameof(MarkAllReadLoading))]
        public bool CanMarkAllRead => !MarkAllReadLoading;
        [DoNotNotify] public bool UnreadRefreshPending { get; set; }
        [DoNotNotify] public DateTime ReplyUpdatedAt { get; set; }
        [DoNotNotify] public DateTime AtUpdatedAt { get; set; }
        [DoNotNotify] public DateTime LikeUpdatedAt { get; set; }
        public ObservableCollection<ReplyMeMessageViewModel> LikeMessages { get; set; }
        public ObservableCollection<ReplyMeMessageViewModel> AtMessages { get; set; }
        public bool LikeLoading { get; set; }
        public bool AtLoading { get; set; }
        public bool HasMoreLikes { get; set; }
        public bool HasMoreAt { get; set; }
        public long? LikeCursorId { get; set; }
        public long? LikeCursorTime { get; set; }
        public long? AtCursorId { get; set; }
        public long? AtCursorTime { get; set; }

        [DoNotNotify]
        public long? ReplyMeCurseId { get; set; }

        [DoNotNotify]
        public long? ReplyMeCurseTime { get; set; }
    }
}
