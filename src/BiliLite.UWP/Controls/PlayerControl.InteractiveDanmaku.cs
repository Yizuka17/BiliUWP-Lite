using Bilibili.Community.Service.Dm.V1;
using BiliLite.Extensions;
using BiliLite.Models.Common;
using BiliLite.Extensions.Notifications;
using BiliLite.Models.Common.Video;
using BiliLite.Models.Requests.Api;
using BiliLite.Services;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Button = Windows.UI.Xaml.Controls.Button;

namespace BiliLite.Controls
{
    public sealed partial class PlayerControl
    {
        private sealed class VoteDanmaku
        {
            public CommandDm Command;
            public JObject Extra;
            public int SelectedOption;
            public bool Submitting;
            public bool Uncertain;
            public long VoteId => Extra.Value<long?>("vote_id") ?? 0;
            public int Duration { get; set; }
            public bool VisibleAt(double milliseconds) => milliseconds >= Command.Progress && milliseconds < (long)Command.Progress + Duration;
        }

        private readonly List<VoteDanmaku> m_voteDanmaku = new List<VoteDanmaku>();
        private VoteDanmaku m_visibleVote;
        private CancellationTokenSource m_voteLoadCancellation;
        private bool m_voteCapsuleEnabled = true;
        private bool m_voteExpanded;
        private bool m_voteMetadataLoaded;

        private bool CanShowVoteCapsule => m_voteCapsuleEnabled && m_danmakuSurfaceLoaded &&
            !m_danmakuController.DanmakuViewModel.IsHide && SwitchVideoEnable.IsOn == false;

        private void ApplyVoteCapsuleSetting()
        {
            m_voteCapsuleEnabled = SettingService.GetValue(SettingConstants.VideoDanmaku.SHOW_VOTE_CAPSULE, true);
            VoteCapsuleSetting.IsOn = m_voteCapsuleEnabled;
            if (!m_voteCapsuleEnabled) StopInteractiveDanmakuLoad();
            EnsureInteractiveDanmakuLoaded();
            UpdateInteractiveDanmaku();
        }

        private void VoteCapsuleSettingChanged(object sender, string key)
        {
            if (key != SettingConstants.VideoDanmaku.SHOW_VOTE_CAPSULE) return;
            if (Dispatcher.HasThreadAccess) ApplyVoteCapsuleSetting();
            else _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, ApplyVoteCapsuleSetting);
        }

        private void EnsureInteractiveDanmakuLoaded()
        {
            if (CanShowVoteCapsule && IsPlaying && !m_voteMetadataLoaded && m_voteLoadCancellation == null)
                _ = LoadInteractiveDanmakuAsync(CurrentPlayItem);
        }

        private void InteractiveDanmakuExpand_Click(object sender, RoutedEventArgs e)
        {
            if (m_visibleVote == null) return;
            m_voteExpanded = true;
            RenderInteractiveVote(m_visibleVote);
            SetVoteVisibility();
        }

        private void InteractiveDanmakuCollapse_Click(object sender, RoutedEventArgs e)
        {
            m_voteExpanded = false;
            SetVoteVisibility();
        }

        private void SetVoteVisibility()
        {
            InteractiveDanmakuCard.Visibility = m_visibleVote != null && m_voteExpanded ? Visibility.Visible : Visibility.Collapsed;
            InteractiveDanmakuCapsule.Visibility = m_visibleVote != null && !m_voteExpanded ? Visibility.Visible : Visibility.Collapsed;
        }

