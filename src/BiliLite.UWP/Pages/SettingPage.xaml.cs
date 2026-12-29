using BiliLite.Services.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Core;
using Windows.Foundation;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using BiliLite.Extensions;
using BiliLite.Extensions.Notifications;
using BiliLite.Models.Common.Settings;
using BiliLite.ViewModels.Settings;
using CommunityToolkit.WinUI;
using CommunityToolkit.WinUI.Controls;
using Microsoft.Extensions.DependencyInjection;
using BiliLite.Services;
using System.Diagnostics;

// https://go.microsoft.com/fwlink/?LinkId=234238 上介绍了“空白页”项模板

namespace BiliLite.Pages
{
    /// <summary>
    /// 可用于自身或导航至 Frame 内部的空白页。
    /// </summary>
    public sealed partial class SettingPage : BasePage, IUpdatePivotLayout
    {
        private readonly SettingPageViewModel m_viewModel;
        private ThemeService m_themeService;
        private bool m_isSearching = false;
        private readonly HashSet<PivotItem> m_initializedSettings = new HashSet<PivotItem>();

        public SettingPage()
        {
            m_viewModel = App.ServiceProvider.GetRequiredService<SettingPageViewModel>();
            m_themeService = App.ServiceProvider.GetRequiredService<ThemeService>();
            this.InitializeComponent();
            BiliLite.Controls.PivotIndicatorAnimation.SetNavigationHost(pivot, settingsNavigation);
            BiliLite.Controls.PivotIndicatorAnimation.SetEnabled(pivot, true);
            Title = "设置";
            pivot.SelectionChanged += Pivot_SelectionChanged;
            Loaded += (_, _) =>
            {
                BiliLite.Controls.PivotIndicatorAnimation.EnsureNavigation(pivot);
                EnsureSelectedSettingsLoaded();
            };
        }

        private void Pivot_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            EnsureSelectedSettingsLoaded();
        }

