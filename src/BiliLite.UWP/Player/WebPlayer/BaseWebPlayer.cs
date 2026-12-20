using BiliLite.Extensions;
using BiliLite.Models.Common;
using BiliLite.Services;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Controls;
using BiliLite.Models.Common.Player;
using BiliLite.Player.WebPlayer.Models;
using NSDanmaku;
using System.Threading;

namespace BiliLite.Player.WebPlayer;

public abstract class BaseWebPlayer : Grid, IDisposable
{
    private bool m_hasLoaded = false;
    private bool m_webViewLoaded = false;
    private readonly SemaphoreSlim m_webViewInitializationLock = new SemaphoreSlim(1, 1);
    private int m_mediaLoadVersion;
    // 播放器就绪(LOADED)之前收到的进度请求先暂存，就绪后立刻补上，
    // 否则恢复历史进度/切集续播的 seek 会被直接丢弃，导致从 0 秒开始播放。
    private double m_pendingSeekPosition = double.NaN;
    private Grid m_gridElement;
    private const string BaseUrl = "https://www.bilibili.com";
    private const string DevBaseUrl = "http://www.bilibili.com";
    private const string TempHost = "temp.bililte.service";
    private const string VideoHost = "videolibs.bililte.service";
    private const string OldVideoHost = "oldvideolibs.bililte.service";
    private string m_mappedTempFolderPath;
    private double m_rate = 1;
    private TaskCompletionSource<byte[]> m_captureTaskCompletionSource;
    private readonly SemaphoreSlim m_captureLock = new SemaphoreSlim(1, 1);
    private string m_localVideoLibsPath;
    private string m_localOldVideoLibsPath;
    private Border m_loadingMask;
    // 仅音频状态：页面每次重载后都要重新下发，避免页面内的显示状态丢失
    private bool m_audioOnly;

    private static readonly ILogger _logger = GlobalLogger.FromCurrentType();

    public BaseWebPlayer()
    {
        m_gridElement = this;
        m_gridElement.Background = new SolidColorBrush(Colors.Black);
        m_loadingMask = new Border
        {
            Background = new SolidColorBrush(Colors.Black),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        m_gridElement.Children.Add(m_loadingMask);
    }

    public abstract string PlayerView { get; }

    public abstract RealPlayerType Type { get; }

    public PlayEngine PlayEngine => Type == RealPlayerType.ShakaPlayer ? PlayEngine.ShakaPlayer : PlayEngine.Mpegts;

    public WebView2 WebViewElement { get; set; }

    public double Volume { get; set; } = 1;

    public Grid GridElement => m_gridElement;

    public event EventHandler<double> PositionChanged;

    public event EventHandler<ShakaPlayerLoadedData> PlayerLoaded;

    public event EventHandler Ended;

    public event EventHandler<WebPlayerStatsUpdatedData> StatsUpdated;

    private async Task EnsureWebView2Initialized()
    {
        await m_webViewInitializationLock.WaitAsync();
        try
        {
            if (m_webViewLoaded && WebViewElement?.CoreWebView2 != null) return;
            try { await InitWebView2(); }
            catch
            {
                m_webViewLoaded = false;
                var failedView = WebViewElement;
                WebViewElement = null;
                if (failedView != null)
                {
                    m_gridElement.Children.Remove(failedView);
                    failedView.Close();
                }
                throw;
            }
        }
        finally { m_webViewInitializationLock.Release(); }
    }

    public event EventHandler<string> PlaybackFailed;

    /// <summary>
    /// 设置 WebView2 环境变量，需在 EnsureCoreWebView2Async 之前调用。
    /// </summary>
    private static void ApplyWebView2EnvironmentVariables()
    {
        // UWP WebView2 不暴露 DefaultBackgroundColor/CoreWebView2Controller，使用环境变量设置透明底色。
        // 该环境变量固定不可由设置修改。
        Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", "00FFFFFF");

        var environmentVariables = SettingService.GetValue(
            SettingConstants.Player.WEB_PLAYER_WEBVIEW2_ENVIRONMENT_VARIABLES,
            SettingConstants.Player.DEFAULT_WEB_PLAYER_WEBVIEW2_ENVIRONMENT_VARIABLES);

        // 每行一个环境变量，格式为 名称=值，仅应用 WEBVIEW2_ 开头的变量；空行、注释行及格式不正确的行直接忽略。
        foreach (var rawLine in environmentVariables.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("#")) continue;

            var separatorIndex = line.IndexOf('=');
            if (separatorIndex <= 0) continue;

            var name = line.Substring(0, separatorIndex).Trim();
            var value = line.Substring(separatorIndex + 1).Trim();
            if (!name.StartsWith("WEBVIEW2_", StringComparison.OrdinalIgnoreCase)) continue;
            if (name.Equals("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", StringComparison.OrdinalIgnoreCase)) continue;

            Environment.SetEnvironmentVariable(name, value);
            _logger.Info($"设置 WebView2 环境变量：{name}={value}");
        }
    }

