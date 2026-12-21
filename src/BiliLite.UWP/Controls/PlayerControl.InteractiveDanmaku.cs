using Bilibili.Community.Service.Dm.V1;
using BiliLite.Extensions;
using BiliLite.Extensions.Notifications;
using BiliLite.Models.Common;
using BiliLite.Models.Common.Danmaku;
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
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Button = Windows.UI.Xaml.Controls.Button;
using RatingControl = Microsoft.UI.Xaml.Controls.RatingControl;

namespace BiliLite.Controls
{
    public sealed partial class PlayerControl
    {
        private readonly List<InteractiveDanmaku> m_interactiveDanmaku = new List<InteractiveDanmaku>();
        private InteractiveDanmaku m_visibleInteractiveDanmaku;
        private CancellationTokenSource m_interactiveLoadCancellation;
        private bool m_voteCapsuleEnabled = true;
        private bool m_interactiveExpanded;
        private bool m_interactiveMetadataLoaded;
        private long m_interactiveMetadataUser;

        private bool CanShowInteractiveDanmaku => m_voteCapsuleEnabled && m_danmakuSurfaceLoaded &&
            !m_danmakuController.DanmakuViewModel.IsHide && SwitchVideoEnable.IsOn == false;

        private static long InteractiveUser => SettingService.Account.Logined ? SettingService.Account.UserID : 0;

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
            if (CanShowInteractiveDanmaku && !m_isDisposing && m_interactiveLoadCancellation == null &&
                (!m_interactiveMetadataLoaded || m_interactiveMetadataUser != InteractiveUser))
                _ = LoadInteractiveDanmakuAsync(CurrentPlayItem);
        }

        private void InteractiveDanmakuExpand_Click(object sender, RoutedEventArgs e)
        {
            if (m_visibleInteractiveDanmaku == null) return;
            m_interactiveExpanded = true;
            RenderInteractiveDanmaku(m_visibleInteractiveDanmaku);
            SetInteractiveDanmakuVisibility();
        }

        private void InteractiveDanmakuCollapse_Click(object sender, RoutedEventArgs e)
        {
            m_interactiveExpanded = false;
            SetInteractiveDanmakuVisibility();
        }

        private void SetInteractiveDanmakuVisibility()
        {
            InteractiveDanmakuCard.Visibility = m_visibleInteractiveDanmaku != null && m_interactiveExpanded
                ? Visibility.Visible : Visibility.Collapsed;
            InteractiveDanmakuCapsule.Visibility = m_visibleInteractiveDanmaku != null && !m_interactiveExpanded
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void InteractiveDanmakuCard_PointerPressed(object sender, Windows.UI.Xaml.Input.PointerRoutedEventArgs e) => e.Handled = true;
        private void InteractiveDanmakuCard_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e) => e.Handled = true;

        private void StopInteractiveDanmakuLoad()
        {
            var cancellation = m_interactiveLoadCancellation;
            m_interactiveLoadCancellation = null;
            cancellation?.Cancel();
        }

        private void ResetInteractiveDanmaku()
        {
            StopInteractiveDanmakuLoad();
            m_interactiveMetadataLoaded = false;
            m_interactiveDanmaku.Clear();
            m_visibleInteractiveDanmaku = null;
            m_interactiveExpanded = false;
            SetInteractiveDanmakuVisibility();
            InteractiveDanmakuOptions.Children.Clear();
        }

