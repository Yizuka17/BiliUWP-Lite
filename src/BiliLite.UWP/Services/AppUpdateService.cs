using BiliLite.Controls.Dialogs;
using BiliLite.Extensions.Notifications;
using BiliLite.Models.Common;
using BiliLite.Models.Responses;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Management.Deployment;
using Windows.Storage;

namespace BiliLite.Services
{
    internal sealed class AppUpdateService
    {
        private static readonly ILogger Logger = GlobalLogger.FromCurrentType();
        private const string LastPackageName = "LastDownloadedUpdatePackageName";
        private static int s_checking;
        private readonly PackageId _id = Package.Current.Id;
        private StorageFile _package;
        private readonly HttpClient _client;
        private readonly Version _current;

        public NewVersionResponse Release { get; private set; }
        public Version Target { get; private set; }
        public string Architecture => _id.Architecture.ToString().ToLowerInvariant();
        public UpdateAsset Asset { get; private set; }

        internal AppUpdateService(HttpClient client)
        {
            _client = client;
            var version = _id.Version;
            _current = new Version(version.Major, version.Minor, version.Build, version.Revision);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("BiliUWP-Lite/" + _current);
        }

        public static async Task CheckAsync(bool silent = false)
        {
            if (Interlocked.CompareExchange(ref s_checking, 1, 0) != 0)
            {
                if (!silent) NotificationShowExtensions.ShowMessageToast("正在检查或下载更新");
                return;
            }
            try
            {
                using var client = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
                {
                    Timeout = TimeSpan.FromSeconds(30)
                };
                var service = new AppUpdateService(client);
                if (!await service.CheckReleaseAsync(silent)) return;
                var dialog = new AppUpdateDialog(service, await service.HasValidDownloadAsync());
                await NotificationShowExtensions.ShowContentDialog(dialog);
                await dialog.PendingAction;
            }
            catch (Exception ex)
            {
                Logger.Warn("检查更新失败", ex);
                if (!silent) NotificationShowExtensions.ShowMessageToast("检查更新失败，请检查网络后重试");
            }
            finally { Interlocked.Exchange(ref s_checking, 0); }
        }

        private async Task<bool> CheckReleaseAsync(bool silent)
        {
            var json = await _client.GetStringAsync(NewVersionResponse.Latest);
            Release = JsonConvert.DeserializeObject<NewVersionResponse>(json) ?? throw new InvalidDataException();
            Target = Release.ParseVersion();
            if (Target <= _current)
            {
                if (!silent) NotificationShowExtensions.ShowMessageToast($"当前版本 {_current}，暂无可用更新");
                return false;
            }
            if (silent && SettingService.GetValue(SettingConstants.Other.IGNORE_VERSION, "") == Target.ToString()) return false;
            Asset = Release.FindPackage(Architecture);
            return true;
        }

        private async Task<bool> HasValidDownloadAsync()
        {
            if (Asset == null) return false;
            try
            {
                var folder = await UpdatePackageFolder.GetAsync(create: false);
                if (folder == null) return false;
                var previous = SettingService.GetValue(LastPackageName, "");
                var name = previous.StartsWith(Path.GetFileNameWithoutExtension(Asset.Name) + " (", StringComparison.Ordinal)
                    && previous.EndsWith(").msix", StringComparison.Ordinal) && Path.GetFileName(previous) == previous
                    ? previous : Asset.Name;
                var file = await folder.TryGetItemAsync(name) as StorageFile;
                if (file == null && name != Asset.Name) file = await folder.TryGetItemAsync(Asset.Name) as StorageFile;
                if (file == null) return false;
                using var stream = await OpenVerifiedAsync(file);
                _package = file;
                return true;
            }
            catch (Exception)
            {
                // 文件可能已被移动或替换，不覆盖用户目录中的已有文件。
                return false;
            }
        }

        private async Task<Stream> OpenVerifiedAsync(StorageFile file)
        {
            if (Target <= _current || Asset == null || file == null) throw new InvalidDataException("没有可用的新版安装包。");
            var handle = await file.OpenAsync(FileAccessMode.Read, StorageOpenOptions.AllowOnlyReaders);
            var stream = handle.AsStreamForRead();
            try
            {
                await Task.Run(() => Asset.Verify(stream, _id.Name, _id.Publisher, Architecture, Target));
                return stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        public async Task DownloadAsync(IProgress<long> progress, CancellationToken cancellation)
        {
            StorageFile partial = null;
            try
            {
                var folder = await UpdatePackageFolder.GetAsync();
                cancellation.ThrowIfCancellationRequested();
                partial = await folder.CreateFileAsync(Asset.Name + ".part", CreationCollisionOption.GenerateUniqueName);
                using (var file = await partial.OpenStreamForWriteAsync())
                {
                    await UpdatePackageTransfer.DownloadAsync(_client, Asset, file, progress, cancellation);
                }
                using (await OpenVerifiedAsync(partial))
                    cancellation.ThrowIfCancellationRequested();
                await partial.RenameAsync(Asset.Name, NameCollisionOption.GenerateUniqueName);
                _package = partial;
                SettingService.SetValue(LastPackageName, _package.Name);
            }
            finally
            {
                if (partial != null && _package != partial)
                {
                    try { await partial.DeleteAsync(StorageDeleteOption.PermanentDelete); }
                    catch (Exception ex) { Logger.Warn("清理未完成的更新包失败", ex); }
                }
            }
        }

        public async Task InstallAsync()
        {
            // 用户确认后重新读取文件并保持只读句柄，交给 Windows 校验签名并更新本应用。
            using var stream = await OpenVerifiedAsync(_package);
            var operation = new PackageManager().AddPackageAsync(new Uri(_package.Path), null, DeploymentOptions.ForceApplicationShutdown);
            if (operation == null) throw new InvalidOperationException("Windows 未启动安装任务。");
            var result = await operation;
            if (result.ExtendedErrorCode != null) throw result.ExtendedErrorCode;
        }
    }
}
