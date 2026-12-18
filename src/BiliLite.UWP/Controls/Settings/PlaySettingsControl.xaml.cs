
using BiliLite.Controls.Dialogs;
using BiliLite.Extensions.Notifications;
using BiliLite.Models.Common;
using BiliLite.Models.Common.Player;
using BiliLite.Services;
using BiliLite.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using BiliLite.Modules.ExtraInterface;
using BiliLite.Modules;
using BiliLite.Player.RangeDownload;
using BiliLite.Models.Common.Video;
using System.Collections.Generic;

//https://go.microsoft.com/fwlink/?LinkId=234236 上介绍了“用户控件”项模板

namespace BiliLite.Controls.Settings
{
    public sealed partial class PlaySettingsControl : UserControl
    {
        private readonly PlaySettingsControlViewModel m_viewModel;
        private readonly PlaySpeedMenuService m_playSpeedMenuService;
        private readonly RealPlayerTypes m_realPlayerTypes = new RealPlayerTypes();
        private readonly RealPlayerTypeOption[] m_livePlayerTypes = LivePlayerTypeOptions.Options;
        private readonly ISponsorBlockService m_sponsorBlockService;
        private static readonly ILogger _logger = GlobalLogger.FromCurrentType();

        public PlaySettingsControl()
        {
            try
            {
                m_viewModel = App.ServiceProvider.GetRequiredService<PlaySettingsControlViewModel>();
                m_playSpeedMenuService = App.ServiceProvider.GetRequiredService<PlaySpeedMenuService>();
                m_sponsorBlockService = App.ServiceProvider.GetService<ISponsorBlockService>();
                InitializeComponent();
                LoadPlayer();
            }
            catch (Exception ex)
            {
                _logger.Warn("播放设置加载失败", ex);
            }
        }

