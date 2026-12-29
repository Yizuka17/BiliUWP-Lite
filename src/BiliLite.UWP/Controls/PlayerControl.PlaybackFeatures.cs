using BiliLite.Extensions.Notifications;
using BiliLite.Models.Common;
using BiliLite.Models.Common.Player;
using BiliLite.Models.Common.Video;
using BiliLite.Models.Exceptions;
using BiliLite.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Media;
using Windows.Storage.Streams;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media.Imaging;

namespace BiliLite.Controls
{
    public sealed partial class PlayerControl
    {
        private bool m_isTabActive = true;
        private bool ShouldPauseInactiveTab => !m_isTabActive && SettingService.GetValue(SettingConstants.Player.PAUSE_WHEN_TAB_INACTIVE, true);

        public void SetTabActive(bool active)
        {
            if (m_isTabActive == active || m_isDisposing) return;
            m_isTabActive = active;
            if (ShouldPauseInactiveTab)
            {
                m_positionTimer?.Stop();
                _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
                {
                    if (!ShouldPauseInactiveTab || m_isDisposing) return;
                    StopHighRateSpeedPlay();
                    if (IsPlaying || Buffering) Pause();
                    ReleaseSystemMediaTransportControls();
                });
            }
            else if (active)
            {
                UpdatePlaybackCoverVisibility();
                m_positionTimer?.Start();
            }
        }

        private double? m_playbackStartPosition;
        private double m_coverResumePosition;

        private void UpdatePlaybackCoverVisibility()
        {
            var showCover = PlaybackCover.Source != null && PlaybackResumePosition.ShouldShowCover(
                m_coverResumePosition, SettingService.GetValue(SettingConstants.Player.SHOW_COVER_ON_RESUME, true));
            PlaybackCover.Visibility = showCover ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowPlaybackCover()
        {
            m_firstMediaPlayed = false;
            m_playbackStartPosition = null;
            m_coverResumePosition = 0;
            var url = CurrentPlayItem.cover;
            if (string.IsNullOrWhiteSpace(url)) url = CurrentPlayItem.CoverUrl;
            if (url?.StartsWith("//", StringComparison.Ordinal) == true) url = "https:" + url;
            var hasCover = Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                (uri.Scheme == "https" || uri.Scheme == "http" || uri.IsFile ||
                 uri.Scheme == "ms-appdata" || uri.Scheme == "ms-appx");
            PlaybackCover.Source = hasCover ? new BitmapImage(uri) : null;
            UpdatePlaybackCoverVisibility();
        }

        private void ConfirmPlayback(double position)
        {
            // 缓冲完成、恢复历史进度和暂停时拖动进度条都可能改变播放位置。
            if (m_firstMediaPlayed || CurrentPlayItem == null || m_videoPlayer == null) return;
            var seeking = m_pendingSeekPosition >= 0 || m_seekTarget.HasValue || m_videoPlayer.PendingStartPosition.HasValue;
            if (!PlaybackTiming.HasAdvanced(ref m_playbackStartPosition, position, IsPlaying && !Buffering, seeking)) return;

            m_firstMediaPlayed = true;
            PlaybackCover.Source = null;
            UpdatePlaybackCoverVisibility();
        }

        private DateTime m_lastLocalHistorySave;
        private void SavePlaybackPosition(bool force = false)
        {
            if (CurrentPlayItem == null || !m_firstMediaPlayed || m_pendingSeekPosition >= 0 || m_seekTarget.HasValue ||
                (!force && (DateTime.UtcNow - m_lastLocalHistorySave).TotalSeconds < 1)) return;
            var position = GetCurrentPosition();
            if (double.IsNaN(position) || double.IsInfinity(position) || position < 0) return;
            SettingService.SetValue(CurrentPlayItem.season_id != 0 ? "ep" + CurrentPlayItem.ep_id : CurrentPlayItem.cid, position);
            if (!string.IsNullOrEmpty(CurrentPlayItem.avid)) SettingService.SetValue("VideoLastPart." + CurrentPlayItem.avid, CurrentPlayItem.cid);
            m_lastLocalHistorySave = DateTime.UtcNow;
        }

        private void UpdateCurrentCodecDisplay(BiliLite.Models.Common.Video.PlayUrlInfos.BiliPlayUrlInfo quality,
            BiliLite.Player.MediaInfos.MediaInfo info = null)
        {
            var video = string.IsNullOrWhiteSpace(info?.VideoCodec) ? quality?.DashInfo?.Video?.Codecs ?? m_realPlayInfo?.DashInfo?.Video?.Codecs ?? quality?.Codec.ToString() ?? "未知" : info.VideoCodec;
            var audio = string.IsNullOrWhiteSpace(info?.AudioCodec) ? quality?.DashInfo?.Audio?.Codecs ?? m_realPlayInfo?.DashInfo?.Audio?.Codecs ?? "未知" : info.AudioCodec;
            var engine = string.IsNullOrWhiteSpace(info?.PlayerType) ? m_videoPlayerConfig.PlayerType.ToString() : info.PlayerType;
            var text = $"当前视频编码：{video}\n音频编码：{audio}\n播放引擎：{engine}";
            if (Dispatcher.HasThreadAccess) PlayerSettingCurrentCodec.Text = text;
            else _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => PlayerSettingCurrentCodec.Text = text);
        }

