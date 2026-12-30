using System;
using BiliLite.Models.Common;
using BiliLite.Services;
using BiliLite.Services.Interfaces;
using Microsoft.UI.Xaml.Controls;
using Windows.UI.Core;
using Windows.UI.Xaml;

namespace BiliLite.Controls
{
    internal static class DanmakuNumberSettings
    {
        public static void BindLimit(FrameworkElement owner, NumberBox box, Action<int> changed = null)
        {
            Bind(owner, box, SettingConstants.VideoDanmaku.MAX_NUM, 0, int.MaxValue, changed);
        }

        public static void BindBlur(FrameworkElement owner, NumberBox box, IDanmakuController controller = null)
        {
            if (controller != null && !(controller is NsDanmakuController))
            {
                box.Visibility = Visibility.Collapsed;
                return;
            }
            var ns = controller as NsDanmakuController;
            Bind(owner, box, SettingConstants.VideoDanmaku.MOTION_BLUR,
                SettingConstants.VideoDanmaku.DEFAULT_MOTION_BLUR, 100, value => ns?.SetMotionBlurStrength(value));
            ns?.SetMotionBlurStrength((int)box.Value);
        }

        public static void BindFrameRate(FrameworkElement owner, NumberBox box, IDanmakuController controller = null)
        {
            if (controller != null && !(controller is NsDanmakuController))
            {
                box.Visibility = Visibility.Collapsed;
                return;
            }
            var ns = controller as NsDanmakuController;
            Bind(owner, box, SettingConstants.VideoDanmaku.POWER_SAVING_FRAME_RATE,
                SettingConstants.VideoDanmaku.DEFAULT_POWER_SAVING_FRAME_RATE,
                SettingConstants.VideoDanmaku.MAX_POWER_SAVING_FRAME_RATE,
                value => ns?.SetPowerSavingFrameRate(value), minimum: 30);
            ns?.SetPowerSavingFrameRate((int)box.Value);
        }

        private static void Bind(FrameworkElement owner, NumberBox box, string key, int fallback, int maximum,
            Action<int> changed, int minimum = 0)
        {
            int Normalize(double value) => double.IsNaN(value) ? fallback : (int)Math.Max(minimum, Math.Min(maximum, value));
            int Read() => Normalize(SettingService.GetValue<double>(key, fallback));

            var current = Read();
            box.Minimum = minimum;
            box.Maximum = maximum;
            box.Value = current;
            box.ValueChanged += (_, args) =>
            {
                var value = double.IsNaN(args.NewValue) ? current : Normalize(args.NewValue);
                if (args.NewValue != value) box.Value = value;
                if (value == current) return;
                current = value;
                if (Read() != value) SettingService.SetValue<double>(key, value);
                changed?.Invoke(value);
            };

            // 设置页和播放器可能在不同的标签页或窗口中。
            var dispatcher = owner.Dispatcher;
            void Refresh() => box.Value = Read();
            void OnSettingChanged(object sender, string name)
            {
                if (name != key) return;
                if (dispatcher.HasThreadAccess) Refresh();
                else _ = dispatcher.RunAsync(CoreDispatcherPriority.Normal, Refresh);
            }
            void Subscribe()
            {
                SettingService.ValueChanged -= OnSettingChanged;
                SettingService.ValueChanged += OnSettingChanged;
                Refresh();
            }
            owner.Loaded += (_, __) => Subscribe();
            owner.Unloaded += (_, __) => SettingService.ValueChanged -= OnSettingChanged;
            if (owner.IsLoaded) Subscribe();
        }
    }
}
