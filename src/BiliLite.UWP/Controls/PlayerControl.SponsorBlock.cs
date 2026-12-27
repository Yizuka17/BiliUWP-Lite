using BiliLite.Extensions.Notifications;
using BiliLite.Models.Common;
using BiliLite.Models.Common.Player;
using BiliLite.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace BiliLite.Controls
{
    public sealed partial class PlayerControl
    {
        internal const string DefaultSponsorBlockApi = "https://www.bsbsb.top/api";
        private sealed class SponsorSegment
        {
            public string Uuid;
            public string Category;
            public string ActionType;
            public double Start;
            public double End;
            public int Votes;
            public bool HasSkipped;
            public bool PromptShown;
            public string Label => $"{CategoryNames[Category]} · {TimeSpan.FromSeconds(Start):hh\\:mm\\:ss}–{TimeSpan.FromSeconds(End):hh\\:mm\\:ss}";
        }
        private static readonly Dictionary<string, string> CategoryNames = SponsorBlockPreferences.Categories.ToDictionary(x => x.Key, x => x.Name);
        private List<SponsorSegment> m_sponsorSegments = new List<SponsorSegment>();
        private readonly List<SponsorSegment> m_sponsorDrafts = new List<SponsorSegment>();
        private string m_sponsorVideoKey;
        private double? m_sponsorMarkStart;
        private double? m_sponsorMarkEnd;

        private Uri SponsorApi(string endpoint)
        {
            var value = SettingService.GetValue(SettingConstants.Player.SPONSOR_BLOCK_API, DefaultSponsorBlockApi).TrimEnd('/');
            if (string.IsNullOrWhiteSpace(value)) value = DefaultSponsorBlockApi;
            if (!value.EndsWith("/api", StringComparison.OrdinalIgnoreCase)) value += "/api";
            if (!Uri.TryCreate(value + "/" + endpoint, UriKind.Absolute, out var uri) ||
                (uri.Scheme != "https" && uri.Scheme != "http")) throw new InvalidOperationException("空降助手服务器地址无效");
            return uri;
        }

        private static HttpClient CreateSponsorClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "BiliLite/4.8");
            return client;
        }

        private static string GetSponsorUserId()
        {
            var id = SettingService.GetValue(SettingConstants.Player.SPONSOR_BLOCK_USER_ID, "");
            if (!string.IsNullOrEmpty(id)) return id;
            id = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
            SettingService.SetValue(SettingConstants.Player.SPONSOR_BLOCK_USER_ID, id);
            return id;
        }

        private void ResetSponsorSegments()
        {
            m_playerToastService?.KeepClose("SkipSponsor");
            m_sponsorVideoKey = CurrentPlayItem == null ? null : $"{CurrentPlayItem.bvid}|{CurrentPlayItem.cid}";
            m_sponsorSegments.Clear();
            BottomProgress.SetSegments(null);
            CompactProgress.SetSegments(null);
            m_sponsorDrafts.Clear();
            m_sponsorMarkStart = null;
            m_sponsorMarkEnd = null;
        }

        private async Task LoadBuiltinSponsorSegmentsAsync(bool force = false)
        {
            if (CurrentPlayItem == null || string.IsNullOrEmpty(CurrentPlayItem.bvid) ||
                (!force && !SettingService.GetValue(SettingConstants.Player.SPONSOR_BLOCK, SettingConstants.Player.DEFAULT_SPONSOR_BLOCK))) return;
            var item = CurrentPlayItem;
            var key = $"{item.bvid}|{item.cid}";
            try
            {
                var url = SponsorApi("skipSegments").AbsoluteUri + $"?videoID={Uri.EscapeDataString(item.bvid)}&cid={Uri.EscapeDataString(item.cid)}";
                using var client = CreateSponsorClient();
                using var response = await client.GetAsync(url);
                if (CurrentPlayItem != item || key != m_sponsorVideoKey || m_isDisposing) return;
                if (response.StatusCode == HttpStatusCode.NotFound) { m_sponsorSegments.Clear(); UpdateSponsorTimeline(); return; }
                response.EnsureSuccessStatusCode();
                var data = JArray.Parse(await response.Content.ReadAsStringAsync());
                if (CurrentPlayItem != item || key != m_sponsorVideoKey || m_isDisposing) return;
                var segments = new List<SponsorSegment>();
                foreach (var row in data.OfType<JObject>())
                {
                    if (row["segment"] is not JArray range || range.Count != 2) continue;
                    if (row.Value<string>("actionType") == "full") continue;
                    var category = row.Value<string>("category");
                    var start = range[0].Value<double>();
                    var end = range[1].Value<double>();
                    if (!CategoryNames.ContainsKey(category ?? "") || !ValidSponsorRange(start, end, category)) continue;
                    if (row["cid"] != null && row.Value<string>("cid") != item.cid) continue;
                    segments.Add(new SponsorSegment { Start = start, End = end, Category = category,
                        ActionType = row.Value<string>("actionType") ?? "skip", Uuid = row.Value<string>("UUID"), Votes = row.Value<int?>("votes") ?? 0 });
                }
                m_sponsorSegments = segments.OrderBy(x => x.Start).ToList();
                UpdateSponsorTimeline();
            }
            catch (Exception ex)
            {
                _logger.Warn("空降助手片段加载失败", ex);
                if (force) NotificationShowExtensions.ShowMessageToast("片段加载失败：" + ex.Message);
            }
        }

        private bool ValidSponsorRange(double start, double end, string category)
        {
            var duration = Math.Max(GetCurrentDuration(), CurrentPlayItem?.duration ?? 0);
            return !double.IsNaN(start) && !double.IsNaN(end) && !double.IsInfinity(start) && !double.IsInfinity(end) &&
                duration > 0 && start >= 0 && end <= duration && (category == "poi_highlight" ? end == start : end > start);
        }

        private void UpdateSponsorTimeline()
        {
            var enabled = SettingService.GetValue(SettingConstants.Player.SPONSOR_BLOCK, false);
            var minimum = SettingService.GetValue(SponsorBlockPreferences.MinDuration, 0.0);
            var timeline = enabled ? m_sponsorSegments.Where(x =>
                SponsorBlockPreferences.GetPolicy(x.Category) != SponsorSkipPolicy.Disabled &&
                (x.Start == x.End || x.End - x.Start >= minimum)).Select(x => new PlayerProgressBar.TimelineSegment
                {
                    Start = x.Start, End = x.End,
                    Color = SponsorBlockPreferences.GetColor(SponsorBlockPreferences.Categories.First(c => c.Key == x.Category))
                }).ToList() : null;
            BottomProgress.SetSegments(timeline);
            CompactProgress.SetSegments(timeline);
        }

        private void CheckBuiltinSponsorSegments()
        {
            if (m_playerSponsorBlockControl != null || !SettingService.GetValue(SettingConstants.Player.SPONSOR_BLOCK, false)) return;
            var position = GetCurrentPosition();
            var minimum = SettingService.GetValue(SponsorBlockPreferences.MinDuration, 0.0);
            foreach (var segment in m_sponsorSegments.Where(x => x.ActionType == "skip" && x.End > x.Start && x.End - x.Start >= minimum))
            {
                var policy = SponsorBlockPreferences.GetPolicy(segment.Category);
                if (!PlaybackTiming.IsInsideSegment(position, segment.Start, segment.End))
                {
                    segment.PromptShown = false;
                    continue;
                }
                if (policy == SponsorSkipPolicy.Disabled || policy == SponsorSkipPolicy.ShowOnly ||
                    (policy == SponsorSkipPolicy.Once && segment.HasSkipped)) continue;
                var skip = new PlayerSkipItem { Start = segment.Start, End = segment.End, Category = segment.Category, Cid = CurrentPlayItem?.cid };
                if (policy == SponsorSkipPolicy.Manual)
                {
                    if (!segment.PromptShown)
                    {
                        segment.PromptShown = true;
                        m_playerToastService.Show("SkipSponsor", $"跳过{CategoryNames[segment.Category]}？", (long)Math.Min(10000, (segment.End - position) * 1000), skip, true, onSkip: () => {
                            segment.HasSkipped = true;
                            if (SettingService.GetValue(SponsorBlockPreferences.TrackSkips, false)) _ = TrackSponsorSkipAsync(segment.Uuid);
                        });
                    }
                }
                else if (SponsorBlockPreferences.ShouldAutoSkip(policy, segment.HasSkipped))
                {
                    segment.HasSkipped = true;
                    SetPosition(segment.End);
                    if (SettingService.GetValue(SponsorBlockPreferences.ShowToast, true))
                        m_playerToastService.Show("SkipSponsor", $"已跳过{CategoryNames[segment.Category]}", seg: skip);
                    if (SettingService.GetValue(SponsorBlockPreferences.TrackSkips, false)) _ = TrackSponsorSkipAsync(segment.Uuid);
                    break;
                }
            }
        }

        private async Task TrackSponsorSkipAsync(string uuid)
        {
            if (string.IsNullOrWhiteSpace(uuid)) return;
            try
            {
                using var client = CreateSponsorClient();
                using var response = await client.PostAsync(SponsorApi("viewedVideoSponsorTime"),
                    new StringContent(JsonConvert.SerializeObject(new { UUID = uuid }), Encoding.UTF8, "application/json"));
                response.EnsureSuccessStatusCode();
            }
            catch (Exception ex) { _logger.Warn("空降统计上传失败", ex); }
        }

        private async void SponsorBlockButton_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentPlayItem == null || string.IsNullOrEmpty(CurrentPlayItem.bvid))
            {
                NotificationShowExtensions.ShowMessageToast("当前视频不支持提交空降片段");
                return;
            }
            var item = CurrentPlayItem;
            var startBox = new TextBox { Header = "开始（秒或 hh:mm:ss）", Text = (m_sponsorMarkStart ?? GetCurrentPosition()).ToString("0.###", CultureInfo.InvariantCulture) };
            var endBox = new TextBox { Header = "结束（秒或 hh:mm:ss）", Text = (m_sponsorMarkEnd ?? GetCurrentPosition()).ToString("0.###", CultureInfo.InvariantCulture) };
            var categoryBox = new ComboBox { Header = "片段类型", ItemsSource = CategoryNames.ToList(), DisplayMemberPath = "Value", SelectedValuePath = "Key", SelectedIndex = 0 };
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var list = new StackPanel();
            var drafts = new StackPanel();
            var panel = new StackPanel { Spacing = 8, Width = 390 };
            var dialog = new ContentDialog { Title = "空降助手 · 标记与提交", PrimaryButtonText = "提交已标记片段", CloseButtonText = "关闭", IsPrimaryButtonEnabled = m_sponsorDrafts.Count > 0 };
            panel.Children.Add(new TextBlock { Text = "标记开始、结束和类型，预览确认后再提交。草稿仅保留在当前分 P。", TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(startBox); panel.Children.Add(endBox); panel.Children.Add(categoryBox);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            Button AddAction(string text, Action click)
            {
                var button = new Button { Content = text };
                button.Click += (_, _) => click(); actions.Children.Add(button); return button;
            }
            AddAction("标记开始", () => { m_sponsorMarkStart = GetCurrentPosition(); startBox.Text = m_sponsorMarkStart.Value.ToString("0.###", CultureInfo.InvariantCulture); });
            AddAction("标记结束", () => { m_sponsorMarkEnd = GetCurrentPosition(); endBox.Text = m_sponsorMarkEnd.Value.ToString("0.###", CultureInfo.InvariantCulture); });
            bool ReadRange(out double start, out double end)
            {
                bool Parse(string text, out double seconds)
                {
                    if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)) return true;
                    if (TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out var time)) { seconds = time.TotalSeconds; return true; }
                    return false;
                }
                var validStart = Parse(startBox.Text, out start); var validEnd = Parse(endBox.Text, out end);
                if (!validStart || !validEnd || !ValidSponsorRange(start, end, categoryBox.SelectedValue as string))
                { status.Text = "请输入视频范围内的有效时间，结束须晚于开始；精彩时刻的开始和结束须相同。"; return false; }
                return true;
            }
            void RenderDrafts()
            {
                drafts.Children.Clear();
                foreach (var segment in m_sponsorDrafts.ToList())
                {
                    var remove = new Button { Content = "移除 " + segment.Label, HorizontalAlignment = HorizontalAlignment.Stretch };
                    remove.Click += (_, _) => { m_sponsorDrafts.Remove(segment); RenderDrafts(); };
                    drafts.Children.Add(remove);
                }
                dialog.IsPrimaryButtonEnabled = m_sponsorDrafts.Count > 0;
            }
            AddAction("加入草稿", () =>
            {
                if (!ReadRange(out var start, out var end)) return;
                var category = (string)categoryBox.SelectedValue;
                m_sponsorDrafts.Add(new SponsorSegment { Start = start, End = end, Category = category, ActionType = category == "poi_highlight" ? "poi" : "skip" });
                status.Text = "已加入草稿，请确认后提交"; RenderDrafts();
            });
            panel.Children.Add(actions);
            var preview = new Button { Content = "从标记开始前 2 秒预览" };
            preview.Click += async (_, _) =>
            {
                if (!ReadRange(out var start, out var end)) return;
                m_sponsorMarkStart = start; m_sponsorMarkEnd = end;
                dialog.Hide(); SetPosition(Math.Max(0, start - 2)); await Play();
            };
            panel.Children.Add(preview); panel.Children.Add(drafts); panel.Children.Add(status);
            var refresh = new Button { Content = "刷新已提交片段" };
            async Task RefreshSegments()
            {
                await LoadBuiltinSponsorSegmentsAsync(true);
                if (CurrentPlayItem != item) return;
                list.Children.Clear();
                foreach (var segment in m_sponsorSegments)
                {
                    var row = new StackPanel { Spacing = 4 };
                    row.Children.Add(new TextBlock { Text = segment.Label + $" · {segment.Votes} 票", TextWrapping = TextWrapping.Wrap });
                    var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                    var jump = new Button { Content = "预览" }; jump.Click += async (_, _) => { dialog.Hide(); SetPosition(Math.Max(0, segment.Start - 2)); await Play(); };
                    buttons.Children.Add(jump);
                    foreach (var voteType in new[] { 1, 0 })
                    {
                        var vote = new Button { Content = voteType == 1 ? "赞成" : "反对" };
                        vote.Click += async (_, _) =>
                        {
                            vote.IsEnabled = false;
                            try
                            {
                                using var client = CreateSponsorClient();
                                var url = SponsorApi("voteOnSponsorTime").AbsoluteUri + $"?UUID={Uri.EscapeDataString(segment.Uuid)}&type={voteType}&userID={GetSponsorUserId()}";
                                using var response = await client.PostAsync(url, new StringContent("")); response.EnsureSuccessStatusCode();
                                status.Text = "片段评价已提交";
                            }
                            catch (Exception ex) { status.Text = "评价结果未确认，请刷新片段后再试：" + ex.Message; }
                        };
                        buttons.Children.Add(vote);
                    }
                    row.Children.Add(buttons); list.Children.Add(row);
                }
                if (m_sponsorSegments.Count == 0) list.Children.Add(new TextBlock { Text = "当前分 P 暂无片段" });
            }
            refresh.Click += async (_, _) => await RefreshSegments();
            panel.Children.Add(refresh); panel.Children.Add(list); RenderDrafts();
            dialog.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            dialog.PrimaryButtonClick += async (_, args) =>
            {
                args.Cancel = true;
                if (CurrentPlayItem != item || !m_sponsorDrafts.Any() || m_sponsorDrafts.Any(x => !ValidSponsorRange(x.Start, x.End, x.Category)))
                { status.Text = "视频已改变或草稿时间无效，请重新标记"; return; }
                var deferral = args.GetDeferral();
                dialog.IsPrimaryButtonEnabled = false;
                try
                {
                    var body = new { videoID = item.bvid, cid = item.cid, userID = GetSponsorUserId(), userAgent = "BiliLite/4.8", videoDuration = GetCurrentDuration(),
                        segments = m_sponsorDrafts.Select(x => new { segment = new[] { x.Start, x.End }, category = x.Category, actionType = x.ActionType }).ToArray() };
                    using var client = CreateSponsorClient();
                    using var response = await client.PostAsync(SponsorApi("skipSegments"), new StringContent(JsonConvert.SerializeObject(body), Encoding.UTF8, "application/json"));
                    response.EnsureSuccessStatusCode();
                    m_sponsorDrafts.Clear(); RenderDrafts(); status.Text = "片段提交成功";
                    await RefreshSegments();
                }
                catch (Exception ex) { status.Text = "提交结果未确认，草稿已保留，请先刷新检查是否已提交：" + ex.Message; }
                finally { deferral.Complete(); }
            };
            _ = RefreshSegments();
            await NotificationShowExtensions.ShowContentDialog(dialog);
        }
    }
}