        private HttpClient CreateInteractiveDanmakuClient()
        {
            var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
                { Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.Referrer = new Uri("https://www.bilibili.com/");
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", WebView2UserAgentProvider.DesktopUserAgent);
            var cookies = App.ServiceProvider.GetRequiredService<CookieService>().Cookies;
            if (cookies != null && cookies.Count > 0)
                client.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", string.Join("; ", cookies.Select(x => $"{x.Name}={x.Value}")));
            return client;
        }

        private async Task<List<InteractiveDanmaku>> ReadInteractiveDanmakuAsync(PlayInfo item, CancellationToken cancellation)
        {
            using var client = CreateInteractiveDanmakuClient();
            var url = $"https://api.bilibili.com/x/v2/dm/web/view?type=1&pid={Uri.EscapeDataString(item.avid ?? "")}&oid={Uri.EscapeDataString(item.cid ?? "")}&_={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
            using var response = await client.GetAsync(url, cancellation);
            response.EnsureSuccessStatusCode();
            var reply = DmWebViewReply.Parser.ParseFrom(await response.Content.ReadAsByteArrayAsync());
            return reply.CommandDms.Select(InteractiveDanmaku.Parse).Where(card => card != null).ToList();
        }

        private async Task LoadInteractiveDanmakuAsync(PlayInfo playItem, bool userRequested = false)
        {
            if (playItem == null || string.IsNullOrEmpty(playItem.cid) ||
                playItem.play_mode == VideoPlayType.Download || playItem.play_mode == VideoPlayType.LoaclFile ||
                m_interactiveDanmaku.Any(card => card.Submitting)) return;
            StopInteractiveDanmakuLoad();
            using var cancellation = new CancellationTokenSource();
            m_interactiveLoadCancellation = cancellation;
            var cid = playItem.cid;
            var user = InteractiveUser;
            try
            {
                var cards = await ReadInteractiveDanmakuAsync(playItem, cancellation.Token);
                if (cancellation.IsCancellationRequested || CurrentPlayItem != playItem || playItem.cid != cid || m_isDisposing ||
                    user != InteractiveUser) return;

                if (user == m_interactiveMetadataUser)
                {
                    foreach (var card in cards)
                    {
                        var previous = m_interactiveDanmaku.FirstOrDefault(item => item.IsGrade == card.IsGrade && item.Id == card.Id);
                        if (previous == null) continue;
                        card.AcknowledgedChoice = previous.AcknowledgedChoice;
                        if (card.SupportsChoice(previous.SelectedChoice))
                            card.SelectedChoice = previous.SelectedChoice;
                    }
                }
                m_interactiveDanmaku.Clear();
                m_interactiveDanmaku.AddRange(cards);
                m_interactiveMetadataUser = user;
                m_interactiveMetadataLoaded = true;
                UpdateInteractiveDanmaku(preserveExpansion: true);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception ex)
            {
                _logger.Warn("互动弹幕加载失败", ex);
                if (userRequested && CurrentPlayItem == playItem && playItem.cid == cid && !m_isDisposing)
                    NotificationShowExtensions.ShowMessageToast("无法刷新互动弹幕结果，请稍后再试");
            }
            finally
            {
                if (m_interactiveLoadCancellation == cancellation) m_interactiveLoadCancellation = null;
            }
        }

        private void UpdateInteractiveDanmaku(double? position = null, bool preserveExpansion = false)
        {
            if (m_visibleInteractiveDanmaku == null && (!CanShowInteractiveDanmaku || m_interactiveDanmaku.Count == 0)) return;

            var milliseconds = (position ?? GetCurrentPosition()) * 1000;
            var card = CanShowInteractiveDanmaku ? m_interactiveDanmaku.FirstOrDefault(item => item.VisibleAt(milliseconds)) : null;
            if (m_visibleInteractiveDanmaku != card)
            {
                m_interactiveExpanded = preserveExpansion && m_interactiveExpanded && card != null &&
                    m_visibleInteractiveDanmaku?.Command.Id == card.Command.Id &&
                    m_visibleInteractiveDanmaku.IsGrade == card.IsGrade;
                m_visibleInteractiveDanmaku = card;
                InteractiveDanmakuOptions.Children.Clear();
                if (card != null)
                {
                    InteractiveDanmakuCapsuleText.Text = card.IsGrade
                        ? $"打分 · {card.Question}"
                        : card.Question;
                    if (m_interactiveExpanded) RenderInteractiveDanmaku(card);
                }
                SetInteractiveDanmakuVisibility();
            }

            if (card != null && !m_interactiveExpanded)
                InteractiveDanmakuRemainingTime.Value = Math.Min(100, Math.Ceiling(100 * (card.Command.Progress + (long)card.Duration - milliseconds) / card.Duration));
        }

        private void RenderInteractiveDanmaku(InteractiveDanmaku card)
        {
            InteractiveDanmakuQuestion.Text = card.Question;
            InteractiveDanmakuOptions.Children.Clear();
            var action = card.IsGrade ? "打分" : "投票";
            var editable = card.Participation == 0 && !card.Submitting && !card.Uncertain;
            var submit = new Button
            {
                Content = card.Submitting ? "提交中…" : $"提交{action}",
                Margin = new Thickness(0, 6, 0, 0),
                IsEnabled = editable && card.SupportsChoice(card.SelectedChoice)
            };
            submit.Click += async (_, _) => await SubmitInteractiveDanmakuAsync(card, card.SelectedChoice);

            if (card.IsGrade) RenderInteractiveGrade(card, submit, editable);
            else RenderInteractiveVote(card, submit, editable);
            if (card.Participation == 0) InteractiveDanmakuOptions.Children.Add(submit);

            var refresh = new Button
            {
                Content = card.Uncertain ? "提交结果未确认，刷新结果" : $"刷新{action}结果",
                Margin = new Thickness(0, 6, 0, 0),
                IsEnabled = !card.Submitting
            };
            refresh.Click += async (_, _) =>
            {
                refresh.IsEnabled = false;
                await LoadInteractiveDanmakuAsync(CurrentPlayItem, userRequested: true);
                refresh.IsEnabled = true;
            };
            InteractiveDanmakuOptions.Children.Add(refresh);
        }

        private void RenderInteractiveVote(InteractiveDanmaku card, Button submit, bool editable)
        {
            foreach (var option in card.Options)
            {
                if (card.Participation != 0)
                {
                    InteractiveDanmakuOptions.Children.Add(new TextBlock
                    {
                        Text = $"{(card.Participation == option.Id ? "✓ " : "")}{option.Description} · {option.Count} 票",
                        Foreground = InteractiveDanmakuQuestion.Foreground,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 4, 0, 0)
                    });
                    continue;
                }

                var choice = new RadioButton
                {
                    Content = new TextBlock { Text = option.Description, TextWrapping = TextWrapping.Wrap },
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Foreground = InteractiveDanmakuQuestion.Foreground,
                    Margin = new Thickness(0, 4, 0, 0),
                    IsChecked = card.SelectedChoice == option.Id,
                    IsEnabled = editable && !option.RequiresText
                };
                choice.Checked += (_, _) =>
                {
                    card.SelectedChoice = option.Id;
                    submit.IsEnabled = editable && card.SupportsChoice(option.Id);
                };
                InteractiveDanmakuOptions.Children.Add(choice);
            }
        }

