using Microsoft.Web.WebView2.Core;
using System;

namespace BiliLite.Services
{
    public static class WebView2UserAgentProvider
    {
        private static readonly ILogger m_logger = GlobalLogger.FromCurrentType();
        private static string m_desktopUserAgent = FallbackDesktopUserAgent;

        public const string FallbackDesktopUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/148.0.0.0 Safari/537.36";

        public static string DesktopUserAgent => m_desktopUserAgent;

        public static void Initialize()
        {
            try
            {
                // 启动阶段只查询运行时版本，避免在窗口尚未激活时创建和泄漏 XAML WebView2 控件。
                var version = CoreWebView2Environment.GetAvailableBrowserVersionString();
                if (Version.TryParse(version?.Split(' ')[0], out var browserVersion))
                {
                    m_desktopUserAgent = FallbackDesktopUserAgent.Replace("148.0.0.0", $"{browserVersion.Major}.0.0.0");
                }
            }
            catch (Exception ex)
            {
                m_logger.Warn("查询 WebView2 版本失败，使用默认 User-Agent", ex);
            }
        }
    }
}
