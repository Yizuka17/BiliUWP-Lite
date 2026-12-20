using System;
using BiliLite.Models.Attributes;
using System.Collections.Generic;
using BiliLite.Services;
using Windows.UI;

namespace BiliLite.Models.Common.Player
{
    public enum SponsorSkipPolicy { Always, Once, Manual, ShowOnly, Disabled }
    public sealed class SponsorCategory
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public uint Color { get; set; }
    }
    public static class SponsorBlockPreferences
    {
        [SettingKey(typeof(double))]
        public const string MinDuration = "SponsorMinimumDuration";
        [SettingKey(typeof(bool))]
        public const string ShowToast = "SponsorShowToast";
        [SettingKey(typeof(bool))]
        public const string TrackSkips = "SponsorTrackSkips";
        public static readonly string[] Policies = { "总是跳过", "跳过一次", "手动跳过", "仅显示", "禁用" };
        public static readonly SponsorCategory[] Categories = {
            new SponsorCategory { Key="sponsor", Name="赞助 / 恰饭", Color=0xFF00D400 },
            new SponsorCategory { Key="selfpromo", Name="无偿 / 自我推广", Color=0xFFFFFF00 },
            new SponsorCategory { Key="exclusive_access", Name="独家访问 / 抢鲜体验", Color=0xFF008A5C },
            new SponsorCategory { Key="interaction", Name="三连 / 订阅提醒", Color=0xFFCC00FF },
            new SponsorCategory { Key="poi_highlight", Name="精彩时刻 / 重点", Color=0xFFFF1684 },
            new SponsorCategory { Key="intro", Name="片头", Color=0xFF00FFFF },
            new SponsorCategory { Key="outro", Name="片尾", Color=0xFF0202ED },
            new SponsorCategory { Key="preview", Name="回顾 / 概要", Color=0xFF008FD6 },
            new SponsorCategory { Key="padding", Name="填充内容", Color=0xFF222222 },
            new SponsorCategory { Key="filler", Name="离题闲聊", Color=0xFF7300FF },
            new SponsorCategory { Key="music_offtopic", Name="非音乐部分", Color=0xFFFF9900 },
            new SponsorCategory { Key="jumpscare", Name="惊吓内容", Color=0xFFE53935 }
        };
        public static bool ShouldAutoSkip(SponsorSkipPolicy policy, bool skipped) =>
            policy == SponsorSkipPolicy.Always || (policy == SponsorSkipPolicy.Once && !skipped);

        public static SponsorSkipPolicy GetPolicy(string category)
        {
            var value = SettingService.GetValue("SponsorPolicy." + category, 1);
            return value >= 0 && value < Policies.Length ? (SponsorSkipPolicy)value : SponsorSkipPolicy.Once;
        }
        public static Color GetColor(SponsorCategory category)
        {
            var value = SettingService.GetValue("SponsorColor." + category.Key, (long)category.Color);
            return Color.FromArgb((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
        }
        public static void SaveColor(string category, Color color) => SettingService.SetValue("SponsorColor." + category,
            (long)((uint)color.A << 24 | (uint)color.R << 16 | (uint)color.G << 8 | color.B));
    }
}
