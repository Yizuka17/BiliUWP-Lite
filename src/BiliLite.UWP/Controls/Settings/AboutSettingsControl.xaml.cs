using BiliLite.Extensions;
using BiliLite.Models.Common;
using BiliLite.Services;
using Microsoft.Toolkit.Uwp.Helpers;
using System;
using BiliLite.Extensions.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Windows.ApplicationModel.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

//https://go.microsoft.com/fwlink/?LinkId=234236 上介绍了“用户控件”项模板

namespace BiliLite.Controls.Settings
{
    public sealed partial class AboutSettingsControl : UserControl
    {
        public AboutSettingsControl()
        {
            InitializeComponent();
        }

        private async void Button_Click(object sender, RoutedEventArgs e)
        {
            FrameworkElement button = sender as FrameworkElement;
            switch (button.Tag as string)
            {
                case "btnCheckUpdate":
                    btnCheckUpdate.IsEnabled = false;
                    btnCheckUpdate.Content = "正在检查…";
                    try { await AppUpdateService.CheckAsync(); }
                    finally
                    {
                        btnCheckUpdate.Content = "检查更新";
                        btnCheckUpdate.IsEnabled = true;
                    }
                    break;
                case "exportJson":
                case "importJson":
                    if (button is Button action)
                    {
                        action.IsEnabled = false;
                        try
                        {
                            var service = App.ServiceProvider.GetRequiredService<SettingsImportExportService>();
                            if ((string)button.Tag == "exportJson")
                            {
                                if (await service.ExportJsonSettings(IncludeAccount.IsChecked == true))
                                    NotificationShowExtensions.ShowMessageToast("设置备份成功");
                            }
                            else if (await service.ImportJsonSettings())
                            {
                                if (service.RestoredAccount)
                                {
                                    await CoreApplication.RequestRestartAsync(string.Empty);
                                    NotificationShowExtensions.ShowMessageToast("账户已恢复，请重新启动应用以完成登录");
                                    return;
                                }
                                var restart = new ContentDialog
                                {
                                    Title = "设置恢复成功",
                                    Content = "重新启动应用以应用所有设置。",
                                    PrimaryButtonText = "立即重启",
                                    CloseButtonText = "稍后"
                                };
                                if (await NotificationShowExtensions.ShowContentDialog(restart) == ContentDialogResult.Primary)
                                    await CoreApplication.RequestRestartAsync(string.Empty);
                            }
                        }
                        finally { action.IsEnabled = true; }
                    }
                    break;
                case "btnCleanUpdateIgnore":
                    SettingService.SetValue(SettingConstants.Other.IGNORE_VERSION, "");
                    break;
            }

        }
        private async void AboutSettingsControl_OnLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                version.Text = $"版本 {SystemInformation.ApplicationVersion.Major}.{SystemInformation.ApplicationVersion.Minor}.{SystemInformation.ApplicationVersion.Build}.{SystemInformation.ApplicationVersion.Revision}";
            }
            catch (Exception)
            {
                throw;
            }
        }
    }
}