        private void EnsureSelectedSettingsLoaded()
        {
            if (pivot.SelectedItem is not PivotItem item || item.Name == "UISettings" ||
                !m_initializedSettings.Add(item)) return;
            if (item.Name == "HelpSettings")
            {
                if (txtHelp == null) _ = LoadHelpAsync();
                return;
            }

            try
            {
                if (FindName(item.Name + "Content") is FrameworkElement content)
                    m_themeService.PrepareTypographyBranch(content);
                else
                    m_initializedSettings.Remove(item);
            }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                m_initializedSettings.Remove(item);
                GlobalLogger.FromCurrentType().Warn($"设置页加载失败：{item.Name}", ex);
                NotificationShowExtensions.ShowMessageToast("设置页加载失败，请重试");
            }
        }

        private async Task LoadHelpAsync()
        {
            var help = (Microsoft.Toolkit.Uwp.UI.Controls.MarkdownTextBlock)FindName(nameof(txtHelp));
            try
            {
                help.Text = await FileIO.ReadTextAsync(await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/Text/help.md")));
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        }

        private async void txtHelp_LinkClicked(object sender, Microsoft.Toolkit.Uwp.UI.Controls.LinkClickedEventArgs e)
        {
            if (e.Link == "OpenLog")
            {
                var path = Windows.Storage.ApplicationData.Current.LocalFolder.Path + @"\log\";
                await Windows.System.Launcher.LaunchFolderPathAsync(path);
            }
            else if (!MarkdownLinkExtensions.TryHandleCustomLink(e.Link))
            {
                if (Uri.TryCreate(e.Link, UriKind.Absolute, out var uri))
                {
                    await LauncherExtensions.OpenInBrowserAsync(uri);
                }
            }
        }

        private async void RestartButton_Click(object sender, RoutedEventArgs e) => await CoreApplication.RequestRestartAsync(string.Empty);

        public void UpdatePivotLayout()
        {
            pivot.UseLayoutRounding = !pivot.UseLayoutRounding;
            pivot.UseLayoutRounding = !pivot.UseLayoutRounding;
        }

        private void SearchBox_OnTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
            m_viewModel.SuggestSearchContents.Clear();
            var keyword = sender.Text;
            var searchTextList = SettingsSearchMap.Map.Keys.ToList();

            var searchResults = new List<string>();
            
            foreach (var text in searchTextList.Where(text => text.Contains(keyword)))
            {
                searchResults.Add(text);
                if (searchResults.Count > 9) break;
            }

            m_viewModel.SuggestSearchContents.AddRange(searchResults);
        }

        private void SearchBox_OnGotFocus(object sender, RoutedEventArgs e)
        {
            SearchBox.Width = 300;
        }

        private void SearchBox_OnLostFocus(object sender, RoutedEventArgs e)
        {
            SearchBox.Width = 150;
        }

        private async void SearchBox_OnQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            if (m_isSearching)
            {
                NotificationShowExtensions.ShowMessageToast("上一个搜索执行中");
                return;
            }

            m_isSearching = true;

            try
            {
                if (!SettingsSearchMap.Map.TryGetValue(args.QueryText, out var settingFullName))
                    return;

                var settingParts = settingFullName.Split(':');
                if (settingParts.Length < 2) return;

                var settings = settingParts[0];
                var settingName = settingParts[1];
                var settingExpandName = settingParts.Length > 2 ? settingParts[2] : null;

                // 导航到对应的PivotItem
                if (FindName(settings) is PivotItem pivotItem)
                    pivot.SelectedItem = pivotItem;

                EnsureSelectedSettingsLoaded();
                if (pivot.SelectedItem == UISettings) UISettingsContent.EnsureAdditionalSettingsLoaded();
                await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () => pivot.UpdateLayout());

                // 处理扩展面板
                if (settingExpandName != null &&
                    this.FindChildByElementName(settingExpandName) is SettingsExpander expandElement &&
                    !expandElement.IsExpanded)
                {
                    expandElement.IsExpanded = true;
                    // 先滚到展开项，确保首屏外的开关也会进入可视树。
                    expandElement.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0 });
                    await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () => expandElement.UpdateLayout());
                }

                // 滚动到目标元素
                var element = this.FindChildByElementName(settingName);
                if (element == null) return;

                var scrollViewer = element.FindAscendant<ScrollViewer>();
                if (scrollViewer == null) return;

                var offset = scrollViewer.VerticalOffset + GetVerticalOffsetBetweenElements(element, SearchBox);
                scrollViewer.ChangeView(null, offset, null, disableAnimation: true);

                // 高亮目标元素
                Control card = element switch
                {
                    SettingsCard sc => sc,
                    SettingsExpander se => se,
                    _ => element.FindAscendant<SettingsCard>()
                };

                if (card != null)
                    await HighlightElementAsync(card);
            }
            catch (Exception ex)
            {
                NotificationShowExtensions.ShowMessageToast("搜索失败");
            }
            finally
            {
                m_isSearching = false;
            }
        }

        private async Task HighlightElementAsync(Control element)
        {
            if (element == null) return;

            // TODO: 针对SettingsExpander的样式修改无法生效
            var accentColor = (Color)m_themeService.AccentThemeResource["SystemAccentColor"];
            var accentBrush = new SolidColorBrush(accentColor);

            var backupBackground = element.Background;

            for (int i = 0; i < 2; i++)
            {
                element.Background = accentBrush;
                await Task.Delay(500);
                element.Background = backupBackground;
                if (i < 1) await Task.Delay(500);
            }
        }

        private double GetVerticalOffsetBetweenElements(FrameworkElement element1, FrameworkElement element2)
        {
            try
            {
                // 获取第一个元素相对于窗口的变换
                var transform1 = element1.TransformToVisual(Window.Current.Content);
                var position1 = transform1.TransformPoint(new Point(0, 0));

                // 获取第二个元素相对于窗口的变换
                var transform2 = element2.TransformToVisual(Window.Current.Content);
                var position2 = transform2.TransformPoint(new Point(0, 0));

                // 计算垂直偏移量
                return position1.Y - position2.Y;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"获取偏移量出错: {ex.Message}");
                return 0;
            }
        }
    }
}