        private readonly HashSet<int> m_failedVideoCodecs = new HashSet<int>();
        private bool m_changingCodec;

        private async Task<bool> TryFallbackCodecAsync(PlayerException error)
        {
            if (m_changingCodec || m_isDisposing || m_isLocalFileMode ||
                error.Code != PlayerError.PlayerErrorCode.NeedUseOtherPlayerError ||
                current_quality_info?.DashInfo?.Video == null ||
                !SettingService.GetValue(SettingConstants.Player.CODEC_AUTO_FALLBACK, true)) return false;

            var item = CurrentPlayItem;
            var position = Math.Max(0, Math.Min(GetCurrentDuration(), Math.Max(GetCurrentPosition(), m_viewModel.Position)));
            var wasPaused = m_playerController.PauseState.IsPaused;
            m_failedVideoCodecs.Add((int)current_quality_info.Codec);
            if (m_failedVideoCodecs.Count >= 3) return false;
            m_changingCodec = true;
            try
            {
                var info = await playerHelper.GetPlayUrls(item, current_quality_info.QualityID,
                    current_audio_quality_info?.QualityID ?? 0, new HashSet<int>(m_failedVideoCodecs));
                if (m_isDisposing || CurrentPlayItem != item || info?.Success != true || info.CurrentQuality == null ||
                    m_failedVideoCodecs.Contains((int)info.CurrentQuality.Codec)) return false;
                playUrlInfo = info;
                current_quality_info = info.CurrentQuality;
                current_audio_quality_info = info.CurrentAudioQuality;
                _autoPlay = !wasPaused;
                m_playerToastService?.Show(PlayerToastService.MSG_KEY, $"正在回退视频编码：{info.CurrentQuality.Codec}");
                var result = await StartPlayByQualityWithNewArchitectureAsync(info.CurrentQuality, position, false);
                InitQuality(startPlayback: false);
                InitSoundQuality();
                return result.result;
            }
            catch (Exception ex)
            {
                _logger.Warn("视频编码回退失败", ex);
                return false;
            }
            finally { m_changingCodec = false; }
        }

        // SMTC belongs to a view, so inactive tabs must release their event handlers
        // without disabling the controls owned by another player in the same view.
        [ThreadStatic] private static PlayerControl s_smtcOwner;
        private bool OwnsSystemMediaTransportControls => _systemMediaTransportControls != null && s_smtcOwner == this;
        private DateTime m_lastSmtcUpdate;

        private void ClaimSystemMediaTransportControls()
        {
            if (m_isDisposing || OwnsSystemMediaTransportControls) return;
            if (s_smtcOwner != this)
            {
                s_smtcOwner?.ReleaseSystemMediaTransportControls(false);
                s_smtcOwner = this;
            }
            if (_systemMediaTransportControls == null)
            {
                _systemMediaTransportControls = SystemMediaTransportControls.GetForCurrentView();
                _systemMediaTransportControls.ButtonPressed += _systemMediaTransportControls_ButtonPressed;
                _systemMediaTransportControls.PlaybackPositionChangeRequested += SmtcPlaybackPositionChangeRequested;
                _systemMediaTransportControls.PlaybackRateChangeRequested += SmtcPlaybackRateChangeRequested;
            }
            _systemMediaTransportControls.IsEnabled = true;
            _systemMediaTransportControls.IsPlayEnabled = true;
            _systemMediaTransportControls.IsPauseEnabled = true;
            _systemMediaTransportControls.IsStopEnabled = true;
            UpdateSmtcMetadata();
            UpdateSmtcTimeline(true);
        }

