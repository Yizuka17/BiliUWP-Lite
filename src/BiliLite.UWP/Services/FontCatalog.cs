using System;
using BiliLite.Models.Attributes;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas.Text;
using Newtonsoft.Json;
using Windows.Storage;

namespace BiliLite.Services
{
    public sealed class FontOption
    {
        public string Name { get; set; }
        public string Source { get; set; }
    }
    public static class FontCatalog
    {
        [SettingKey(typeof(int))]
        public const string UiWeightKey = "UIFontWeight";
        [SettingKey(typeof(int))]
        public const string VideoWeightKey = "VideoDanmakuFontWeight";
        [SettingKey(typeof(int))]
        public const string LiveWeightKey = "LiveDanmakuFontWeight";
        private const string ImportedKey = "ImportedFontSources";
        private static readonly Lazy<List<FontOption>> s_system = new Lazy<List<FontOption>>(() =>
            CanvasTextFormat.GetSystemFontFamilies().OrderBy(x => x).Select(x => new FontOption { Name = x, Source = x }).ToList());

        public static Task LoadSystemFontsAsync() => Task.Run(() => s_system.Value);
        public static List<FontOption> GetOptions(string selected, bool includeSystem = true)
        {
            var result = new List<FontOption> { new FontOption { Name = "跟随页面字体 / 系统默认", Source = "" } };
            try { result.AddRange(JsonConvert.DeserializeObject<List<FontOption>>(SettingService.GetValue(ImportedKey, "[]")) ?? new List<FontOption>()); } catch { }
            if (includeSystem) result.AddRange(s_system.Value);
            if (!string.IsNullOrWhiteSpace(selected) && !result.Any(x => x.Source == selected)) result.Insert(1, new FontOption { Name = selected.Split('#').Last(), Source = selected });
            return result;
        }
        public static async Task<List<FontOption>> ImportAsync(StorageFile file)
        {
            var folder = await ApplicationData.Current.LocalFolder.CreateFolderAsync("Fonts", CreationCollisionOption.OpenIfExists);
            var copy = await file.CopyAsync(folder, Guid.NewGuid().ToString("N") + file.FileType);
            var uri = new Uri("ms-appdata:///local/Fonts/" + copy.Name);
            try
            {
                using var set = new CanvasFontSet(uri);
                var names = set.Fonts.Where(x => x.FamilyNames.Count > 0).Select(x => x.FamilyNames.TryGetValue("en-us", out var english) ? english : x.FamilyNames.Values.First()).Distinct().ToList();
                if (names.Count == 0) throw new InvalidOperationException("文件中没有可用字体");
                var imported = names.Select(name => new FontOption { Name = name + "（导入）", Source = uri.AbsoluteUri + "#" + name }).ToList();
                var saved = GetOptions("", false).Where(x => x.Source.StartsWith("ms-appdata:", StringComparison.OrdinalIgnoreCase)).Concat(imported).ToList();
                SettingService.SetValue(ImportedKey, JsonConvert.SerializeObject(saved));
                return imported;
            }
            catch { await copy.DeleteAsync(); throw; }
        }
        public static string ResolveDanmaku(string source)
        {
            if (!string.IsNullOrWhiteSpace(source)) return source;
            var page = SettingService.GetValue(BiliLite.Models.Common.SettingConstants.UI.FONT_FAMILY, "");
            return string.IsNullOrWhiteSpace(page) ? "Microsoft YaHei UI" : page;
        }
    }
}
