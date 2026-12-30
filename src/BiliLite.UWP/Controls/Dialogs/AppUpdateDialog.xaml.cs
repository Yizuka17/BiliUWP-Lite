using BiliLite.Extensions;
using BiliLite.Models.Common;
using BiliLite.Models.Responses;
using BiliLite.Services;
using Microsoft.Toolkit.Uwp.UI.Controls;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace BiliLite.Controls.Dialogs
{
    public sealed partial class AppUpdateDialog : ContentDialog
    {
        private readonly AppUpdateService _service;
        private CancellationTokenSource _download;
        private bool _ready;
        private bool _installing;
        internal Task PendingAction { get; private set; } = Task.CompletedTask;

        internal AppUpdateDialog(AppUpdateService service, bool downloaded)
        {
            InitializeComponent();
            _service = service;
            Title = $"发现新版本 {service.Target}";
            ReleaseNotes.Text = service.Release.Notes ?? "";
            SecondaryButtonText = "忽略此版本";
            if (service.Asset == null)
            {
                Status.Text = "没有可自动安装的更新包";
                Detail.Text = $"此版本缺少匹配的 {service.Architecture} 安装包或校验信息，请查看发布详情。";
            }
            else if (downloaded) ShowReady();
            else
            {
                Status.Text = $"{service.Architecture} · {SizeText(service.Asset.Size)}";
                Detail.Text = "下载完成后，由你确认安装时间。";
                PrimaryButtonText = "下载更新";
            }
        }

        private static string SizeText(long bytes) => $"{bytes / 1048576d:0.0} MB";

        private async void OpenRelease(object sender, RoutedEventArgs args) =>
            await LauncherExtensions.OpenInBrowserAsync($"{NewVersionResponse.Releases}/tag/{_service.Release.Tag}");

        private async void OpenNotesLink(object sender, LinkClickedEventArgs args)
        {
            if (Uri.TryCreate(args.Link, UriKind.Absolute, out var link) && link.Scheme == Uri.UriSchemeHttps)
                await LauncherExtensions.OpenInBrowserAsync(link);
        }

        private async void OpenFolder(object sender, RoutedEventArgs args) => await UpdatePackageFolder.OpenAsync();

        private void OnIgnoreClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            SettingService.SetValue(SettingConstants.Other.IGNORE_VERSION, _service.Target.ToString());
        }

        private void OnClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
        {
            if (_installing) args.Cancel = true;
            else _download?.Cancel();
        }

        private void OnPrimaryClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            args.Cancel = true;
            if (!PendingAction.IsCompleted || _service.Asset == null) return;
            PendingAction = _ready ? InstallAsync() : DownloadAsync();
        }

        private void ShowProgress(long received)
        {
            var total = _service.Asset.Size;
            var percent = 100d * received / total;
            Status.Text = received == total ? "正在校验安装包…" : "正在下载更新…";
            Percentage.Text = $"{Math.Floor(percent)}%";
            DownloadProgress.Value = percent;
            Detail.Text = $"{SizeText(received)} / {SizeText(total)}";
        }

        private void ShowReady()
        {
            _ready = true;
            ShowFolder.Visibility = Visibility.Visible;
            Title = $"准备安装 {_service.Target}";
            Status.Text = "安装包已通过校验";
            Detail.Text = "安装会关闭并重新启动应用，请先保存正在进行的操作。";
            Percentage.Text = "";
            DownloadProgress.Visibility = Visibility.Collapsed;
            PrimaryButtonText = "安装并重启";
            SecondaryButtonText = "";
            CloseButtonText = "稍后安装";
            IsPrimaryButtonEnabled = true;
        }

        private async Task DownloadAsync()
        {
            IsPrimaryButtonEnabled = false;
            PrimaryButtonText = "";
            SecondaryButtonText = "";
            CloseButtonText = "取消下载";
            ShowFolder.Visibility = Visibility.Collapsed;
            DownloadProgress.Visibility = Visibility.Visible;
            ShowProgress(0);
            using var cancel = new CancellationTokenSource();
            _download = cancel;
            var progress = new Progress<long>(bytes =>
            {
                if (_download == cancel && !cancel.IsCancellationRequested) ShowProgress(bytes);
            });
            try
            {
                await _service.DownloadAsync(progress, cancel.Token);
                if (!cancel.IsCancellationRequested) ShowReady();
            }
            catch (Exception) when (cancel.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Status.Text = "更新下载失败";
                Detail.Text = ex is InvalidDataException ? ex.Message :
                    ex is UnauthorizedAccessException || ex is FileNotFoundException
                        ? "无法访问更新包目录，请在「设置 → 下载」中重新选择。" : "请检查网络和可用存储空间，然后重试。";
                DownloadProgress.Visibility = Visibility.Collapsed;
                Percentage.Text = "";
                PrimaryButtonText = "重新下载";
                CloseButtonText = "关闭";
                IsPrimaryButtonEnabled = true;
            }
            finally { _download = null; }
        }

        private async Task InstallAsync()
        {
            _installing = true;
            IsPrimaryButtonEnabled = false;
            PrimaryButtonText = "";
            CloseButtonText = "";
            Status.Text = "正在安装更新…";
            Detail.Text = "Windows 将验证安装包签名并更新本应用。";
            DownloadProgress.Visibility = Visibility.Visible;
            DownloadProgress.IsIndeterminate = true;
            try
            {
                await _service.InstallAsync();
                Status.Text = "更新已提交给 Windows";
                Detail.Text = "如果应用未自动重启，请关闭后重新打开。";
            }
            catch (Exception ex)
            {
                Status.Text = "安装失败";
                Detail.Text = ex is InvalidDataException ? ex.Message :
                    $"Windows 未能完成安装（0x{ex.HResult:X8}）。请重试或查看发布详情。";
                _ready = !(ex is InvalidDataException || ex is FileNotFoundException || ex is DirectoryNotFoundException);

                PrimaryButtonText = _ready ? "重试安装" : "重新下载";
                IsPrimaryButtonEnabled = true;
            }
            finally
            {
                _installing = false;
                CloseButtonText = "关闭";
                DownloadProgress.IsIndeterminate = false;
                DownloadProgress.Visibility = Visibility.Collapsed;
            }
        }
    }
}