        private void ReleaseSystemMediaTransportControls(bool disable = true)
        {
            if (_systemMediaTransportControls == null) return;
            _systemMediaTransportControls.ButtonPressed -= _systemMediaTransportControls_ButtonPressed;
            _systemMediaTransportControls.PlaybackPositionChangeRequested -= SmtcPlaybackPositionChangeRequested;
            _systemMediaTransportControls.PlaybackRateChangeRequested -= SmtcPlaybackRateChangeRequested;
            if (s_smtcOwner == this)
            {
                if (disable)
                {
                    _systemMediaTransportControls.DisplayUpdater.ClearAll();
                    _systemMediaTransportControls.PlaybackStatus = MediaPlaybackStatus.Closed;
                    _systemMediaTransportControls.IsEnabled = false;
                }
                s_smtcOwner = null;
            }
            _systemMediaTransportControls = null;
        }

        private void UpdateSmtcMetadata()
        {
            if (!OwnsSystemMediaTransportControls || CurrentPlayItem == null) return;
            var updater = _systemMediaTransportControls.DisplayUpdater;
            updater.ClearAll();
            updater.Type = MediaPlaybackType.Video;
            updater.VideoProperties.Title = CurrentPlayItem.MediaTitle ?? CurrentPlayItem.title;
            updater.VideoProperties.Subtitle = string.IsNullOrWhiteSpace(CurrentPlayItem.Artist)
                ? CurrentPlayItem.title : $"{CurrentPlayItem.Artist} · {CurrentPlayItem.title}";
            var coverUrl = CurrentPlayItem.CoverUrl ?? CurrentPlayItem.cover;
            if (coverUrl?.StartsWith("//", StringComparison.Ordinal) == true) coverUrl = "https:" + coverUrl;
            if (Uri.TryCreate(coverUrl, UriKind.Absolute, out var cover) && (cover.Scheme == "https" || cover.Scheme == "http"))
                updater.Thumbnail = RandomAccessStreamReference.CreateFromUri(cover);
            updater.Update();
            _systemMediaTransportControls.IsNextEnabled = !CurrentPlayItem.is_interaction && CurrentPlayIndex < (PlayInfos?.Count ?? 0) - 1;
            _systemMediaTransportControls.IsPreviousEnabled = !CurrentPlayItem.is_interaction && CurrentPlayIndex > 0;
        }

        private void UpdateSmtcTimeline(bool force = false)
        {
            if (!OwnsSystemMediaTransportControls || (!force && (DateTime.UtcNow - m_lastSmtcUpdate).TotalSeconds < 1)) return;
            m_lastSmtcUpdate = DateTime.UtcNow;
            var duration = Math.Max(0, GetCurrentDuration());
            var position = Math.Max(0, Math.Min(duration, GetCurrentPosition()));
            if (double.IsNaN(duration) || double.IsInfinity(duration) || double.IsNaN(position)) return;
            _systemMediaTransportControls.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
            {
                StartTime = TimeSpan.Zero,
                EndTime = TimeSpan.FromSeconds(duration),
                MinSeekTime = TimeSpan.Zero,
                MaxSeekTime = TimeSpan.FromSeconds(duration),
                Position = TimeSpan.FromSeconds(position)
            });
        }

        private async void SmtcPlaybackPositionChangeRequested(SystemMediaTransportControls sender, PlaybackPositionChangeRequestedEventArgs args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (!OwnsSystemMediaTransportControls || sender != _systemMediaTransportControls) return;
                SetPosition(Math.Max(0, Math.Min(GetCurrentDuration(), args.RequestedPlaybackPosition.TotalSeconds)));
                UpdateSmtcTimeline(true);
            });
        }

        private async void SmtcPlaybackRateChangeRequested(SystemMediaTransportControls sender, PlaybackRateChangeRequestedEventArgs args)
        {
            await RunOnUiThreadAsync(async () =>
            {
                if (!OwnsSystemMediaTransportControls || sender != _systemMediaTransportControls ||
                    args.RequestedPlaybackRate < 0.25 || args.RequestedPlaybackRate > 4) return;
                await SetVideoPlaybackRate(args.RequestedPlaybackRate);
                _systemMediaTransportControls.PlaybackRate = args.RequestedPlaybackRate;
            });
        }
    }
}