    private async Task InitWebView2()
    {
        ApplyWebView2EnvironmentVariables();
        var webView = new WebView2();
        WebViewElement = webView;
        WebViewElement.Background = new SolidColorBrush(Colors.Transparent);
        // 由于加载白屏，需要设置WebViewElement高度为0，loaded事件后再恢复默认高度
        WebViewElement.Height = 0;
        ShowLoadingMask();
        m_gridElement.Children.Add(WebViewElement);

        if (WebViewElement != webView) throw new OperationCanceledException("WebView2 初始化已取消");
        await webView.EnsureCoreWebView2Async();
        if (WebViewElement != webView) throw new OperationCanceledException("WebView2 初始化已取消");
        if (webView.CoreWebView2 == null) throw new InvalidOperationException("WebView2 初始化未返回浏览器实例");
        if (!SettingService.GetValue(SettingConstants.Player.WEB_PLAYER_ENABLE_DEV_MODE, false))
        {
            // Serve the packaged page with the app's storage access. The WebView runtime cannot
            // resolve every package or user-selected cache path from its own process.
            var core = webView.CoreWebView2;
            core.AddWebResourceRequestedFilter($"{BaseUrl}/index.html*", CoreWebView2WebResourceContext.Document);
            core.WebResourceRequested += ServePackagedPlayerPage;
        }

        if (SettingService.GetValue(SettingConstants.Player.WEB_PLAYER_ENABLE_DEBUG_MODE,
                false))
        {
            WebViewElement.CoreWebView2.Settings.AreDevToolsEnabled = true;
            WebViewElement.CoreWebView2.OpenDevToolsWindow();
        }

        // Identify the owned XAML control, rather than relying on COM wrapper reference equality.
        webView.CoreWebView2.WebMessageReceived += (sender, args) => {
            if (WebViewElement == webView) CoreWebView2_WebMessageReceived(sender, args);
        };
        webView.CoreWebView2.NavigationCompleted += (sender, args) => {
            if (WebViewElement == webView) CoreWebView2_NavigationCompleted(sender, args);
        };
        m_webViewLoaded = true;
        _logger.Info($"WebPlayer.CoreReady: engine={Type}");
    }

