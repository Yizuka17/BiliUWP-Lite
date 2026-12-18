using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using BiliLite.Models.Common.Msg.MsgContent;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BiliLite.Models.Common.Msg;

public class ChatMessage
{
    private IChatMsgContent m_chatMsgContent;

    public ICommand RevokeCommand { get; set; }

    public ICommand ImageCommand { get; set; }

    public ICommand NotificationActionCommand { get; set; }

    public string ChatMessageId { get; set; }

    public DateTimeOffset Time { get; set; }

    public string ContentStr { get; set; }

    public IChatMsgContent Content => m_chatMsgContent;

    public TextChatMessageContent TextContent => m_chatMsgContent as TextChatMessageContent;

    public NotificationChatMessageContent NotificationContent => m_chatMsgContent as NotificationChatMessageContent;

    public ImageChatMessageContent ImageContent => m_chatMsgContent as ImageChatMessageContent;

    public RevokeChatMessageContent RevokeContent => m_chatMsgContent as RevokeChatMessageContent;

    public string UserId { get; set; }

    public string Face { get; set; }

    public string UserName { get; set; }

    public bool IsSelf { get; set; }
    public Windows.UI.Xaml.HorizontalAlignment MessageAlignment => IsSelf
        ? Windows.UI.Xaml.HorizontalAlignment.Right : Windows.UI.Xaml.HorizontalAlignment.Left;
    public int AvatarColumn => IsSelf ? 1 : 0;
    public int BubbleColumn => IsSelf ? 0 : 1;

    public ChatMsgType MsgType { get; set; }

    public string DisplayText { get; set; }
    public string CardHeader { get; private set; }
    public IReadOnlyList<ChatMessageCard> Cards { get; private set; } = Array.Empty<ChatMessageCard>();
    public bool HasCardHeader => !string.IsNullOrWhiteSpace(CardHeader);

    public void UpdateContent()
    {
        Cards = Array.Empty<ChatMessageCard>();
        CardHeader = null;
        m_chatMsgContent = null;
        try
        {
            var data = ParseContent(ContentStr);
            switch (MsgType)
            {
                case ChatMsgType.Text:
                case ChatMsgType.TextShare:
                case ChatMsgType.AI:
                    SetText(ReadText(data, "content", "text", "message", "title") ?? PlainText(ContentStr));
                    break;
                case ChatMsgType.Image:
                case ChatMsgType.CustomEmote:
                    var image = data?.ToObject<ImageChatMessageContent>();
                    if (image != null) image.Url ??= ReadText(data, "pic_url", "image_url", "thumb");
                    if (image != null && !string.IsNullOrWhiteSpace(image.Url))
                    {
                        m_chatMsgContent = image;
                        DisplayText = MsgType == ChatMsgType.CustomEmote ? "[表情]" : "[图片]";
                    }
                    else SetText(ReadText(data, "content", "text") ?? "[图片]");
                    break;
                case ChatMsgType.Revoke:
                case ChatMsgType.SystemRevoke:
                    DisplayText = IsSelf ? "你撤回了一条消息" : "对方撤回了一条消息";
                    m_chatMsgContent = new RevokeChatMessageContent { RevokeId = ContentStr, Text = DisplayText };
                    break;
                case ChatMsgType.Notification:
                    var notification = data?.ToObject<NotificationChatMessageContent>();
                    if (notification != null && (!string.IsNullOrWhiteSpace(notification.Title) || !string.IsNullOrWhiteSpace(notification.Text)))
                    {
                        m_chatMsgContent = notification;
                        DisplayText = notification.Title ?? notification.Text;
                    }
                    else SetCards(data, "通知");
                    break;
                case ChatMsgType.Audio:
                    SetCards(data, "语音消息");
                    break;
                case ChatMsgType.LegacyShare:
                case ChatMsgType.Share:
                    SetCards(data, "分享");
                    break;
                case ChatMsgType.Video:
                    SetCards(data, "视频");
                    break;
                case ChatMsgType.Document:
                    SetCards(data, "专栏");
                    break;
                case ChatMsgType.ImageCard:
                    SetCards(data, "图片卡片");
                    break;
                case ChatMsgType.ShareOther:
                    SetCards(data, "分享");
                    break;
                case ChatMsgType.MiniProgram:
                    SetCards(data, "小程序");
                    break;
                case ChatMsgType.AutoReply:
                    SetCards(data, "自动回复");
                    break;
                case ChatMsgType.System:
                    SetText(ReadText(data, "content", "text", "message", "title") ?? PlainText(ContentStr) ?? "系统提示");
                    break;
                default:
                    SetCards(data, $"消息类型 {(int)MsgType}");
                    break;
            }
        }
        catch (JsonException)
        {
            SetText(PlainText(ContentStr) ?? $"消息类型 {(int)MsgType}");
        }
    }

    private static JObject ParseContent(string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        if (!content.TrimStart().StartsWith("{")) return null;
        return JObject.Parse(content);
    }