        private void LoadSponsorDetails()
        {
            void AddSwitch(string title, string key, bool defaultValue, string description = null)
            {
                var row = new Grid { ColumnSpacing = 16 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
                var control = new ToggleSwitch { IsOn = SettingService.GetValue(key, defaultValue), Margin = new Thickness(0), OnContent = "开", OffContent = "关" };
                Grid.SetColumn(control, 1); row.Children.Add(control);
                control.Toggled += (_, _) => SettingService.SetValue(key, control.IsOn);
                SponsorDetailOptions.Children.Add(row);
                if (description != null) SponsorDetailOptions.Children.Add(new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, Opacity = 0.7 });
            }
            AddSwitch("显示跳过提示", SponsorBlockPreferences.ShowToast, true);
            AddSwitch("跳过次数统计跟踪", SponsorBlockPreferences.TrackSkips, false, "开启后向服务器发送已跳过片段的 ID，帮助贡献者统计节省的时间。");
            var limit = new TextBox { Header = "最短片段时长（秒，短于此值的片段将被忽略）", Text = SettingService.GetValue(SponsorBlockPreferences.MinDuration, 0.0).ToString(), Width = 440, HorizontalAlignment = HorizontalAlignment.Left };
            limit.LostFocus += (_, _) =>
            {
                if (double.TryParse(limit.Text, out var value) && value >= 0 && !double.IsInfinity(value)) SettingService.SetValue(SponsorBlockPreferences.MinDuration, value);
                else limit.Text = SettingService.GetValue(SponsorBlockPreferences.MinDuration, 0.0).ToString();
            };
            SponsorDetailOptions.Children.Add(limit);
            var id = SettingService.GetValue(SettingConstants.Player.SPONSOR_BLOCK_USER_ID, "");
            if (string.IsNullOrEmpty(id)) { id = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"); SettingService.SetValue(SettingConstants.Player.SPONSOR_BLOCK_USER_ID, id); }
            var user = new AutoSuggestBox { Header = "空降助手用户 ID", Text = id, QueryIcon = new SymbolIcon(Symbol.Accept) };
            user.QuerySubmitted += (_, _) =>
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(user.Text, @"^[a-zA-Z0-9]{30,}$")) SettingService.SetValue(SettingConstants.Player.SPONSOR_BLOCK_USER_ID, user.Text);
                else NotificationShowExtensions.ShowMessageToast("用户 ID 需为至少 30 位字母或数字");
            };
            SponsorDetailOptions.Children.Add(user);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var check = new Button { Content = "检查服务器" };
            var stats = new Button { Content = "查看贡献统计" };
            var regenerate = new Button { Content = "随机生成用户 ID" };
            var state = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.7 };
            regenerate.Click += (_, _) => { user.Text = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"); SettingService.SetValue(SettingConstants.Player.SPONSOR_BLOCK_USER_ID, user.Text); };
            async Task CheckServer(bool statistics)
            {
                check.IsEnabled = stats.IsEnabled = false;
                try
                {
                    var server = SettingService.GetValue(SettingConstants.Player.SPONSOR_BLOCK_API, PlayerControl.DefaultSponsorBlockApi).TrimEnd('/');
                    if (string.IsNullOrWhiteSpace(server)) server = PlayerControl.DefaultSponsorBlockApi;
                    if (!server.EndsWith("/api", StringComparison.OrdinalIgnoreCase)) server += "/api";
                    var endpoint = statistics ? "userInfo?userID=" + Uri.EscapeDataString(SettingService.GetValue(SettingConstants.Player.SPONSOR_BLOCK_USER_ID, "")) +
                        "&values=" + Uri.EscapeDataString("[\"viewCount\",\"minutesSaved\",\"segmentCount\"]") : "status/uptime";
                    using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                    using var response = await client.GetAsync(server + "/" + endpoint);
                    response.EnsureSuccessStatusCode();
                    if (statistics)
                    {
                        var data = Newtonsoft.Json.Linq.JObject.Parse(await response.Content.ReadAsStringAsync());
                        state.Text = $"贡献片段：{data["segmentCount"] ?? 0}；帮助跳过：{data["viewCount"] ?? 0} 次；节省时间：{data["minutesSaved"] ?? 0} 分钟";
                    }
                    else state.Text = "服务器连接正常";
                }
                catch (Exception ex) { state.Text = "请求失败：" + ex.Message; }
                finally { check.IsEnabled = stats.IsEnabled = true; }
            }
            check.Click += async (_, _) => await CheckServer(false);
            stats.Click += async (_, _) => await CheckServer(true);
            tools.Children.Add(check); tools.Children.Add(stats); tools.Children.Add(regenerate);
            SponsorDetailOptions.Children.Add(tools); SponsorDetailOptions.Children.Add(state);
            foreach (var category in SponsorBlockPreferences.Categories)
            {
                var row = new Grid { ColumnSpacing = 16, Margin = new Thickness(0, 4, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = category.Name, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
                var policy = new ComboBox { ItemsSource = SponsorBlockPreferences.Policies, SelectedIndex = (int)SponsorBlockPreferences.GetPolicy(category.Key), MinWidth = 140 };
                policy.SelectionChanged += (_, _) => { if (policy.SelectedIndex >= 0) SettingService.SetValue("SponsorPolicy." + category.Key, policy.SelectedIndex); };
                Grid.SetColumn(policy, 1); row.Children.Add(policy);
                var color = new Windows.UI.Xaml.Controls.ColorPicker { Color = SponsorBlockPreferences.GetColor(category), IsAlphaEnabled = false };
                var swatch = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(4), Background = new Windows.UI.Xaml.Media.SolidColorBrush(color.Color) };
                var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                label.Children.Add(swatch); label.Children.Add(new TextBlock { Text = "颜色", VerticalAlignment = VerticalAlignment.Center });
                var button = new Button { Content = label, Flyout = new Flyout { Content = color } };
                color.ColorChanged += (_, args) => { SponsorBlockPreferences.SaveColor(category.Key, args.NewColor); swatch.Background = new Windows.UI.Xaml.Media.SolidColorBrush(args.NewColor); };
                Grid.SetColumn(button, 2); row.Children.Add(button);
                SponsorDetailOptions.Children.Add(row);
            }
        }

        private void LoadPlayer()
        {
            cbDefaultQuality.ItemsSource = QualityConstants.Dictionary.ToList();
            cbDefaultQuality.SelectedValue = SettingService.GetValue(SettingConstants.Player.DEFAULT_QUALITY, 80);
            cbDefaultQuality.SelectionChanged += (_, _) =>
            {
                if (cbDefaultQuality.SelectedValue is int value)
                    SettingService.SetValue(SettingConstants.Player.DEFAULT_QUALITY, value);
            };
            var soundQualities = new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(0, "自动（优先普通音质）"),
                new KeyValuePair<int, string>(-1, "最高可用音质")
            };
            soundQualities.AddRange(SoundQualityConstants.Dictionary);
            cbDefaultSoundQuality.ItemsSource = soundQualities;
            var savedSoundQuality = SettingService.GetValue(SettingConstants.Player.DEFAULT_SOUND_QUALITY, 0);
            if (savedSoundQuality == 0 && SettingService.GetValue(SettingConstants.Player.ENABLE_DEFAULT_MAX_SOUND_QUALITY, false)) savedSoundQuality = -1;
            cbDefaultSoundQuality.SelectedValue = savedSoundQuality;
            cbDefaultSoundQuality.SelectionChanged += (_, _) =>
            {
                if (cbDefaultSoundQuality.SelectedValue is int value)
                {
                    SettingService.SetValue(SettingConstants.Player.DEFAULT_SOUND_QUALITY, value);
                    SettingService.SetValue(SettingConstants.Player.ENABLE_DEFAULT_MAX_SOUND_QUALITY, value == -1);
                    SwitchEnableDefaultMaxSoundQuality.IsOn = value == -1;
                }
            };
            swAutoNextVideo.IsOn = SettingService.GetValue(SettingConstants.Player.AUTO_NEXT_VIDEO, true);
            swAutoNextVideo.Toggled += (_, _) => SettingService.SetValue(SettingConstants.Player.AUTO_NEXT_VIDEO, swAutoNextVideo.IsOn);
            swPauseInactiveTab.IsOn = SettingService.GetValue(SettingConstants.Player.PAUSE_WHEN_TAB_INACTIVE, true);
            swPauseInactiveTab.Toggled += (_, _) => SettingService.SetValue(SettingConstants.Player.PAUSE_WHEN_TAB_INACTIVE, swPauseInactiveTab.IsOn);
            cbCodecPriority.ItemsSource = new[] { "跟随优先视频编码" }.Concat(DefaultVideoTypeOptions.FallbackOrders).ToArray();
            swCodecAutoFallback.IsOn = SettingService.GetValue(SettingConstants.Player.CODEC_AUTO_FALLBACK, true);
            swCodecAutoFallback.Toggled += (_, _) => SettingService.SetValue(SettingConstants.Player.CODEC_AUTO_FALLBACK, swCodecAutoFallback.IsOn);
            var savedPriority = SettingService.GetValue(SettingConstants.Player.CODEC_PRIORITY, "");
            cbCodecPriority.SelectedItem = DefaultVideoTypeOptions.FallbackOrders.Contains(savedPriority) ? savedPriority : "跟随优先视频编码";
            cbCodecPriority.SelectionChanged += (_, _) =>
            {
                if (cbCodecPriority.SelectedItem is string value)
                    SettingService.SetValue(SettingConstants.Player.CODEC_PRIORITY, value);
            };

            //播放类型
            var selectedValue = (PlayUrlCodecMode)SettingService.GetValue(SettingConstants.Player.DEFAULT_VIDEO_TYPE,
                (int)DefaultVideoTypeOptions.DEFAULT_VIDEO_TYPE);
            cbVideoType.SelectedItem = DefaultVideoTypeOptions.GetOption(selectedValue);
            cbVideoType.SelectionChanged += (e, args) =>
            {
                if (cbVideoType.SelectedValue is PlayUrlCodecMode value)
                    SettingService.SetValue(SettingConstants.Player.DEFAULT_VIDEO_TYPE, (int)value);

            };

            //优先播放器类型
            var realPlayerType = (RealPlayerType)SettingService.GetValue(SettingConstants.Player.USE_REAL_PLAYER_TYPE,
                (int)SettingConstants.Player.DEFAULT_USE_REAL_PLAYER_TYPE);
            ComboBoxUseRealPlayerType.SelectedItem =
                m_realPlayerTypes.Options.FirstOrDefault(x => x.Value == realPlayerType);
            ComboBoxUseRealPlayerType.SelectionChanged += (e, args) =>
            {
                SettingService.SetValue(SettingConstants.Player.USE_REAL_PLAYER_TYPE,
                    (int)ComboBoxUseRealPlayerType.SelectedValue);
            };

            //直播优先播放器类型
            var m_livePlayerType = (RealPlayerType)SettingService.GetValue(SettingConstants.Player.LIVE_PLAYER_TYPE,
                (int)LivePlayerTypeOptions.DEFAULT_LIVE_PLAYER_MODE);
            cbUseRealPlayerType.SelectedItem =
                m_livePlayerTypes.FirstOrDefault(x => x.Value == m_livePlayerType);
            cbUseRealPlayerType.SelectionChanged += (e, args) =>
            {
                SettingService.SetValue(SettingConstants.Player.LIVE_PLAYER_TYPE,
                    (int)cbUseRealPlayerType.SelectedValue);
            };

            //多线程下载
            SwitchMultiThreadDownload.IsOn = SettingService.GetValue(SettingConstants.Player.MULTI_THREAD_DOWNLOAD,
                SettingConstants.Player.DEFAULT_MULTI_THREAD_DOWNLOAD);
            SwitchMultiThreadDownload.Loaded += (sender, e) =>
            {
                SwitchMultiThreadDownload.Toggled += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.MULTI_THREAD_DOWNLOAD,
                        SwitchMultiThreadDownload.IsOn);
                };
            };
            var threadOptions = MultiThreadRangeDownloader.ThreadOptions.ToList();
            ComboBoxMultiThreadDownloadThreads.ItemsSource = threadOptions;
            ComboBoxMultiThreadDownloadThreads.SelectedIndex = Math.Max(0, threadOptions.IndexOf(SettingService.GetValue(
                SettingConstants.Player.MULTI_THREAD_DOWNLOAD_THREADS,
                SettingConstants.Player.DEFAULT_MULTI_THREAD_DOWNLOAD_THREADS)));
            ComboBoxMultiThreadDownloadThreads.SelectionChanged += (e, args) =>
            {
                if (ComboBoxMultiThreadDownloadThreads.SelectedIndex < 0) return;
                SettingService.SetValue(SettingConstants.Player.MULTI_THREAD_DOWNLOAD_THREADS,
                    threadOptions[ComboBoxMultiThreadDownloadThreads.SelectedIndex]);
            };
            ComboBoxMultiThreadDownloadCdnMode.SelectedIndex = SettingService.GetValue(
                SettingConstants.Player.MULTI_THREAD_DOWNLOAD_CDN_MODE,
                (int)SettingConstants.Player.DEFAULT_MULTI_THREAD_DOWNLOAD_CDN_MODE);
            ComboBoxMultiThreadDownloadCdnMode.SelectionChanged += (e, args) =>
            {
                SettingService.SetValue(SettingConstants.Player.MULTI_THREAD_DOWNLOAD_CDN_MODE,
                    ComboBoxMultiThreadDownloadCdnMode.SelectedIndex);
            };

            //视频倍速
            var speeds = m_playSpeedMenuService.MenuItems
                .Select(x => x.Value)
                .ToList();
            cbVideoSpeed.SelectedIndex = speeds
                .IndexOf(SettingService.GetValue<double>(SettingConstants.Player.DEFAULT_VIDEO_SPEED, 1.0d));
            cbVideoSpeed.Loaded += (sender, e) =>
            {
                cbVideoSpeed.SelectionChanged += (obj, args) =>
                {
                    if (cbVideoSpeed.SelectedIndex == -1) // 空值初始化
                    {
                        speeds = m_playSpeedMenuService.MenuItems
                            .Select(x => x.Value)
                            .ToList();
                        SettingService.SetValue(SettingConstants.Player.DEFAULT_VIDEO_SPEED, 0);
                        cbVideoSpeed.SelectedIndex = 0;
                        return;
                    }

                    SettingService.SetValue(SettingConstants.Player.DEFAULT_VIDEO_SPEED,
                        speeds[cbVideoSpeed.SelectedIndex]);
                };
            };

            //硬解视频
            //swHardwareDecode.IsOn = SettingService.GetValue<bool>(SettingConstants.Player.HARDWARE_DECODING, true);
            //swHardwareDecode.Loaded += new RoutedEventHandler((sender, e) =>
            //{
            //    swHardwareDecode.Toggled += new RoutedEventHandler((obj, args) =>
            //    {
            //        SettingService.SetValue(SettingConstants.Player.HARDWARE_DECODING, swHardwareDecode.IsOn);
            //    });
            //});

            //空降助手
            {
                swSponsorBlock.IsOn = SettingService.GetValue<bool>(SettingConstants.Player.SPONSOR_BLOCK, SettingConstants.Player.DEFAULT_SPONSOR_BLOCK);
                swSponsorBlock.Loaded += (_, _) =>
                {
                    swSponsorBlock.Toggled += (_, _) =>
                    {
                        SettingService.SetValue(SettingConstants.Player.SPONSOR_BLOCK, swSponsorBlock.IsOn);
                    };
                };

                LoadSponsorDetails();

                SpBlockApiTextBox.Text =
                    SettingService.GetValue(
                        SettingConstants.Player.SPONSOR_BLOCK_API, m_sponsorBlockService?.DefaultApiUrl ?? PlayerControl.DefaultSponsorBlockApi);
                SpBlockApiTextBox.Loaded += (_, _) =>
                {
                    SpBlockApiTextBox.QuerySubmitted += (sender, args) =>
                    {
                        var text = sender.Text;
                        if (string.IsNullOrEmpty(text))
                        {
                            NotificationShowExtensions.ShowMessageToast("已取消自定义空降助手Api服务器");
                            SettingService.SetValue(SettingConstants.Player.SPONSOR_BLOCK_API, "");
                            return;
                        }

                        if (!text.EndsWith("/")) text = text.TrimEnd('/');
                        if (!Uri.IsWellFormedUriString(text, UriKind.Absolute))
                        {
                            NotificationShowExtensions.ShowMessageToast("地址格式错误");
                            return;
                        }

                        SettingService.SetValue(SettingConstants.Player.SPONSOR_BLOCK_API, text);
                        sender.Text = text;
                        NotificationShowExtensions.ShowMessageToast("保存成功");
                    };
                };
            }

            //自动播放
            swAutoPlay.IsOn = SettingService.GetValue<bool>(SettingConstants.Player.AUTO_PLAY, false);
            swAutoPlay.Loaded += new RoutedEventHandler((sender, e) =>
            {
                swAutoPlay.Toggled += new RoutedEventHandler((obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.AUTO_PLAY, swAutoPlay.IsOn);
                });
            });
            // 播放前临时下载完整音频
            swPreloadFullAudio.IsOn = SettingService.GetValue<bool>(SettingConstants.Player.PRELOAD_FULL_AUDIO_BEFORE_PLAY, SettingConstants.Player.DEFAULT_PRELOAD_FULL_AUDIO_BEFORE_PLAY);
            swPreloadFullAudio.Loaded += new RoutedEventHandler((sender, e) =>
            {
                swPreloadFullAudio.Toggled += new RoutedEventHandler((obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.PRELOAD_FULL_AUDIO_BEFORE_PLAY, swPreloadFullAudio.IsOn);
                    UpdateVolumeNormalizationControlsState();
                });
            });
            // 音量均衡（依赖播放前完整音频预下载）
            swVolumeNormalization.IsOn = SettingService.GetValue(
                SettingConstants.Player.VOLUME_NORMALIZATION,
                SettingConstants.Player.DEFAULT_VOLUME_NORMALIZATION);
            swVolumeNormalization.Loaded += new RoutedEventHandler((sender, e) =>
            {
                swVolumeNormalization.Toggled += new RoutedEventHandler((obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.VOLUME_NORMALIZATION, swVolumeNormalization.IsOn);
                    UpdateVolumeNormalizationControlsState();
                });
            });

            sliderVolumeNormalizationLoudness.Value = ClampVolumeNormalizationLoudness(SettingService.GetValue(
                SettingConstants.Player.VOLUME_NORMALIZATION_LOUDNESS,
                SettingConstants.Player.DEFAULT_VOLUME_NORMALIZATION_LOUDNESS));
            sliderVolumeNormalizationLoudness.Loaded += (sender, e) =>
            {
                sliderVolumeNormalizationLoudness.ValueChanged += (obj, args) =>
                {
                    var loudness = ClampVolumeNormalizationLoudness(sliderVolumeNormalizationLoudness.Value);
                    txtVolumeNormalizationLoudness.Text = $"{loudness:F1} LUFS";
                    SettingService.SetValue(SettingConstants.Player.VOLUME_NORMALIZATION_LOUDNESS, loudness);
                };
            };
            txtVolumeNormalizationLoudness.Text = $"{sliderVolumeNormalizationLoudness.Value:F1} LUFS";
            UpdateVolumeNormalizationControlsState();
            //播放器自动回落
            swPlayerAutoFallback.IsOn = SettingService.GetValue(
                SettingConstants.Player.AUTO_FALLBACK,
                SettingConstants.Player.DEFAULT_AUTO_FALLBACK);
            swPlayerAutoFallback.Loaded += new RoutedEventHandler((sender, e) =>
            {
                swPlayerAutoFallback.Toggled += new RoutedEventHandler((obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.AUTO_FALLBACK,
                        swPlayerAutoFallback.IsOn);
                });
            });
            //自动回落相关提示
            swPlayerAutoFallbackTip.IsOn = SettingService.GetValue(
                SettingConstants.Player.AUTO_FALLBACK_TIP,
                SettingConstants.Player.DEFAULT_AUTO_FALLBACK_TIP);
            swPlayerAutoFallbackTip.Loaded += new RoutedEventHandler((sender, e) =>
            {
                swPlayerAutoFallbackTip.Toggled += new RoutedEventHandler((obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.AUTO_FALLBACK_TIP,
                        swPlayerAutoFallbackTip.IsOn);
                });
            });
            //自动跳过OP/ED
            SwSkipOpEd.IsOn = SettingService.GetValue(SettingConstants.Player.AUTO_SKIP_OP_ED,
                SettingConstants.Player.DEFAULT_AUTO_SKIP_OP_ED);
            SwSkipOpEd.Loaded += (sender, e) =>
            {
                SwSkipOpEd.Toggled += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.AUTO_SKIP_OP_ED, SwSkipOpEd.IsOn);
                };
            };
            //自动跳转下一P
            swAutoNext.IsOn = SettingService.GetValue<bool>(SettingConstants.Player.AUTO_NEXT, true);
            swAutoNext.Loaded += new RoutedEventHandler((sender, e) =>
            {
                swAutoNext.Toggled += new RoutedEventHandler((obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.AUTO_NEXT, swAutoNext.IsOn);
                });
            });
            //使用其他网站
            //swPlayerSettingUseOtherSite.IsOn = SettingService.GetValue<bool>(SettingConstants.Player.USE_OTHER_SITEVIDEO, false);
            //swPlayerSettingUseOtherSite.Loaded += new RoutedEventHandler((sender, e) =>
            //{
            //    swPlayerSettingUseOtherSite.Toggled += new RoutedEventHandler((obj, args) =>
            //    {
            //        SettingService.SetValue(SettingConstants.Player.USE_OTHER_SITEVIDEO, swPlayerSettingUseOtherSite.IsOn);
            //    });
            //});

            //自动跳转进度
            swPlayerSettingAutoToPosition.IsOn =
                SettingService.GetValue<bool>(SettingConstants.Player.AUTO_TO_POSITION, true);
            swPlayerSettingAutoToPosition.Loaded += new RoutedEventHandler((sender, e) =>
            {
                swPlayerSettingAutoToPosition.Toggled += new RoutedEventHandler((obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.AUTO_TO_POSITION,
                        swPlayerSettingAutoToPosition.IsOn);
                });
            });
            //自动铺满屏幕
            swPlayerSettingAutoFullWindows.IsOn =
                SettingService.GetValue<bool>(SettingConstants.Player.AUTO_FULL_WINDOW, false);
            swPlayerSettingAutoFullWindows.Loaded += new RoutedEventHandler((sender, e) =>
            {
                swPlayerSettingAutoFullWindows.Toggled += new RoutedEventHandler((obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.AUTO_FULL_WINDOW,
                        swPlayerSettingAutoFullWindows.IsOn);
                });
            });
            //默认最大音质
            SwitchEnableDefaultMaxSoundQuality.IsOn = SettingService.GetValue(
                SettingConstants.Player.ENABLE_DEFAULT_MAX_SOUND_QUALITY,
                SettingConstants.Player.DEFAULT_ENABLE_DEFAULT_MAX_SOUND_QUALITY);
            SwitchEnableDefaultMaxSoundQuality.Loaded += (sender, e) =>
            {
                SwitchEnableDefaultMaxSoundQuality.Toggled += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.ENABLE_DEFAULT_MAX_SOUND_QUALITY,
                        SwitchEnableDefaultMaxSoundQuality.IsOn);
                    if (SwitchEnableDefaultMaxSoundQuality.IsOn) cbDefaultSoundQuality.SelectedValue = -1;
                    else if (cbDefaultSoundQuality.SelectedValue is int value && value == -1) cbDefaultSoundQuality.SelectedValue = 0;
                };
            };
            //自动全屏
            swPlayerSettingAutoFullScreen.IsOn =
                SettingService.GetValue<bool>(SettingConstants.Player.AUTO_FULL_SCREEN, false);
            swPlayerSettingAutoFullScreen.Loaded += new RoutedEventHandler((sender, e) =>
            {
                swPlayerSettingAutoFullScreen.Toggled += new RoutedEventHandler((obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.AUTO_FULL_SCREEN,
                        swPlayerSettingAutoFullScreen.IsOn);
                });
            });


            //双击全屏
            SwCenterSwipeFullScreen.IsOn = SettingService.GetValue(SettingConstants.Player.CENTER_SWIPE_FULL_SCREEN, true);
            SwCenterSwipeFullScreen.Toggled += (_, _) => SettingService.SetValue(SettingConstants.Player.CENTER_SWIPE_FULL_SCREEN, SwCenterSwipeFullScreen.IsOn);
            SwFullScreenGestureReverse.IsOn = SettingService.GetValue(SettingConstants.Player.FULL_SCREEN_GESTURE_REVERSE, false);
            SwFullScreenGestureReverse.Toggled += (_, _) => SettingService.SetValue(SettingConstants.Player.FULL_SCREEN_GESTURE_REVERSE, SwFullScreenGestureReverse.IsOn);
            swPlayerSettingDoubleClickFullScreen.IsOn =
                SettingService.GetValue<bool>(SettingConstants.Player.DOUBLE_CLICK_FULL_SCREEN, false);
            swPlayerSettingDoubleClickFullScreen.Loaded += new RoutedEventHandler((sender, e) =>
            {
                swPlayerSettingDoubleClickFullScreen.Toggled += new RoutedEventHandler((obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.DOUBLE_CLICK_FULL_SCREEN,
                        swPlayerSettingDoubleClickFullScreen.IsOn);
                });
            });

            // 支持快捷键自定义后废弃
            //// 方向键右键行为
            //cbPlayerKeyRightAction.SelectedIndex = SettingService.GetValue(SettingConstants.Player.PLAYER_KEY_RIGHT_ACTION, (int)PlayerKeyRightAction.ControlProgress);
            //cbPlayerKeyRightAction.Loaded += (sender, e) =>
            //{
            //    cbPlayerKeyRightAction.SelectionChanged += (obj, args) =>
            //    {
            //        SettingService.SetValue(SettingConstants.Player.PLAYER_KEY_RIGHT_ACTION, cbPlayerKeyRightAction.SelectedIndex);
            //    };
            //};

            // 按住手势行为
            cbPlayerHoldingGestureAction.SelectedIndex =
                SettingService.GetValue(SettingConstants.Player.HOLDING_GESTURE_ACTION, (int)PlayerHoldingAction.None);
            cbPlayerHoldingGestureAction.Loaded += (sender, e) =>
            {
                cbPlayerHoldingGestureAction.SelectionChanged += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.HOLDING_GESTURE_ACTION,
                        cbPlayerHoldingGestureAction.SelectedIndex);
                };
            };

            // 按住手势可被其他手势取消
            swPlayerHoldingGestureCanCancel.IsOn =
                SettingService.GetValue(SettingConstants.Player.HOLDING_GESTURE_CAN_CANCEL, true);
            swPlayerHoldingGestureCanCancel.Loaded += (sender, e) =>
            {
                swPlayerHoldingGestureCanCancel.Toggled += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.HOLDING_GESTURE_CAN_CANCEL,
                        swPlayerHoldingGestureCanCancel.IsOn);
                };
            };

            // 播放器部分选项控件类型设置
            CbToolBarStyleType.SelectedIndex =
                SettingService.GetValue(SettingConstants.Player.PLAYER_TOOL_BAR_STYLE_TYPE, SettingConstants.Player.DEFAULT_PLAYER_TOOL_BAR_STYLE_TYPE);
            CbToolBarStyleType.Loaded += (sender, e) =>
            {
                CbToolBarStyleType.SelectionChanged += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.PLAYER_TOOL_BAR_STYLE_TYPE,
                        CbToolBarStyleType.SelectedIndex);
                };
            };

            // 倍速播放速度
            cbRatePlaySpeed.SelectedIndex =
                SettingConstants.Player.HIGH_RATE_PLAY_SPEED_LIST.IndexOf(
                    SettingService.GetValue(SettingConstants.Player.HIGH_RATE_PLAY_SPEED, 2.0d));
            cbRatePlaySpeed.Loaded += (sender, e) =>
            {
                cbRatePlaySpeed.SelectionChanged += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.HIGH_RATE_PLAY_SPEED,
                        SettingConstants.Player.HIGH_RATE_PLAY_SPEED_LIST[cbRatePlaySpeed.SelectedIndex]);
                };
            };

            // 音量
            SliderVolume.Value = Math.Round((SettingService.GetValue(SettingConstants.Player.PLAYER_VOLUME,
                SettingConstants.Player.DEFAULT_PLAYER_VOLUME)) * 100, 2);
            SliderVolume.Loaded += (sender, e) =>
            {
                SliderVolume.ValueChanged += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.PLAYER_VOLUME, SliderVolume.Value / 100);
                };
            };

            // 锁定播放器音量设置
            SwLockPlayerVolume.IsOn = SettingService.GetValue(SettingConstants.Player.LOCK_PLAYER_VOLUME,
                SettingConstants.Player.DEFAULT_LOCK_PLAYER_VOLUME);
            SwLockPlayerVolume.Loaded += (sender, e) =>
            {
                SwLockPlayerVolume.Toggled += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.LOCK_PLAYER_VOLUME,
                        SwLockPlayerVolume.IsOn);
                };
            };

            // 亮度
            SliderBrightness.Value = Math.Round(
                (Math.Abs(SettingService.GetValue(
                    SettingConstants.Player.PLAYER_BRIGHTNESS,
                    SettingConstants.Player.DEFAULT_PLAYER_BRIGHTNESS) - 1)) * 100, 2);
            SliderBrightness.Loaded += (sender, e) =>
            {
                SliderBrightness.ValueChanged += (obj, args) =>
                {
                    var brightness = Math.Abs((SliderBrightness.Value / 100) - 1);
                    SettingService.SetValue(SettingConstants.Player.PLAYER_BRIGHTNESS, brightness);
                };
            };

            // 锁定播放器亮度设置
            SwLockPlayerBrightness.IsOn = SettingService.GetValue(SettingConstants.Player.LOCK_PLAYER_BRIGHTNESS,
                SettingConstants.Player.DEFAULT_LOCK_PLAYER_BRIGHTNESS);
            SwLockPlayerBrightness.Loaded += (sender, e) =>
            {
                SwLockPlayerBrightness.Toggled += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.LOCK_PLAYER_BRIGHTNESS,
                        SwLockPlayerBrightness.IsOn);
                };
            };

            // Web播放器调试模式
            SwitchEnableWebPlayerDebugMode.IsOn = SettingService.GetValue(SettingConstants.Player.WEB_PLAYER_ENABLE_DEBUG_MODE,
                false);
            SwitchEnableWebPlayerDebugMode.Loaded += (sender, e) =>
            {
                SwitchEnableWebPlayerDebugMode.Toggled += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.WEB_PLAYER_ENABLE_DEBUG_MODE,
                        SwitchEnableWebPlayerDebugMode.IsOn);
                };
            };

            // Web播放器开发模式
            SwitchEnableWebPlayerDevMode.IsOn = SettingService.GetValue(SettingConstants.Player.WEB_PLAYER_ENABLE_DEV_MODE,
                false);
            SwitchEnableWebPlayerDevMode.Loaded += (sender, e) =>
            {
                SwitchEnableWebPlayerDevMode.Toggled += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.WEB_PLAYER_ENABLE_DEV_MODE,
                        SwitchEnableWebPlayerDevMode.IsOn);
                };
            };

            //WebPlayer音视频进度同步阈值1
            NumberBoxWebPlayerAVPositionSyncThreshold1.Value = SettingService.GetValue(
                SettingConstants.Player.WEB_PLAYER_AV_POSITION_SYNC_THRESHOLD_1,
                SettingConstants.Player.DEFAULT_WEB_PLAYER_AV_POSITION_SYNC_THRESHOLD_1);
            NumberBoxWebPlayerAVPositionSyncThreshold1.Loaded += (_, _) =>
            {
                NumberBoxWebPlayerAVPositionSyncThreshold1.ValueChanged += (_, _) =>
                {
                    SettingService.SetValue(SettingConstants.Player.WEB_PLAYER_AV_POSITION_SYNC_THRESHOLD_1,
                        NumberBoxWebPlayerAVPositionSyncThreshold1.Value);
                };
            };

            //WebPlayer 音视频进度同步阈值2
            NumberBoxWebPlayerAVPositionSyncThreshold2.Value = SettingService.GetValue(
                SettingConstants.Player.WEB_PLAYER_AV_POSITION_SYNC_THRESHOLD_2,
                SettingConstants.Player.DEFAULT_WEB_PLAYER_AV_POSITION_SYNC_THRESHOLD_2);
            NumberBoxWebPlayerAVPositionSyncThreshold2.Loaded += (_, _) =>
            {
                NumberBoxWebPlayerAVPositionSyncThreshold2.ValueChanged += (_, _) =>
                {
                    SettingService.SetValue(SettingConstants.Player.WEB_PLAYER_AV_POSITION_SYNC_THRESHOLD_2,
                        NumberBoxWebPlayerAVPositionSyncThreshold2.Value);
                };
            };

            //WebPlayer Dash(MPD) 模式
            SwitchEnableWebPlayerDashMode.IsOn = SettingService.GetValue(
                SettingConstants.Player.WEB_PLAYER_DASH_MODE,
                SettingConstants.Player.DEFAULT_WEB_PLAYER_DASH_MODE);
            SwitchEnableWebPlayerDashMode.Loaded += (_, _) =>
            {
                SwitchEnableWebPlayerDashMode.Toggled += (_, _) =>
                {
                    SettingService.SetValue(SettingConstants.Player.WEB_PLAYER_DASH_MODE,
                        SwitchEnableWebPlayerDashMode.IsOn);
                };
            };

            //WebView 日志转发
            SwitchEnableWebPlayerLogForward.IsOn = SettingService.GetValue(
                SettingConstants.Player.WEB_PLAYER_FORWARD_CONSOLE_LOG,
                SettingConstants.Player.DEFAULT_WEB_PLAYER_FORWARD_CONSOLE_LOG);
            SwitchEnableWebPlayerLogForward.Loaded += (_, _) =>
            {
                SwitchEnableWebPlayerLogForward.Toggled += (_, _) =>
                {
                    SettingService.SetValue(SettingConstants.Player.WEB_PLAYER_FORWARD_CONSOLE_LOG,
                        SwitchEnableWebPlayerLogForward.IsOn);
                };
            };

            cbSubtitlePreference.ItemsSource = SubtitlePreferences.Labels;
            cbSubtitlePreference.SelectedIndex = SettingService.GetValue(SettingConstants.Player.SUBTITLE_PREFERENCE,
                SettingService.GetValue(SettingConstants.Player.AUTO_OPEN_AI_SUBTITLE, false) ? 1 : 2);
            cbSubtitlePreference.SelectionChanged += (_, _) =>
            {
                if (cbSubtitlePreference.SelectedIndex >= 0)
                    SettingService.SetValue(SettingConstants.Player.SUBTITLE_PREFERENCE, cbSubtitlePreference.SelectedIndex);
            };
            //上报历史纪录
            SwitchPlayerReportHistory.IsOn = SettingService.GetValue(SettingConstants.Player.REPORT_HISTORY,
                SettingConstants.Player.DEFAULT_REPORT_HISTORY);
            SwitchPlayerReportHistory.Loaded += (sender, e) =>
            {
                SwitchPlayerReportHistory.Toggled += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.REPORT_HISTORY,
                        SwitchPlayerReportHistory.IsOn);
                };
            };

            //视频结束上报历史纪录0
            SwitchReportHistoryZeroWhenVideoEnd.IsOn = SettingService.GetValue(
                SettingConstants.Player.REPORT_HISTORY_ZERO_WHEN_VIDEO_END,
                SettingConstants.Player.DEFAULT_REPORT_HISTORY_ZERO_WHEN_VIDEO_END);
            SwitchReportHistoryZeroWhenVideoEnd.Loaded += (sender, e) =>
            {
                SwitchReportHistoryZeroWhenVideoEnd.Toggled += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.REPORT_HISTORY_ZERO_WHEN_VIDEO_END,
                        SwitchReportHistoryZeroWhenVideoEnd.IsOn);
                };
            };

            SettingService.TryGetValue(
                SettingConstants.Player.REPLAY_VIEDO_FROM_END_LAST_TIME,
                SettingConstants.Player.DEFAULT_REPLAY_VIEDO_FROM_END_LAST_TIME, out var replayVideoFromEndLastTime);
            NumReplayVideoFromEndLastTime.Value = replayVideoFromEndLastTime;

            NumReplayVideoFromEndLastTime.Loaded += (_, _) =>
            {
                NumReplayVideoFromEndLastTime.ValueChanged += (_, _) =>
                {
                    SettingService.SetValue(SettingConstants.Player.REPLAY_VIEDO_FROM_END_LAST_TIME,
                        NumReplayVideoFromEndLastTime.Value);
                };
            };

            //自动刷新播放地址
            SwitchAutoRefreshPlayUrl.IsOn = SettingService.GetValue(SettingConstants.Player.AUTO_REFRESH_PLAY_URL,
                SettingConstants.Player.DEFAULT_AUTO_REFRESH_PLAY_URL);
            SwitchAutoRefreshPlayUrl.Loaded += (sender, e) =>
            {
                SwitchAutoRefreshPlayUrl.Toggled += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.AUTO_REFRESH_PLAY_URL,
                        SwitchAutoRefreshPlayUrl.IsOn);
                };
            };

            SettingService.TryGetValue(
                SettingConstants.Player.AUTO_REFRESH_PLAY_URL_TIME,
                SettingConstants.Player.DEFAULT_AUTO_REFRESH_PLAY_URL_TIME, out var autoRefreshPlayUrlTime);
            NumAutoRefreshPlayUrlTime.Value = autoRefreshPlayUrlTime;

            NumAutoRefreshPlayUrlTime.Loaded += (_, _) =>
            {
                NumAutoRefreshPlayUrlTime.ValueChanged += (_, _) =>
                {
                    SettingService.SetValue(SettingConstants.Player.AUTO_REFRESH_PLAY_URL_TIME,
                        NumAutoRefreshPlayUrlTime.Value);
                };
            };

            //转简体
            RoamingSettingToSimplified.IsOn = SettingService.GetValue<bool>(SettingConstants.Player.TO_SIMPLIFIED, true);
            RoamingSettingToSimplified.Loaded += new RoutedEventHandler((sender, e) =>
            {
                RoamingSettingToSimplified.Toggled += new RoutedEventHandler((obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.TO_SIMPLIFIED, RoamingSettingToSimplified.IsOn);
                });
            });

            //显示视频底部进度条
            SwShowVideoBottomProgress.IsOn = SettingService.GetValue(SettingConstants.Player.SHOW_VIDEO_BOTTOM_VIRTUAL_PROGRESS_BAR, SettingConstants.Player.DEFAULT_SHOW_VIDEO_BOTTOM_VIRTUAL_PROGRESS_BAR);
            SwShowVideoBottomProgress.Loaded += (sender, e) =>
            {
                SwShowVideoBottomProgress.Toggled += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.SHOW_VIDEO_BOTTOM_VIRTUAL_PROGRESS_BAR, SwShowVideoBottomProgress.IsOn);
                };
            };

            //总是显示进度条
            SwAlwaysShowVideoProgress.IsOn = SettingService.GetValue(SettingConstants.Player.ALWAYS_SHOW_VIDEO_PROGRESS_BAR, SettingConstants.Player.DEFAULT_ALWAYS_SHOW_VIDEO_PROGRESS_BAR);
            SwAlwaysShowVideoProgress.Loaded += (sender, e) =>
            {
                SwAlwaysShowVideoProgress.Toggled += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.ALWAYS_SHOW_VIDEO_PROGRESS_BAR, SwAlwaysShowVideoProgress.IsOn);
                };
            };

            //重试关闭播放器
            SwRetryClosePlayer.IsOn = SettingService.GetValue(SettingConstants.Player.RETRY_CLOSE_PLAYER, SettingConstants.Player.DEFAULT_RETRY_CLOSE_PLAYER);
            SwRetryClosePlayer.Loaded += (sender, e) =>
            {
                SwRetryClosePlayer.Toggled += (obj, args) =>
                {
                    SettingService.SetValue(SettingConstants.Player.RETRY_CLOSE_PLAYER, SwRetryClosePlayer.IsOn);
                };
            };

            //重试关闭播放器延迟时间，单位毫秒
            NumberBoxRetryClosePlayerDelay.Value = SettingService.GetValue(
                SettingConstants.Player.RETRY_CLOSE_PLAYER_DELAY,
                SettingConstants.Player.DEFAULT_RETRY_CLOSE_PLAYER_DELAY);
            NumberBoxRetryClosePlayerDelay.Loaded += (_, _) =>
            {
                NumberBoxRetryClosePlayerDelay.ValueChanged += (_, _) =>
                {
                    SettingService.SetValue(SettingConstants.Player.RETRY_CLOSE_PLAYER_DELAY,
                        NumberBoxRetryClosePlayerDelay.Value);
                };
            };
        }

        private async void BtnEditPlaySpeedMenu_OnClick(object sender, RoutedEventArgs e)
        {
            var dialog = App.ServiceProvider.GetRequiredService<EditPlaySpeedMenuDialog>();
            await NotificationShowExtensions.ShowContentDialog(dialog);
        }

        private async void BtnSaveFfmpegInteropXOptions_OnClick(object sender, RoutedEventArgs e)
        {
            // 等待viewModel更新
            await Task.Delay(50);
            SettingService.SetValue(SettingConstants.Player.FFMPEG_INTEROP_X_OPTIONS,
                m_viewModel.FFmpegInteropXOptions);
        }

        private void BtnSaveWebView2EnvironmentVariables_OnClick(object sender, RoutedEventArgs e)
        {
            var environmentVariables = TxtWebView2EnvironmentVariables.Text;
            SettingService.SetValue(
                SettingConstants.Player.WEB_PLAYER_WEBVIEW2_ENVIRONMENT_VARIABLES,
                environmentVariables);
            NotificationShowExtensions.ShowMessageToast("保存成功，重启后生效");
        }

        private void BtnResetWebView2EnvironmentVariables_OnClick(object sender, RoutedEventArgs e)
        {
            TxtWebView2EnvironmentVariables.Text =
                SettingConstants.Player.DEFAULT_WEB_PLAYER_WEBVIEW2_ENVIRONMENT_VARIABLES;
            SettingService.SetValue(
                SettingConstants.Player.WEB_PLAYER_WEBVIEW2_ENVIRONMENT_VARIABLES,
                SettingConstants.Player.DEFAULT_WEB_PLAYER_WEBVIEW2_ENVIRONMENT_VARIABLES);
            NotificationShowExtensions.ShowMessageToast("已恢复默认环境变量，重启后生效");
        }

        private void UpdateVolumeNormalizationControlsState()
        {
            sliderVolumeNormalizationLoudness.IsEnabled = swPreloadFullAudio.IsOn && swVolumeNormalization.IsOn;
            txtVolumeNormalizationLoudness.Opacity = sliderVolumeNormalizationLoudness.IsEnabled ? 1.0 : 0.6;
        }

        private static double ClampVolumeNormalizationLoudness(double loudness)
        {
            return Math.Max(-20d, Math.Min(-5d, loudness));
        }
    }
}