    private async void ServePackagedPlayerPage(CoreWebView2 sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        if (!Uri.TryCreate(args.Request.Uri, UriKind.Absolute, out var uri) ||
            uri.AbsolutePath != "/index.html" || uri.GetLeftPart(UriPartial.Authority) != BaseUrl) return;

        var deferral = args.GetDeferral();
        try
        {
            var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/ShakaPlayer/index.html"));
            var stream = await file.OpenReadAsync();
            args.Response = sender.Environment.CreateWebResourceResponse(stream, 200, "OK",
                "Content-Type: text/html; charset=utf-8\r\nReferrer-Policy: origin");
        }
        catch (Exception ex)
        {
            _logger.Error("读取内置 WebPlayer 页面失败", ex);
            args.Response = sender.Environment.CreateWebResourceResponse(null, 500, "Player page unavailable", "");
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async void CoreWebView2_NavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        var webView = WebViewElement;
        _logger.Info($"WebPlayer.NavigationCompleted: engine={Type}, success={args.IsSuccess}, status={args.WebErrorStatus}");
        if (!args.IsSuccess)
        {
            if (args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                PlaybackFailed?.Invoke(this, $"WebView2 页面加载失败：{args.WebErrorStatus}");
            return;
        }
        try
        {
            // Only log readiness and numeric media state; never log media URLs or signed query strings.
            const string script = "JSON.stringify({ready:document.readyState,player:typeof window.resume,shaka:!!window.shaka,videos:Array.from(document.querySelectorAll('video')).map(v=>({ready:v.readyState,network:v.networkState,error:v.error?v.error.code:0,width:v.videoWidth,height:v.videoHeight,time:v.currentTime,paused:v.paused}))})";
            _logger.Info("WebPlayer.PageState: " + await sender.ExecuteScriptAsync(script));
            await Task.Delay(3000);
            if (!m_hasLoaded && WebViewElement == webView)
                _logger.Info("WebPlayer.PendingMediaState: " + await sender.ExecuteScriptAsync(script));
        }
        catch (Exception ex) { _logger.Debug("WebPlayer readiness probe failed: " + ex.GetType().Name); }
    }

    private void CoreWebView2_WebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        var json = args.WebMessageAsJson;
        if (json == null) return;
        var @event = JsonConvert.DeserializeObject<BaseShakaPlayerEventMessage>(json);
        if (@event == null) return;
        if (@event.Event == ShakaPlayerEventLists.POSITION_CHANGED)
        {
            PositionChanged?.Invoke(this, Convert.ToDouble(@event.Data, System.Globalization.CultureInfo.InvariantCulture));
        }
        else if (@event.Event == ShakaPlayerEventLists.LOADED)
        {
            WebViewElement.Height = double.NaN;
            HideLoadingMask();
            var data = JsonConvert.DeserializeObject<ShakaPlayerLoadedData>(
                JsonConvert.SerializeObject(@event.Data));
            // 必须先置位再抛出事件：PlayerLoaded 的订阅者（DashShakaSubPlayer → VideoPlayer → 播放状态机）
            // 会在回调内同步完成“离开 Loading”的状态切换，播放器控件随即调用 Seek 恢复历史进度。
            // 若此时 m_hasLoaded 仍为 false，Seek 会被当成“未就绪”直接丢弃，
            // 播放器就只能从 0 秒开始播放。
            m_hasLoaded = true;
            _logger.Info($"WebPlayer.MediaReady: engine={Type}, duration={data?.Duration}");
            ApplyPendingSeek();
            PlayerLoaded?.Invoke(this, data);
            SetSyncThreshold();
            SetVolume(Volume);
            SetRate(m_rate);
            SetAudioOnly(m_audioOnly);
        }
        else if (@event.Event == ShakaPlayerEventLists.ENDED)
        {
            Ended?.Invoke(this, EventArgs.Empty);
        }
        else if (@event.Event == ShakaPlayerEventLists.STATS)
        {
            var data = JsonConvert.DeserializeObject<WebPlayerStatsUpdatedData>(
                JsonConvert.SerializeObject(@event.Data));
            StatsUpdated?.Invoke(this, data);
        }
        else if (@event.Event == ShakaPlayerEventLists.VOLUME_CHANGED)
        {
            Volume = Convert.ToDouble(@event.Data, System.Globalization.CultureInfo.InvariantCulture);
        }
        else if (@event.Event == ShakaPlayerEventLists.CAPTURE_IMAGE_DATA)
        {
            var data = JsonConvert.DeserializeObject<WebPlayerCaptureVideoImageData>(
                JsonConvert.SerializeObject(@event.Data));
            ReceiveCaptureVideoFrame(data);
        }
        else if (@event.Event == ShakaPlayerEventLists.ERROR)
        {
            var message = @event.Data == null
                ? "unknown"
                : JsonConvert.SerializeObject(@event.Data);
            _logger.Warn($"WebPlayer 播放错误: {message}");
            PlaybackFailed?.Invoke(this, message);
        }
        else if (@event.Event == ShakaPlayerEventLists.CONSOLE_LOG)
        {
            LogWebPlayerConsoleMessage(@event.Data);
        }
    }

    /// <summary>
    /// 把 WebView 内转发上来的 console 日志/未捕获异常写进应用日志
    /// （仅当设置项「转发 WebView 日志」打开时，页面才会回传）。
    /// </summary>
    private void LogWebPlayerConsoleMessage(object data)
    {
        var level = "log";
        var message = data?.ToString();
        if (data is JObject jObject)
        {
            level = jObject.Value<string>("level") ?? level;
            message = jObject.Value<string>("message");
        }

        if (string.IsNullOrEmpty(message))
        {
            return;
        }

        var text = $"[WebPlayer] {message}";
        switch (level)
        {
            case "error":
                _logger.Error(text);
                break;
            case "warn":
                _logger.Warn(text);
                break;
            case "debug":
                _logger.Debug(text);
                break;
            default:
                _logger.Info(text);
                break;
        }
    }

    private string GetPlayerUrl(string playDataStr)
    {
        var url = "";
        // playData 是标准 Base64，可能包含 '+'：直接拼进 query 时会被解析成空格，
        // 页面里 atob 就会抛 InvalidCharacterError（DASH 模式的 MPD 负载更容易命中）。
        // 这里统一做 URL 转义，页面用 URLSearchParams 取回后仍是原 Base64。
        var playData = Uri.EscapeDataString(playDataStr.ToBase64());
        // WebView 日志转发开关：打开时页面会把 console 输出与未捕获异常回传宿主
        var logParam = SettingService.GetValue(
            SettingConstants.Player.WEB_PLAYER_FORWARD_CONSOLE_LOG,
            SettingConstants.Player.DEFAULT_WEB_PLAYER_FORWARD_CONSOLE_LOG)
            ? "&log=1"
            : string.Empty;
        if (!SettingService.GetValue(SettingConstants.Player.WEB_PLAYER_ENABLE_DEV_MODE,
                false))
        {
            url = $"{BaseUrl}/index.html?view={PlayerView}&playData={playData}{logParam}";
        }
        else
        {
            url = $"{DevBaseUrl}/index.html?view={PlayerView}&playData={playData}{logParam}";
        }

        return url;
    }

    public async Task LoadLiveUrl(string videoUrl, string mode)
    {
        var loadVersion = Interlocked.Increment(ref m_mediaLoadVersion);
        var playData = new
        {
            video = new
            {
                url = videoUrl,
                contentType = mode == "Flv" ? "video/x-flv" : "application/vnd.apple.mpegurl",
            },
            audio = new
            {
                url = "",
            }
        };
        var json = JsonConvert.SerializeObject(playData);
        await LoadCore(json, loadVersion);
    }

    /// <summary>
    /// 把本地路径映射为 WebView 的虚拟主机地址（videolibs/oldvideolibs/temp）。
    /// WebView 首次初始化时会按映射结果挂载目录，因此必须在加载播放器页面前调用。
    /// </summary>
    public async Task<string> MapLocalUrl(string url, bool isLocal)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            (Uri.TryCreate(url, UriKind.Absolute, out var remoteUrl) &&
             (remoteUrl.Scheme == Uri.UriSchemeHttp || remoteUrl.Scheme == Uri.UriSchemeHttps)))
        {
            return url;
        }

