using ArtisanCode.SimpleAesEncryption;
using BiliLite.Extensions;
using BiliLite.Extensions.Notifications;
using BiliLite.Models.Attributes;
using BiliLite.Models;
using Microsoft.Extensions.DependencyInjection;
using BiliLite.Models.Common;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Windows.UI.Xaml.Controls;
using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Tomlyn;
using Tomlyn.Model;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace BiliLite.Services
{
    public class SettingsImportExportService
    {
        private static readonly ILogger _logger = GlobalLogger.FromCurrentType();
        private const string SETTINGS_EXPORT_KEY = "4bmsD9chgoP1jdohv2+OV9Pv2403r4IfJU18ixpFWQA=";
        private const string SETTINGS_EXPORT_IV = "ABxrLAWa7MrKg6w1xxtZmw==";
        private readonly RijndaelMessageEncryptor m_encryptor;
        private readonly RijndaelMessageDecryptor m_decryptor;
        private readonly SettingSqlService m_settingSqlService;

        public SettingsImportExportService(SettingSqlService settingSqlService)
        {
            m_settingSqlService = settingSqlService;
            var config = new SimpleAesEncryptionConfiguration()
            {
                CipherMode = CipherMode.CBC,
                Padding = PaddingMode.PKCS7,
                EncryptionKey = new EncryptionKeyConfigurationElement(256, SETTINGS_EXPORT_KEY),
            };
            m_encryptor = new RijndaelMessageEncryptor(config);
            m_decryptor = new RijndaelMessageDecryptor(config);
        }

        private void ExportSettingsCore(TomlTable model, Type settingsType)
        {
            var fields = settingsType.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            foreach (var field in fields)
            {
                try
                {
                    var attributes = field.GetCustomAttributes(false);
                    var keyAttribute = attributes.FirstOrDefault(x => x.GetType() == typeof(SettingKeyAttribute));
                    if (!(keyAttribute is SettingKeyAttribute settingKeyAttribute)) continue;
                    var key = field.GetRawConstantValue().ToString();

                    object value = null;

                    if (settingKeyAttribute.UseSqlDb)
                    {
                        if (!m_settingSqlService.HasValue(key)) continue;

                        value = GetSettingSqlValueCore(settingKeyAttribute, key);
                    }
                    else
                    {
                        if (!SettingService.HasValue(key)) continue;

                        value = GetSettingValueCore(settingKeyAttribute, key);
                    }

                    model[key] = value;
                }
                catch (Exception ex)
                {
                    throw new Exception($"{field.Name} export failed: {ex.Message}");
                }
            }
        }

        private object GetSettingSqlValueCore(SettingKeyAttribute settingKeyAttribute, string key)
        {
            object value = null;
            if (settingKeyAttribute.Type == typeof(string))
            {
                value = m_settingSqlService.GetValue<string>(key, "");
            }
            else if (settingKeyAttribute.Type == typeof(int))
            {
                value = m_settingSqlService.GetValue<int>(key, 0);
            }
            else if (settingKeyAttribute.Type == typeof(long))
            {
                value = m_settingSqlService.GetValue<long>(key, 0);
            }
            else if (settingKeyAttribute.Type == typeof(double))
            {
                value = m_settingSqlService.GetValue<double>(key, 0);
            }
            else if (settingKeyAttribute.Type == typeof(object))
            {
                value = m_settingSqlService.GetValue<object>(key, null);
                value = JsonConvert.SerializeObject(value);
            }
            else if (settingKeyAttribute.Type == typeof(bool))
            {
                value = m_settingSqlService.GetValue<bool>(key, false);
            }

            return value;
        }

        private void SetSettingValueSqlCore(SettingKeyAttribute settingKeyAttribute, string key, TomlTable model)
        {
            if (settingKeyAttribute.Type == typeof(object))
            {
                var value = JsonConvert.DeserializeObject(model[key].ToString());
                m_settingSqlService.SetValue(key, value);
            }
            else if (settingKeyAttribute.Type == typeof(string))
            {
                var value = model[key].ToString();
                m_settingSqlService.SetValue(key, value);
            }
            else if (settingKeyAttribute.Type == typeof(int))
            {
                var value = model[key].ToInt32();
                m_settingSqlService.SetValue(key, value);
            }
            else if (settingKeyAttribute.Type == typeof(long))
            {
                var value = model[key].ToInt64();
                m_settingSqlService.SetValue(key, value);
            }
            else if (settingKeyAttribute.Type == typeof(double))
            {
                var value = (double)model[key];
                m_settingSqlService.SetValue(key, value);
            }
            else
            {
                m_settingSqlService.SetValue(key, model[key]);
            }
        }

        private void SetSettingValueCore(SettingKeyAttribute settingKeyAttribute, string key, TomlTable model)
        {
            if (settingKeyAttribute.Type == typeof(object))
            {
                var value = JsonConvert.DeserializeObject(model[key].ToString());
                SettingService.SetValue(key, value);
            }
            else if (settingKeyAttribute.Type == typeof(string))
            {
                var value = model[key].ToString();
                SettingService.SetValue(key, value);
            }
            else if (settingKeyAttribute.Type == typeof(int))
            {
                var value = model[key].ToInt32();
                SettingService.SetValue(key, value);
            }
            else if (settingKeyAttribute.Type == typeof(long))
            {
                var value = model[key].ToInt64();
                SettingService.SetValue(key, value);
            }
            else if (settingKeyAttribute.Type == typeof(double))
            {
                var value = (double)model[key];
                SettingService.SetValue(key, value);
            }
            else
            {
                SettingService.SetValue(key, model[key]);
            }
        }

        private object GetSettingValueCore(SettingKeyAttribute settingKeyAttribute, string key)
        {
            object value = null;
            if (settingKeyAttribute.Type == typeof(string))
            {
                value = SettingService.GetValue<string>(key, "");
            }
            else if (settingKeyAttribute.Type == typeof(int))
            {
                value = SettingService.GetValue<int>(key, 0);
            }
            else if (settingKeyAttribute.Type == typeof(long))
            {
                value = SettingService.GetValue<long>(key, 0);
            }
            else if (settingKeyAttribute.Type == typeof(double))
            {
                value = SettingService.GetValue<double>(key, 0);
            }
            else if (settingKeyAttribute.Type == typeof(object))
            {
                value = SettingService.GetValue<object>(key, null);
                value = JsonConvert.SerializeObject(value);
            }
            else if (settingKeyAttribute.Type == typeof(bool))
            {
                value = SettingService.GetValue<bool>(key, false);
            }

            return value;
        }

        private async Task ImportSettingsCore(TomlTable model, Type settingsType)
        {
            var fields = settingsType.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            foreach (var field in fields)
            {
                var attributes = field.GetCustomAttributes(false);
                var keyAttribute = attributes.FirstOrDefault(x => x.GetType() == typeof(SettingKeyAttribute));
                if (!(keyAttribute is SettingKeyAttribute settingKeyAttribute)) continue;
                var key = field.GetRawConstantValue().ToString();

                try
                {
                    if (!model.ContainsKey(key)) continue;

                    if (settingKeyAttribute.UseSqlDb)
                    {
                        SetSettingValueSqlCore(settingKeyAttribute, key, model);
                    }
                    else
                    {
                        SetSettingValueCore(settingKeyAttribute, key, model);
                    }
                }
                catch(Exception ex)
                {
                    NotificationShowExtensions.ShowMessageToast($"设置项 {key} 导入失败");
                    _logger.Error($"设置项 {key} 导入失败", ex);
                    await Task.Delay(1000);
                }
            }
        }

        public byte[] EncryptToBinary(string plainText)
        {
            var cyphertext = m_encryptor.Encrypt(plainText);
            return System.Text.Encoding.UTF8.GetBytes(cyphertext);
        }

        public string DecryptFromBinary(byte[] cipherTextBinary)
        {
            var binText = System.Text.Encoding.UTF8.GetString(cipherTextBinary);
            var plaintext = m_decryptor.Decrypt(binText);
            return plaintext;
        }

        private string Decode(byte[] bin)
        {
            var text = DecryptFromBinary(bin);
            return text;
        }

        private byte[] Encode(string text)
        {
            var bin = EncryptToBinary(text);
            return bin;
        }

        private async Task<StorageFile> GetExportFile()
        {
            return await FileExtensions.GetExportFile("bililite设置文件", ".bililiteSettings",
                $"{DateTime.Now.ToString("yyyy-M-d-HH_mm_ss")}");
        }

        private static readonly Type[] JsonSettingsTypes =
        {
            typeof(SettingConstants.UI), typeof(SettingConstants.Player), typeof(SettingConstants.VideoDanmaku),
            typeof(SettingConstants.Live), typeof(SettingConstants.Download), typeof(SettingConstants.Filter),
            typeof(SettingConstants.ShortcutKey), typeof(SettingConstants.Other), typeof(FontCatalog),
            typeof(BiliLite.Models.Common.Player.SponsorBlockPreferences)
        };

        private static bool IsJsonSetting(FieldInfo field)
        {
            return field.IsLiteral && field.FieldType == typeof(string) &&
                field.GetCustomAttribute<SettingKeyAttribute>() != null &&
                !field.Name.Contains("TOKEN") && !field.Name.Contains("USER_ID") &&
                !field.Name.Contains("SECRET") && !field.Name.Contains("COOKIE");
        }

        private sealed class AccountBackup
        {
            [JsonProperty("accessKey")] public string AccessKey { get; set; }
            [JsonProperty("refreshKey")] public string RefreshKey { get; set; }
            [JsonProperty("expires")] public DateTime Expires { get; set; }
            [JsonProperty("userId")] public long UserId { get; set; }
            [JsonProperty("profile")] public MyProfileModel Profile { get; set; }
            [JsonProperty("webLogin")] public bool IsWebLogin { get; set; }
            [JsonProperty("cookies")] public List<HttpCookieItem> Cookies { get; set; }
            [JsonProperty("appKeySecret")] public string AppKeySecret { get; set; }
        }

        public bool RestoredAccount { get; private set; }

        private static AccountBackup CaptureAccount()
        {
            var cookies = App.ServiceProvider.GetRequiredService<CookieService>();
            return new AccountBackup
            {
                AccessKey = SettingService.Account.AccessKey,
                RefreshKey = SettingService.GetValue(SettingConstants.Account.REFRESH_KEY, ""),
                Expires = SettingService.GetValue(SettingConstants.Account.ACCESS_KEY_EXPIRE_DATE, DateTime.MinValue),
                UserId = SettingService.Account.UserID,
                Profile = SettingService.GetValue<MyProfileModel>(SettingConstants.Account.USER_PROFILE, null),
                IsWebLogin = SettingService.GetValue(SettingConstants.Account.IS_WEB_LOGIN, false),
                Cookies = cookies.Cookies ?? new List<HttpCookieItem>(),
                AppKeySecret = SettingService.GetValue(SettingConstants.Account.LOGIN_APP_KEY_SECRET, "")
            };
        }

        private static AccountBackup ReadAccount(JObject account)
        {
            // Do not include credential values from malformed JSON in exception logs.
            try
            {
                var result = account.ToObject<AccountBackup>();
                if (result == null || result.UserId <= 0 || string.IsNullOrWhiteSpace(result.AccessKey) ||
                    result.Profile?.mid > 0 && result.Profile.mid != result.UserId ||
                    !string.IsNullOrEmpty(result.AppKeySecret) && result.AppKeySecret.Split(':').Length != 2 ||
                    result.Cookies?.Any(cookie => cookie == null || string.IsNullOrEmpty(cookie.Name)) == true)
                    throw new FormatException();
                return result;
            }
            catch (Exception)
            {
                throw new FormatException("备份中的账户登录信息无效");
            }
        }

        private static void RestoreAccount(AccountBackup account)
        {
            var previous = CaptureAccount();
            try
            {
                ApplyAccount(account);
            }
            catch
            {
                // Keep the prior session usable if persistence fails during restoration.
                try { ApplyAccount(previous); }
                catch { _logger.Error("恢复原登录状态失败"); }
                throw;
            }
        }

        private static void ApplyAccount(AccountBackup account)
        {
            var cookies = App.ServiceProvider.GetRequiredService<CookieService>();
            cookies.Cookies = account.Cookies ?? new List<HttpCookieItem>();
            cookies.BiliTicket = null;
            SettingService.SetValue(SettingConstants.Account.BILI_TICKET, "");
            SettingService.SetValue(SettingConstants.Account.WBI_KEY_TIME, 0L);
            SettingService.SetValue(SettingConstants.Account.LOGIN_APP_KEY_SECRET, account.AppKeySecret ?? "");
            SettingService.Account.ResetLoginAppKeyCache();
            SettingService.SetValue(SettingConstants.Account.IS_WEB_LOGIN, account.IsWebLogin);
            SettingService.SetValue(SettingConstants.Account.REFRESH_KEY, account.RefreshKey ?? "");
            SettingService.SetValue(SettingConstants.Account.ACCESS_KEY_EXPIRE_DATE, account.Expires);
            SettingService.SetValue(SettingConstants.Account.USER_PROFILE,
                account.Profile ?? (account.UserId > 0 ? new MyProfileModel { mid = account.UserId } : null));
            SettingService.SetValue(SettingConstants.Account.USER_ID, account.UserId);
            SettingService.SetValue(SettingConstants.Account.ACCESS_KEY, account.AccessKey);
        }

        public async Task<bool> ExportJsonSettings(bool includeAccount = false)
        {
            try
            {
                AccountBackup account = null;
                if (includeAccount)
                {
                    if (!SettingService.Account.Logined || SettingService.Account.UserID <= 0)
                    {
                        NotificationShowExtensions.ShowMessageToast("请先登录账户，再备份登录信息");
                        return false;
                    }
                    account = CaptureAccount();
                }
                var file = await FileExtensions.GetExportFile("哔哩哔哩设置备份", ".json",
                    $"BiliUWP-settings-{DateTime.Now:yyyy-MM-dd-HHmmss}");
                if (file == null) return false;
                var values = new JObject();
                foreach (var field in JsonSettingsTypes.SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static)).Where(IsJsonSetting))
                {
                    var attr = field.GetCustomAttribute<SettingKeyAttribute>();
                    var key = (string)field.GetRawConstantValue();
                    if (attr.UseSqlDb ? !m_settingSqlService.HasValue(key) : !SettingService.HasValue(key)) continue;
                    try
                    {
                        var value = attr.UseSqlDb ? GetSettingSqlValueCore(attr, key) : GetSettingValueCore(attr, key);
                        values[key] = value == null ? JValue.CreateNull() :
                            attr.Type == typeof(object) ? JToken.Parse((string)value) : JToken.FromObject(value);
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException($"设置项 {key} 无法备份", ex);
                    }
                }
                var backup = new JObject { ["format"] = "BiliUWP-Lite-settings", ["version"] = 1, ["settings"] = values };
                if (account != null) backup["account"] = JObject.FromObject(account);
                await FileIO.WriteTextAsync(file, backup.ToString(Formatting.Indented));
                return true;
            }
            catch (Exception ex)
            {
                if (includeAccount) _logger.Error("包含账户的 JSON 设置备份失败");
                else _logger.Error("JSON 设置备份失败", ex);
                NotificationShowExtensions.ShowMessageToast("设置备份失败");
                return false;
            }
        }

        public async Task<bool> ImportJsonSettings()
        {
            RestoredAccount = false;
            try
            {
                var picker = new FileOpenPicker();
                picker.FileTypeFilter.Add(".json");
                var file = await picker.PickSingleFileAsync();
                if (file == null) return false;
                var backup = JObject.Parse(await FileIO.ReadTextAsync(file));
                if (backup.Value<string>("format") != "BiliUWP-Lite-settings" ||
                    backup.Value<int>("version") != 1 || !(backup["settings"] is JObject values))
                    throw new FormatException("无效的设置备份");
                var changes = new List<(SettingKeyAttribute Attribute, string Key, TomlTable Value)>();
                foreach (var field in JsonSettingsTypes.SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
                    .Where(IsJsonSetting).GroupBy(field => (string)field.GetRawConstantValue()).Select(group => group.First()))
                {
                    var key = (string)field.GetRawConstantValue();
                    if (!values.TryGetValue(key, out var token) || token.Type == JTokenType.Null) continue;
                    var attr = field.GetCustomAttribute<SettingKeyAttribute>();
                    var value = attr.Type == typeof(object) ? (object)token.ToString(Formatting.None) : token.ToObject(attr.Type);
                    changes.Add((attr, key, new TomlTable { [key] = value }));
                }
                var accountData = backup["account"] as JObject;
                if (backup["account"] != null && accountData == null) throw new FormatException("无效的账户备份");
                if (changes.Count == 0 && accountData == null) throw new FormatException("备份中没有可恢复的设置");
                var content = new StackPanel { Spacing = 12 };
                content.Children.Add(new TextBlock
                {
                    Text = $"将恢复 {changes.Count} 项应用设置，覆盖对应的当前值。",
                    TextWrapping = Windows.UI.Xaml.TextWrapping.Wrap
                });
                var restoreAccount = new CheckBox
                {
                    Content = "同时恢复账户登录（会替换当前登录并重启应用）",
                    IsChecked = accountData != null
                };
                if (accountData != null) content.Children.Add(restoreAccount);
                var dialog = new ContentDialog
                {
                    Title = "恢复设置",
                    Content = content,
                    PrimaryButtonText = "恢复",
                    CloseButtonText = "取消"
                };
                if (await NotificationShowExtensions.ShowContentDialog(dialog) != ContentDialogResult.Primary) return false;
                var account = accountData != null && restoreAccount.IsChecked == true ? ReadAccount(accountData) : null;
                if (changes.Count == 0 && account == null) return false;
                foreach (var change in changes)
                {
                    if (change.Attribute.UseSqlDb) SetSettingValueSqlCore(change.Attribute, change.Key, change.Value);
                    else SetSettingValueCore(change.Attribute, change.Key, change.Value);
                }
                if (account != null)
                {
                    RestoreAccount(account);
                    RestoredAccount = true;
                }
                return true;
            }
            catch (Exception)
            {
                // A backup can contain account credentials. Avoid logging input values.
                _logger.Error("JSON 设置恢复失败");
                NotificationShowExtensions.ShowMessageToast("设置恢复失败，请检查备份文件");
                return false;
            }
        }

        public async Task<bool> ExportSettings()
        {
            var file = await GetExportFile();
            if (file == null) return false;

            try
            {
                var model = Toml.ToModel("");

                ExportSettingsCore(model, typeof(SettingConstants.UI));
                ExportSettingsCore(model, typeof(SettingConstants.VideoDanmaku));
                ExportSettingsCore(model, typeof(SettingConstants.Live));
                ExportSettingsCore(model, typeof(SettingConstants.Player));
                ExportSettingsCore(model, typeof(SettingConstants.Roaming));
                ExportSettingsCore(model, typeof(SettingConstants.Download));
                ExportSettingsCore(model, typeof(SettingConstants.Other));

                var modelString = Toml.FromModel(model);

                var bin = Encode(modelString);

                using var stream = await file.OpenStreamForWriteAsync();
                await stream.WriteAsync(bin, 0, bin.Length);
                await stream.FlushAsync();
                return true;
            }
            catch (Exception ex)
            {
                _logger.Error("导出失败", ex);
                NotificationShowExtensions.ShowMessageToast("导出失败，已记录错误");
                return false;
            }
        }

        public async Task<bool> ExportSettingsWithAccount()
        {
            var file = await GetExportFile();
            if (file == null) return false;

            try
            {
                var model = Toml.ToModel("");

                ExportSettingsCore(model, typeof(SettingConstants.UI));
                ExportSettingsCore(model, typeof(SettingConstants.Account));
                ExportSettingsCore(model, typeof(SettingConstants.VideoDanmaku));
                ExportSettingsCore(model, typeof(SettingConstants.Live));
                ExportSettingsCore(model, typeof(SettingConstants.Player));
                ExportSettingsCore(model, typeof(SettingConstants.Roaming));
                ExportSettingsCore(model, typeof(SettingConstants.Download));
                ExportSettingsCore(model, typeof(SettingConstants.Other));

                var modelString = Toml.FromModel(model);

                var bin = Encode(modelString);

                using var stream = await file.OpenStreamForWriteAsync();
                await stream.WriteAsync(bin, 0, bin.Length);
                await stream.FlushAsync();
                return true;
            }
            catch (Exception ex)
            {
                _logger.Error("导出失败", ex);
                NotificationShowExtensions.ShowMessageToast("导出失败，已记录错误");
                return false;
            }
        }

        public async Task<bool> ImportSettings()
        {
            var filePicker = new FileOpenPicker();
            filePicker.FileTypeFilter.Add(".bililiteSettings");
            var file = await filePicker.PickSingleFileAsync();
            if (file == null) return false;
            using var openFile = await file.OpenAsync(FileAccessMode.Read);
            using var stream = openFile.AsStreamForRead();
            var bin = new byte[stream.Length];

            await stream.ReadAsync(bin, 0, bin.Length);

            try
            {
                var text = Decode(bin);
                var model = Toml.ToModel(text);

                await ImportSettingsCore(model, typeof(SettingConstants.UI));
                await ImportSettingsCore(model, typeof(SettingConstants.Account));
                await ImportSettingsCore(model, typeof(SettingConstants.VideoDanmaku));
                await ImportSettingsCore(model, typeof(SettingConstants.Live));
                await ImportSettingsCore(model, typeof(SettingConstants.Player));
                await ImportSettingsCore(model, typeof(SettingConstants.Roaming));
                await ImportSettingsCore(model, typeof(SettingConstants.Download));
                await ImportSettingsCore(model, typeof(SettingConstants.Other));
            }
            catch (Exception ex)
            {
                _logger.Error("导入失败", ex);
                NotificationShowExtensions.ShowMessageToast("导入失败，已记录错误");
                return false;
            }
            return true;
        }
    }
}