        private void InteractiveDanmakuCard_PointerPressed(object sender, Windows.UI.Xaml.Input.PointerRoutedEventArgs e) => e.Handled = true;
        private void InteractiveDanmakuCard_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e) => e.Handled = true;

        private void StopInteractiveDanmakuLoad()
        {
            var cancellation = m_voteLoadCancellation;
            m_voteLoadCancellation = null;
            cancellation?.Cancel();
        }

        private void ResetInteractiveDanmaku()
        {
            StopInteractiveDanmakuLoad();
            m_voteMetadataLoaded = false;
            m_voteDanmaku.Clear();
            m_visibleVote = null;
            m_voteExpanded = false;
            SetVoteVisibility();
            InteractiveDanmakuOptions.Children.Clear();
        }

        private HttpClient CreateInteractiveDanmakuClient()
        {
            var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.Referrer = new Uri("https://www.bilibili.com/");
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", WebView2UserAgentProvider.DesktopUserAgent);
            var cookies = App.ServiceProvider.GetRequiredService<CookieService>().Cookies;
            if (cookies != null && cookies.Count > 0)
                client.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", string.Join("; ", cookies.Select(x => $"{x.Name}={x.Value}")));
            return client;
        }

        private async Task LoadInteractiveDanmakuAsync(PlayInfo playItem)
        {
            if (playItem == null || playItem.play_mode == VideoPlayType.Download || playItem.play_mode == VideoPlayType.LoaclFile) return;
            StopInteractiveDanmakuLoad();
            using var cancellation = new CancellationTokenSource();
            m_voteLoadCancellation = cancellation;
            var cid = playItem.cid;
            try
            {
                using var client = CreateInteractiveDanmakuClient();
                var url = $"https://api.bilibili.com/x/v2/dm/web/view?type=1&pid={Uri.EscapeDataString(playItem.avid ?? "")}&oid={Uri.EscapeDataString(cid ?? "")}&_={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
                using var response = await client.GetAsync(url, cancellation.Token);
                response.EnsureSuccessStatusCode();
                var bytes = await response.Content.ReadAsByteArrayAsync();
                var reply = DmWebViewReply.Parser.ParseFrom(bytes);
                if (cancellation.IsCancellationRequested || CurrentPlayItem != playItem || playItem.cid != cid || m_isDisposing) return;
                var cards = new List<VoteDanmaku>();
                foreach (var command in reply.CommandDms.Where(x => x.Command == "#VOTE#"))
                {
                    try
                    {
                        var extra = JObject.Parse(command.Extra);
                        var normalized = new JArray();
                        if (extra["options"] is JArray rawOptions)
                        {
                            foreach (var rawOption in rawOptions.OfType<JObject>())
                            {
                                try
                                {
                                    if ((rawOption.Value<int?>("idx") ?? 0) <= 0 || rawOption["desc"]?.Type != JTokenType.String) continue;
                                    var option = new JObject
                                    {
                                        ["idx"] = rawOption.Value<int>("idx"), ["desc"] = rawOption.Value<string>("desc"),
                                        ["cnt"] = Math.Max(0, rawOption.Value<long?>("cnt") ?? 0),
                                        ["has_self_def"] = rawOption.Value<bool?>("has_self_def") ?? false
                                    };
                                    normalized.Add(option);
                                }
                                catch (Exception) { }
                            }
                        }
                        extra["options"] = normalized;
                        var card = new VoteDanmaku
                        {
                            Command = command,
                            Extra = extra,
                            Duration = Math.Max(1, Math.Min(600000, extra.Value<int?>("duration") ?? 5000))
                        };
                        if (card.VoteId > 0 && command.Progress >= 0 && normalized.Count > 0)
                            cards.Add(card);
                    }
                    catch (Exception) { /* Ignore malformed cards independently of normal danmaku. */ }
                }
                m_voteDanmaku.Clear();
                m_voteDanmaku.AddRange(cards);
                m_voteMetadataLoaded = true;
                UpdateInteractiveDanmaku(preserveExpansion: true);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _logger.Warn("投票弹幕加载失败", ex); }
            finally
            {
                if (m_voteLoadCancellation == cancellation) m_voteLoadCancellation = null;
            }
        }

        private void UpdateInteractiveDanmaku(double? position = null, bool preserveExpansion = false)
        {
            if (m_visibleVote == null && (!CanShowVoteCapsule || m_voteDanmaku.Count == 0)) return;

            var milliseconds = (position ?? GetCurrentPosition()) * 1000;
            var card = CanShowVoteCapsule ? m_voteDanmaku.FirstOrDefault(x => x.VisibleAt(milliseconds)) : null;
            if (m_visibleVote != card)
            {
                m_voteExpanded = preserveExpansion && m_voteExpanded && card != null &&
                    m_visibleVote?.Command.Id == card.Command.Id;
                m_visibleVote = card;
                InteractiveDanmakuOptions.Children.Clear();
                if (card != null)
                {
                    InteractiveDanmakuCapsuleText.Text = card.Extra.Value<string>("question") ?? card.Command.Content;
                    if (m_voteExpanded) RenderInteractiveVote(card);
                }
                SetVoteVisibility();
            }

            if (card != null && !m_voteExpanded)
                InteractiveDanmakuVoteTime.Value = Math.Min(100, Math.Ceiling(100 * (card.Command.Progress + (long)card.Duration - milliseconds) / card.Duration));
        }

        private void RenderInteractiveVote(VoteDanmaku card)
        {
            InteractiveDanmakuQuestion.Text = card.Extra.Value<string>("question") ?? card.Command.Content;
            InteractiveDanmakuOptions.Children.Clear();
            var myVote = card.Extra.Value<int?>("my_vote") ?? 0;
            var submit = new Button
            {
                Content = "提交投票",
                Margin = new Thickness(0, 6, 0, 0),
                IsEnabled = card.SelectedOption > 0 && !card.Submitting && !card.Uncertain
            };
            submit.Click += async (_, _) => await SubmitInteractiveVoteAsync(card, card.SelectedOption);

            foreach (var option in ((JArray)card.Extra["options"]).OfType<JObject>())
            {
                var id = option.Value<int>("idx");
                var description = option.Value<string>("desc");
                if (myVote != 0)
                {
                    InteractiveDanmakuOptions.Children.Add(new TextBlock
                    {
                        Text = $"{(myVote == id ? "✓ " : "")}{description} · {option.Value<long?>("cnt") ?? 0} 票",
                        Foreground = InteractiveDanmakuQuestion.Foreground,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 4, 0, 0)
                    });
                    continue;
                }

                var choice = new RadioButton
                {
                    Content = new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap },
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Foreground = InteractiveDanmakuQuestion.Foreground,
                    Margin = new Thickness(0, 4, 0, 0),
                    IsChecked = card.SelectedOption == id,
                    IsEnabled = !card.Submitting && !card.Uncertain && option.Value<bool?>("has_self_def") != true
                };
                choice.Checked += (_, _) =>
                {
                    card.SelectedOption = id;
                    submit.IsEnabled = true;
                };
                InteractiveDanmakuOptions.Children.Add(choice);
            }
            if (myVote == 0) InteractiveDanmakuOptions.Children.Add(submit);
            var refresh = new Button
            {
                Content = card.Uncertain ? "提交结果未确认，刷新结果" : "刷新投票结果",
                Margin = new Thickness(0, 6, 0, 0),
                IsEnabled = !card.Submitting
            };
            refresh.Click += async (_, _) => await LoadInteractiveDanmakuAsync(CurrentPlayItem);
            InteractiveDanmakuOptions.Children.Add(refresh);
        }

        private async Task SubmitInteractiveVoteAsync(VoteDanmaku card, int choice)
        {
            if (choice <= 0 || !CanShowVoteCapsule || !m_voteExpanded || card != m_visibleVote || card.Submitting || card.Uncertain || !m_voteDanmaku.Contains(card) ||
                !card.VisibleAt(GetCurrentPosition() * 1000) || (card.Extra.Value<int?>("my_vote") ?? 0) != 0) return;
            if (!await BiliExtensions.ActionCheckLogin()) return;
            var item = CurrentPlayItem;
            if (!CanShowVoteCapsule || !m_voteExpanded || card != m_visibleVote || card.Submitting ||
                !m_voteDanmaku.Contains(card) || !card.VisibleAt(GetCurrentPosition() * 1000)) return;
            card.Submitting = true;
            RenderInteractiveVote(card);
            try
            {
                var api = new DanmakuApi().Vote(item.avid, item.cid, card.VoteId, card.Command.Id,
                    choice, (int)(GetCurrentPosition() * 1000), card.Extra.Value<int?>("vote_type") ?? 0);
                var response = await api.Request();
                var result = response.status ? response.GetJObject() : null;
                if (result?.Value<int?>("code") != 0)
                    throw new InvalidOperationException(result?.Value<string>("message") ?? "提交结果未确认");
                card.Extra["my_vote"] = choice;
                var option = ((JArray)card.Extra["options"]).OfType<JObject>().FirstOrDefault(x => x.Value<int?>("idx") == choice);
                if (option != null) option["cnt"] = (option.Value<long?>("cnt") ?? 0) + 1;
                NotificationShowExtensions.ShowMessageToast("投票成功");
            }
            catch (Exception ex)
            {
                card.Uncertain = true;
                _logger.Warn("投票结果未确认", ex);
                NotificationShowExtensions.ShowMessageToast("投票结果未确认，请刷新投票结果后再操作");
            }
            finally
            {
                card.Submitting = false;
                if (CurrentPlayItem == item && m_visibleVote == card && m_voteExpanded) RenderInteractiveVote(card);
            }
        }
    }
}
