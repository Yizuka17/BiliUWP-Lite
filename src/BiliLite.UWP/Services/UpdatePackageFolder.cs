using BiliLite.Extensions.Notifications;
using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.System;

namespace BiliLite.Services
{
    internal static class UpdatePackageFolder
    {
        // 文件夹授权与本机绑定，不使用视频下载路径，也不将授权令牌写进设置备份。
        private const string DefaultToken = "BiliLiteDefaultUpdates";
        private const string CustomToken = "BiliLiteCustomUpdates";
        private const string FolderName = "BiliLite 更新包";
        private static StorageItemAccessList Access => StorageApplicationPermissions.FutureAccessList;
        public static bool IsCustom => Access.ContainsItem(CustomToken);
        public static string DisplayPath => SettingService.GetValue(IsCustom ? CustomToken : DefaultToken, @"下载\" + FolderName);

        public static void Select(StorageFolder folder)
        {
            if (string.IsNullOrWhiteSpace(folder.Path)) throw new IOException();
            Access.AddOrReplace(CustomToken, folder);
            SettingService.SetValue(CustomToken, folder.Path);
        }

        public static void Reset()
        {
            if (IsCustom) Access.Remove(CustomToken);
            SettingService.SetValue(CustomToken, "");
        }

        public static async Task<StorageFolder> GetAsync(bool create = true)
        {
            var token = IsCustom ? CustomToken : DefaultToken;
            if (Access.ContainsItem(token))
            {
                try
                {
                    var folder = await Access.GetFolderAsync(token);
                    if (folder.Path != DisplayPath) SettingService.SetValue(token, folder.Path);
                    return folder;
                }
                catch (Exception) when (token == DefaultToken)
                {
                    Access.Remove(DefaultToken);
                }
            }
            if (!create) return null;
            var result = await DownloadsFolder.CreateFolderAsync(FolderName, CreationCollisionOption.GenerateUniqueName);
            Access.AddOrReplace(DefaultToken, result);
            SettingService.SetValue(DefaultToken, result.Path);
            return result;
        }

        public static async Task OpenAsync()
        {
            try
            {
                if (await Launcher.LaunchFolderAsync(await GetAsync())) return;
            }
            catch (Exception) { }
            NotificationShowExtensions.ShowMessageToast("无法打开更新包目录，请在下载设置中重新选择");
        }
    }
}
