using System;
using System.Threading.Tasks;
using Microsoft.Toolkit.Uwp.UI;
using Windows.Storage;
using Windows.Storage.AccessCache;

namespace BiliLite.Services
{
    public static class CacheFolderService
    {
        public const string PathKey = "ApplicationCachePath";
        public const string AccessToken = "BiliLite.CacheRoot";
        private static bool s_imageCacheInitialized;
        public static async Task<StorageFolder> GetRootAsync()
        {
            if (StorageApplicationPermissions.FutureAccessList.ContainsItem(AccessToken))
            {
                try { return await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(AccessToken); }
                catch { }
            }
            return await ApplicationData.Current.LocalCacheFolder.CreateFolderAsync("BiliLiteCache", CreationCollisionOption.OpenIfExists);
        }
        public static async Task<StorageFolder> GetTemporaryFolderAsync() => await (await GetRootAsync()).CreateFolderAsync("Temp", CreationCollisionOption.OpenIfExists);
        public static async Task InitializeAsync()
        {
            // Toolkit 6.1.1 keeps its first cache folder for the lifetime of the singleton.
            if (s_imageCacheInitialized) return;
            await ImageCache.Instance.InitializeAsync(await GetRootAsync(), "Images");
            s_imageCacheInitialized = true;
        }
        public static async Task SelectAsync(StorageFolder parent)
        {
            var folder = await parent.CreateFolderAsync("BiliLiteCache", CreationCollisionOption.OpenIfExists);
            var probe = await folder.CreateFileAsync("write-" + Guid.NewGuid().ToString("N") + ".tmp");
            await probe.DeleteAsync();
            StorageApplicationPermissions.FutureAccessList.AddOrReplace(AccessToken, folder);
            SettingService.SetValue(PathKey, folder.Path);
            await InitializeAsync();
        }
        public static async Task ResetAsync()
        {
            if (StorageApplicationPermissions.FutureAccessList.ContainsItem(AccessToken)) StorageApplicationPermissions.FutureAccessList.Remove(AccessToken);
            SettingService.SetValue(PathKey, "");
            await InitializeAsync();
        }
    }
}