        private void RenderInteractiveGrade(InteractiveDanmaku card, Button submit, bool editable)
        {
            var score = card.Participation == 0 ? card.SelectedChoice : card.Participation;
            var stars = new RatingControl
            {
                Value = score > 0 ? score / 2.0 : -1,
                IsReadOnly = !editable,
                IsClearEnabled = false,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            AutomationProperties.SetName(stars, "弹幕评分，满分五星");
            AutomationProperties.SetAutomationId(stars, "Player.InteractiveDanmakuRating");
            var scoreText = new TextBlock
            {
                Text = card.Participation > 0 ? $"我的评分 {score}/10" : score > 0 ? $"{score}/10" : "",
                Foreground = InteractiveDanmakuQuestion.Foreground,
                VerticalAlignment = VerticalAlignment.Center
            };
            stars.ValueChanged += (sender, _) =>
            {
                var choice = (int)(sender.Value * 2);
                card.SelectedChoice = card.SupportsChoice(choice) ? choice : 0;
                scoreText.Text = card.SelectedChoice > 0 ? $"{card.SelectedChoice}/10" : "";
                submit.IsEnabled = editable && card.SelectedChoice > 0;
            };
            var rating = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            rating.Children.Add(stars);
            rating.Children.Add(scoreText);
            InteractiveDanmakuOptions.Children.Add(rating);
            InteractiveDanmakuOptions.Children.Add(new TextBlock
            {
                Text = $"平均评分 {card.AverageGrade?.ToString("F1") ?? "—"}/10 · {card.GradeCount?.ToString() ?? "—"} 人",
                Foreground = InteractiveDanmakuQuestion.Foreground,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            });
        }

        private bool CanSubmitInteractiveDanmaku(InteractiveDanmaku card, PlayInfo item, string cid, double progress) =>
            !m_isDisposing && CurrentPlayItem == item && item?.cid == cid && CanShowInteractiveDanmaku &&
            m_interactiveExpanded && m_visibleInteractiveDanmaku == card && card.VisibleAt(progress) &&
            !card.Uncertain && card.Participation == 0;

        private async Task SubmitInteractiveDanmakuAsync(InteractiveDanmaku card, int choice)
        {
            var item = CurrentPlayItem;
            var cid = item?.cid;
            if (item == null || !card.SupportsChoice(choice) || m_interactiveDanmaku.Any(other => other.Submitting) ||
                !CanSubmitInteractiveDanmaku(card, item, cid, GetCurrentPosition() * 1000)) return;

            StopInteractiveDanmakuLoad();
            card.Submitting = true;
            RenderInteractiveDanmaku(card);
            var action = card.IsGrade ? "打分" : "投票";
            var attempted = false;
            var refresh = false;
            try
            {
                if (!await BiliExtensions.ActionCheckLogin()) return;
                var user = InteractiveUser;
                if (user != m_interactiveMetadataUser)
                {
                    refresh = true;
                    return;
                }

                if (card.IsGrade)
                {
                    var cards = await ReadInteractiveDanmakuAsync(item, CancellationToken.None);
                    var fresh = cards.FirstOrDefault(other => other.IsGrade && other.Id == card.Id);
                    if (fresh == null) throw new InvalidOperationException("评分卡片已无法读取");
                    if (fresh.Participation != 0 && user == InteractiveUser)
                    {
                        card.AcknowledgedChoice = fresh.Participation;
                        refresh = true;
                        return;
                    }
                }

                var progress = GetCurrentPosition() * 1000;
                if (user != InteractiveUser || !CanSubmitInteractiveDanmaku(card, item, cid, progress)) return;
                var api = new DanmakuApi();
                var request = card.IsGrade
                    ? api.Grade(item.avid, cid, card.Id, choice, (int)progress)
                    : api.Vote(item.avid, cid, card.Id, card.Command.Id, choice, (int)progress, card.VoteType);

                using var client = CreateInteractiveDanmakuClient();
                using var body = new StringContent(request.body, System.Text.Encoding.UTF8, "application/x-www-form-urlencoded");
                attempted = true;
                using var response = await client.PostAsync(request.baseUrl, body);
                response.EnsureSuccessStatusCode();
                var result = JObject.Parse(await response.Content.ReadAsStringAsync());
                if (result.Value<int?>("code") != 0)
                    throw new InvalidOperationException(result.Value<string>("message") ?? "提交结果未确认");

                card.AcknowledgedChoice = choice;
                if (card.IsGrade) refresh = true;
                else card.Options.First(option => option.Id == choice).Count++;
                if (CurrentPlayItem == item && item.cid == cid && user == InteractiveUser && !m_isDisposing)
                    NotificationShowExtensions.ShowMessageToast($"{action}成功");
            }
            catch (Exception ex)
            {
                card.Uncertain = attempted;
                _logger.Warn($"{action}弹幕{(attempted ? "提交结果未确认" : "提交准备失败")}", ex);
                if (CurrentPlayItem == item && item.cid == cid && !m_isDisposing)
                    NotificationShowExtensions.ShowMessageToast(attempted ? $"{action}结果未确认，请刷新结果" : $"无法提交{action}，请稍后再试");
            }
            finally
            {
                card.Submitting = false;
                if (CurrentPlayItem == item && item.cid == cid && !m_isDisposing && m_interactiveDanmaku.Contains(card))
                {
                    if (m_visibleInteractiveDanmaku == card && m_interactiveExpanded) RenderInteractiveDanmaku(card);
                    if (refresh && CanShowInteractiveDanmaku) await LoadInteractiveDanmakuAsync(item);
                }
            }
        }
    }
}
