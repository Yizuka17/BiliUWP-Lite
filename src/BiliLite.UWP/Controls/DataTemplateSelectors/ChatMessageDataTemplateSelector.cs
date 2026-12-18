using BiliLite.Models.Common.Msg;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace BiliLite.Controls.DataTemplateSelectors
{
    public class ChatMessageDataTemplateSelector : DataTemplateSelector
    {
        public DataTemplate TextTemplate { get; set; }
        public DataTemplate ImageTemplate { get; set; }
        public DataTemplate RevokeTemplate { get; set; }
        public DataTemplate NotificationTemplate { get; set; }
        public DataTemplate CardTemplate { get; set; }
        public DataTemplate OtherTemplate { get; set; }

        protected override DataTemplate SelectTemplateCore(object item, DependencyObject container)
        {
            if (item is not ChatMessage message) return OtherTemplate;
            if (message.Cards.Count > 0) return CardTemplate;
            if (message.ImageContent != null) return ImageTemplate;
            if (message.NotificationContent != null) return NotificationTemplate;
            if (message.RevokeContent != null) return RevokeTemplate;
            if (message.TextContent != null && message.MsgType != ChatMsgType.System) return TextTemplate;
            return OtherTemplate;
        }
    }
}
