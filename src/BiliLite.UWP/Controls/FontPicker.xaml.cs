using System;
using System.Collections.Generic;
using System.Linq;
using BiliLite.Services;
using BiliLite.Extensions.Notifications;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace BiliLite.Controls
{
    public sealed partial class FontPicker : UserControl
    {
        private string m_key, m_weightKey;
        private bool m_loading;
        public FontPicker() { InitializeComponent(); }
        public void Initialize(string key, string weightKey)
        {
            m_loading = true; m_key = key; m_weightKey = weightKey;
            var selected = SettingService.GetValue(key, "");
            var options = FontCatalog.GetOptions(selected);
            options[0].Name = key == BiliLite.Models.Common.SettingConstants.UI.FONT_FAMILY ? "系统默认" : "跟随页面字体";
            Families.ItemsSource = options; Families.SelectedValue = selected;
            var weights = new List<KeyValuePair<int, string>> {
                new KeyValuePair<int,string>(0, key == BiliLite.Models.Common.SettingConstants.UI.FONT_FAMILY ? "默认字重" : "跟随页面字重"), new KeyValuePair<int,string>(100, "100 · 纤细"),
                new KeyValuePair<int,string>(200, "200 · 特细"), new KeyValuePair<int,string>(300, "300 · 细体"),
                new KeyValuePair<int,string>(400, "400 · 常规"), new KeyValuePair<int,string>(500, "500 · 中等"),
                new KeyValuePair<int,string>(600, "600 · 半粗"), new KeyValuePair<int,string>(700, "700 · 粗体"),
                new KeyValuePair<int,string>(800, "800 · 特粗"), new KeyValuePair<int,string>(900, "900 · 黑体") };
            Weights.ItemsSource = weights; Weights.SelectedValue = SettingService.GetValue(weightKey, 0);
            m_loading = false;
        }
        private void FamilyChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!m_loading && m_key != null && Families.SelectedValue is string source) SettingService.SetValue(m_key, source);
        }
        private void WeightChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!m_loading && m_weightKey != null && Weights.SelectedValue is int weight) SettingService.SetValue(m_weightKey, weight);
        }
        private async void ChooseFile(object sender, RoutedEventArgs e)
        {
            if (m_key == null) return;
            try
            {
                var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
                foreach (var extension in new[] { ".ttf", ".otf", ".ttc" }) picker.FileTypeFilter.Add(extension);
                var file = await picker.PickSingleFileAsync();
                if (file == null) return;
                var fonts = await FontCatalog.ImportAsync(file);
                m_loading = true; Families.ItemsSource = FontCatalog.GetOptions(fonts[0].Source); m_loading = false;
                Families.SelectedValue = fonts[0].Source;
            }
            catch (Exception ex) { NotificationShowExtensions.ShowMessageToast("无法导入字体：" + ex.Message); }
        }
    }
}