    private static string PlainText(string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        var trimmed = content.TrimStart();
        if (trimmed.StartsWith("{") || trimmed.StartsWith("[")) return null;
        return content;
    }

    private static string ReadText(JToken data, params string[] keys)
    {
        if (data is not JObject obj) return null;
        foreach (var key in keys)
        {
            var token = obj[key];
            if (token?.Type != JTokenType.String && token?.Type != JTokenType.Integer) continue;
            var text = token.ToString();
            if (!string.IsNullOrWhiteSpace(text)) return text;
        }
        return null;
    }

    private void SetText(string text)
    {
        DisplayText = string.IsNullOrWhiteSpace(text) ? "消息内容为空" : text;
        m_chatMsgContent = new TextChatMessageContent { Content = DisplayText };
    }

    private void SetCards(JObject data, string label)
    {
        if (data == null)
        {
            SetText(PlainText(ContentStr) ?? label);
            return;
        }

        var cards = new List<ChatMessageCard>();
        var subCards = data["sub_cards"] as JArray;
        if (subCards != null)
        {
            CardHeader = ReadText(data, "main_title", "title", "text", "content");
            foreach (var item in subCards.OfType<JObject>())
                cards.Add(CreateCard(item, label));
        }
        else
        {
            var card = CreateCard(data, label);
            if (data["image_urls"] is JArray images && !card.HasCover)
                card.Cover = images.FirstOrDefault()?.Value<string>();
            if (card.HasCover || card.CanOpen || card.Title != label || !string.IsNullOrWhiteSpace(card.Description))
                cards.Add(card);
        }

        if (cards.Count == 0)
        {
            SetText(ReadText(data, "content", "text", "message", "title", "main_title", "desc", "summary") ?? CardHeader ?? label);
            return;
        }
        Cards = cards;
        DisplayText = CardHeader ?? cards[0].Title;
    }

    private ChatMessageCard CreateCard(JObject data, string label)
    {
        var title = ReadText(data, "title", "headline", "main_title", "field1", "content", "text", "name", "message") ?? label;
        var description = string.Join(" · ", new[]
        {
            ReadText(data, "author", "uname", "nickname", "field2"),
            ReadText(data, "desc", "summary", "description", "field3", "detail"),
            ReadText(data["attach_msg"], "content"),
        }.Where(value => !string.IsNullOrWhiteSpace(value) && value != title));
        var cover = ReadText(data, "thumb", "cover", "cover_url", "pic_url", "image_url", "image", "icon");
        var url = ReadText(data, "jump_url", "native_uri", "url", "uri", "web_url", "play_url");
        var bvid = ReadText(data, "bvid");
        var id = ReadText(data, "rid", "id", "sourceID", "source_id", "aid");
        var source = ReadText(data, "source");
        if (string.IsNullOrWhiteSpace(url))
        {
            if (!string.IsNullOrWhiteSpace(bvid)) url = $"https://www.bilibili.com/video/{bvid}";
            else if (!string.IsNullOrWhiteSpace(id))
            {
                if (MsgType == ChatMsgType.Video || source == "5" || source == "9") url = $"https://www.bilibili.com/video/av{id}";
                else if (MsgType == ChatMsgType.Document || source == "6") url = $"https://www.bilibili.com/read/cv{id}";
                else if (source == "11" || source == "2") url = $"https://t.bilibili.com/{id}";
                else if (source == "16") url = $"https://www.bilibili.com/bangumi/play/ep{id}";
                else if (source == "7" || source == "17") url = $"https://www.bilibili.com/bangumi/play/ss{id}";
                else if (source == "4" || source == "直播") url = $"https://live.bilibili.com/{id}";
            }
            if (MsgType == ChatMsgType.Audio) url ??= ReadText(data, "voice_url", "audio_url");
            if (MsgType == ChatMsgType.ImageCard) url ??= cover;
        }

        return new ChatMessageCard
        {
            Title = title, Description = description, Cover = cover,
            Url = url, OpenCommand = NotificationActionCommand,
        };
    }
}

public sealed class ChatMessageCard
{
    public string Title { get; set; }
    public string Description { get; set; }
    public string Cover { get; set; }
    public string Url { get; set; }
    public System.Windows.Input.ICommand OpenCommand { get; set; }
    public bool HasCover => !string.IsNullOrWhiteSpace(Cover);
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public bool CanOpen => !string.IsNullOrWhiteSpace(Url);
    public string PreviewDescription => CanOpen && Description?.Length > 180 ? Description.Substring(0, 180) + "…" : Description;
    public int PreviewLines => CanOpen ? 4 : 0;
    public string ThumbnailUrl
    {
        get
        {
            if (!HasCover || Cover.Contains("@") || Cover.Contains("?") || BiliLite.Services.SettingService.UI.LoadOriginalImage.Value) return Cover;
            if (Uri.TryCreate(Cover, UriKind.Absolute, out var uri) && uri.Host.EndsWith(".hdslb.com", StringComparison.OrdinalIgnoreCase))
                return Cover + "@240w.jpg";
            return Cover;
        }
    }
}