        var tempFolder = await CacheFolderService.GetTemporaryFolderAsync();

        if (isLocal)
        {
            var folder = await DownloadHelper.GetDownloadFolder();
            m_localVideoLibsPath = folder.Path;
            var oldFolder = await DownloadHelper.GetDownloadOldFolder();
            m_localOldVideoLibsPath = oldFolder.Path;

            return url
                .Replace(folder.Path, $"https://{VideoHost}")
                .Replace(oldFolder.Path, $"https://{OldVideoHost}")
                .Replace(tempFolder.Path, $"https://{TempHost}")
                .Replace("\\", "/");
        }

        // 没有设置 isLocal，但地址指向临时目录时也需要做映射，保证 WebView 能访问临时文件
        if (url.Contains(tempFolder.Path))
        {
            return url.Replace(tempFolder.Path, $"https://{TempHost}").Replace("\\", "/");
        }

        return url;
    }

    /// <param name="audioOnly">仅播放音频：页面只加载音频，视频流不加载（切回视频时页面内懒加载）</param>
    /// <param name="videoContentType">视频容器类型，为空时用页面默认值</param>
    /// <param name="audioContentType">音频容器类型，为空时用页面默认值</param>
    public async Task LoadUrl(string videoUrl, string audioUrl, bool isLocal = false, bool audioOnly = false,
        string videoContentType = null, string audioContentType = null)
    {
        var loadVersion = Interlocked.Increment(ref m_mediaLoadVersion);

        m_audioOnly = audioOnly;

        // 两端地址都下发：仅音频起播时页面只加载音频，切回视频无需重新导航页面
        var playData = new
        {
            video = BuildMediaData(await MapLocalUrl(videoUrl, isLocal), videoContentType),
            audio = BuildMediaData(await MapLocalUrl(audioUrl, isLocal), audioContentType),
            audioOnly,
        };

        var json = JsonConvert.SerializeObject(playData);
        await LoadCore(json, loadVersion);
    }

    /// <summary>
    /// 组装页面的媒体描述：url 必填，contentType 为空时不传（由页面默认值兜底）。
    /// </summary>
    private static Dictionary<string, string> BuildMediaData(string url, string contentType)
    {
        var data = new Dictionary<string, string> { ["url"] = url ?? string.Empty };
        if (!string.IsNullOrWhiteSpace(contentType))
        {
            data["contentType"] = contentType;
        }

        return data;
    }

    /// <summary>
    /// 使用 DASH(MPD) 模式播放：把生成的静态 MPD 交给页面，由单个 shaka 实例播放并负责音画同步。
    /// 同时下发音频地址，供页面运行时切到仅音频时把音轨交给 audio 元素（无需重新导航）。
    /// </summary>
    /// <param name="audioOnly">仅音频起播：页面只加载音频，MPD 留到切回视频时再装载</param>
    public async Task LoadDashManifest(string mpdContent, string audioUrl = null, string audioContentType = null,
        bool isLocal = false, bool audioOnly = false)
    {
        var loadVersion = Interlocked.Increment(ref m_mediaLoadVersion);

        m_audioOnly = audioOnly;

        var playData = new
        {
            video = new Dictionary<string, string>
            {
                ["url"] = string.Empty,
                ["contentType"] = "application/dash+xml",
            },
            audio = BuildMediaData(await MapLocalUrl(audioUrl, isLocal), audioContentType),
            audioOnly,
            dashManifest = mpdContent,
        };
        var json = JsonConvert.SerializeObject(playData);
        await LoadCore(json, loadVersion);
    }

    /// <summary>
    /// 运行时切换仅音频：页面会暂停并冻结 video，把音频交给 audio 元素，不重新导航页面。
    /// 没有独立音轨的场景（直播复用流）页面退化为只隐藏画面。
    /// </summary>
    public async Task SetAudioOnly(bool audioOnly)
    {
        m_audioOnly = audioOnly;
        if (!m_hasLoaded || WebViewElement?.CoreWebView2 == null)
        {
            return;
        }

        var script = $"window.setAudioOnly({(audioOnly ? "true" : "false")})";
        await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);
    }

    private async Task LoadCore(string playDataStr, int loadVersion)
    {
        var tempFolder = playDataStr.Contains(TempHost)
            ? await CacheFolderService.GetTemporaryFolderAsync() : null;
        if (loadVersion != Volatile.Read(ref m_mediaLoadVersion)) return;
        await EnsureWebView2Initialized();
        if (loadVersion != Volatile.Read(ref m_mediaLoadVersion)) return;

        var core = WebViewElement.CoreWebView2;
        if (tempFolder != null && m_mappedTempFolderPath != tempFolder.Path)
        {
            core.SetVirtualHostNameToFolderMapping(TempHost, tempFolder.Path, CoreWebView2HostResourceAccessKind.Allow);
            m_mappedTempFolderPath = tempFolder.Path;
        }
        if (playDataStr.Contains($"https://{VideoHost}/") && !string.IsNullOrEmpty(m_localVideoLibsPath))
            core.SetVirtualHostNameToFolderMapping(VideoHost, m_localVideoLibsPath, CoreWebView2HostResourceAccessKind.Allow);
        if (playDataStr.Contains($"https://{OldVideoHost}/") && !string.IsNullOrEmpty(m_localOldVideoLibsPath))
            core.SetVirtualHostNameToFolderMapping(OldVideoHost, m_localOldVideoLibsPath, CoreWebView2HostResourceAccessKind.Allow);
        // 每次加载都会导航到新页面，旧页面里的 window.seek/window.resume 等脚本接口随之失效。
        // 先复位就绪标记，让新页面就绪前到达的进度请求进入队列，而不是对尚未初始化的页面执行后丢失。
        m_hasLoaded = false;
        m_pendingSeekPosition = double.NaN;
        ShowLoadingMask();
        WebViewElement.Source = new Uri(GetPlayerUrl(playDataStr));
        _logger.Info($"WebPlayer.Navigate: engine={Type}, generation={loadVersion}");
    }

    /// <summary>
    /// 播放器就绪后补上加载期间排队的进度请求。
    /// </summary>
    private void ApplyPendingSeek()
    {
        var position = m_pendingSeekPosition;
        m_pendingSeekPosition = double.NaN;
        if (double.IsNaN(position))
        {
            return;
        }

        _logger.Info($"WebPlayer.ApplyPendingSeek: 播放器就绪，补上等待中的进度 position={position}");
        _ = Seek(position);
    }

    private void ShowLoadingMask()
    {
        if (m_loadingMask != null)
        {
            m_loadingMask.Visibility = Visibility.Visible;
        }
    }

    private void HideLoadingMask()
    {
        if (m_loadingMask != null)
        {
            m_loadingMask.Visibility = Visibility.Collapsed;
        }
    }

    public async Task SetVolume(double volume)
    {
        if (!m_hasLoaded)
        {
            Volume = volume;
            return;
        }
        var script = $"window.setVolume({volume})";
        await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);
    }

    public async Task<double> GetVolume()
    {
        if (!m_hasLoaded) return 1;
        string script = "window.getVolume()";
        string result = await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);

        if (double.TryParse(result, out double volume))
        {
            return volume;
        }
        return 1;
    }

    public async Task SetSyncThreshold()
    {
        var diff1 = SettingService.GetValue(
            SettingConstants.Player.WEB_PLAYER_AV_POSITION_SYNC_THRESHOLD_1,
            SettingConstants.Player.DEFAULT_WEB_PLAYER_AV_POSITION_SYNC_THRESHOLD_1);
        var diff2 = SettingService.GetValue(
            SettingConstants.Player.WEB_PLAYER_AV_POSITION_SYNC_THRESHOLD_2,
            SettingConstants.Player.DEFAULT_WEB_PLAYER_AV_POSITION_SYNC_THRESHOLD_2);
        string script = $"window.setCheckAVSyncDiff({diff1},{diff2})";
        await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);
    }

    public async Task Pause()
    {
        if (!m_hasLoaded) return;
        var script = "window.pause()";
        await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);
    }

    public async Task Resume()
    {
        if (!m_hasLoaded) return;
        var script = "window.resume()";
        await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);
    }

    public async Task Seek(double position)
    {
        if (!m_hasLoaded || WebViewElement?.CoreWebView2 == null)
        {
            // 页面还没加载完成时 window.seek 尚不存在，此时执行也不会生效，
            // 所以先记下来，等 LOADED 之后再补上，避免恢复历史进度丢失。
            m_pendingSeekPosition = position;
            _logger.Info($"WebPlayer.Seek: 播放器未就绪，暂存进度 position={position}");
            return;
        }

        var script = "window.seek(" + position.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ")";
        try
        {
            await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);
            _logger.Debug($"WebPlayer.Seek: position={position}");
        }
        catch (Exception ex)
        {
            _logger.Warn($"WebPlayer.Seek 执行失败: position={position}, {ex.Message}");
        }
    }

    public async Task SetRate(double speed)
    {
        m_rate = speed;
        if (!m_hasLoaded) return;
        var script = $"window.setRate({speed})";
        await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);
    }

    /// <summary>
    /// 销毁当前 WebView2 实例。
    /// 必须真正 Close + 从宿主移除：否则关闭播放器/页面后页面进程、解码器以及 DevTools 窗口
    /// 都不会释放（表现为关掉页面后控制台还开着、旧页面仍在后台缓冲）。
    /// 下一次加载会重新 EnsureCoreWebView2Async 建一个新实例。
    /// </summary>
    public void Stop()
    {
        Interlocked.Increment(ref m_mediaLoadVersion);
        var webView = WebViewElement;
        WebViewElement = null;
        m_webViewLoaded = false;
        m_mappedTempFolderPath = null;
        // WebView 已销毁，脚本接口不再可用：复位就绪标记，避免后续 Seek/Resume 落到空引用上。
        m_hasLoaded = false;
        m_pendingSeekPosition = double.NaN;

        if (webView == null)
        {
            return;
        }

        try
        {
            if (webView.Parent is Panel parent)
            {
                parent.Children.Remove(webView);
            }
        }
        catch (Exception ex)
        {
            _logger.Warn("WebPlayer.Stop: 从宿主移除 WebView 失败", ex);
        }

        try
        {
            webView.Close();
            _logger.Info("WebPlayer.Stop: 已关闭 WebView2 实例");
        }
        catch (Exception ex)
        {
            _logger.Warn("WebPlayer.Stop: 关闭 WebView 失败", ex);
        }
    }

    public async Task<byte[]> CaptureVideo()
    {
        if (!m_hasLoaded) return null;

        await m_captureLock.WaitAsync();

        try
        {
            m_captureTaskCompletionSource = new TaskCompletionSource<byte[]>();

            var script = $"window.captureVideo()";
            await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);

            return await m_captureTaskCompletionSource.Task;
        }
        finally
        {
            m_captureLock.Release();
        }
    }

    private void ReceiveCaptureVideoFrame(WebPlayerCaptureVideoImageData data)
    {
        if (m_captureTaskCompletionSource == null) return;
        try
        {
            // 将Base64字符串转换为字节数组
            if (!string.IsNullOrEmpty(data.ImageData))
            {
                // 删除Base64前缀（如"data:image/png;base64,"）
                var base64Data = data.ImageData.Split(',')[1];
                var bytes = Convert.FromBase64String(base64Data);
                m_captureTaskCompletionSource.TrySetResult(bytes);
            }
            else
            {
                m_captureTaskCompletionSource.TrySetResult(null);
            }
        }
        catch (Exception ex)
        {
            m_captureTaskCompletionSource.TrySetException(ex);
        }
    }

    public void Dispose()
    {
        Stop();
    }

    public async Task FlipVertical()
    {
        if (!m_hasLoaded) return;
        var script = $"window.flipVertical()";
        await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);
    }

    public async Task FlipHorizontal()
    {
        if (!m_hasLoaded) return;
        var script = $"window.flipHorizontal()";
        await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);
    }

    public async Task Zoom(double scaleFactor)
    {
        if (!m_hasLoaded) return;
        var script = $"window.zoom({scaleFactor})";
        await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);
    }

    public async Task Move(double x, double y)
    {
        if (!m_hasLoaded) return;
        var script = $"window.move({x},{y})";
        await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);
    }

    public async Task ResetTransforms()
    {
        if (!m_hasLoaded) return;
        var script = $"window.resetTransforms()";
        await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);
    }

    public async Task TogglePictureInPicture()
    {
        if (!m_hasLoaded) return;
        var script = $"window.togglePictureInPicture()";
        await WebViewElement.CoreWebView2.ExecuteScriptAsync(script);
    }

    public void OpenDevMode()
    {
        try
        {
            WebViewElement.CoreWebView2.Settings.AreDevToolsEnabled = true;
            WebViewElement.CoreWebView2.OpenDevToolsWindow();
        }
        catch (Exception ex)
        {

        }
    }
}
