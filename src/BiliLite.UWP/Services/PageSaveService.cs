using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml.Controls;
using BiliLite.Models.Attributes;
using BiliLite.Models.Common;
using BiliLite.Models.Databases;
using BiliLite.Pages;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;

namespace BiliLite.Services
{
    [RegisterSingletonService]
    public class PageSaveService
    {
        private static readonly ILogger _logger = GlobalLogger.FromCurrentType();
        private readonly BiliLiteDbContext m_biliLiteDbContext;
        private readonly IMainPage m_mainPage;
        private readonly object m_queueLock = new object();
        private Task m_pendingWrite = Task.CompletedTask;

        public PageSaveService(BiliLiteDbContext biliLiteDbContext, IMainPage mainPage)
        {
            m_biliLiteDbContext = biliLiteDbContext;
            m_mainPage = mainPage;
        }

        public async Task HandleStartApp()
        {
            try
            {
                var mode = SettingService.GetValue<int>(SettingConstants.UI.DISPLAY_MODE, 0);
                if (mode != 0)
                {
                    return;
                }

                if (!SettingService.GetValue(SettingConstants.UI.ENABLE_OPEN_LAST_PAGE,
                        SettingConstants.UI.DEFAULT_ENABLE_OPEN_LAST_PAGE))
                {
                    return;
                }

                var pages = await m_biliLiteDbContext.PageSavedItems.ToListAsync();
                var savedIds = pages.Select(page => page.Id).ToList();

                var limitCount = SettingService.GetValue(SettingConstants.UI.OPEN_LAST_PAGE_LIMIT_COUNT,
                    SettingConstants.UI.DEFAULT_OPEN_LAST_PAGE_LIMIT_COUNT);

                if (limitCount > 0)
                {
                    pages = pages.TakeLast(limitCount).ToList();
                }

                if (!pages.Any()) return;

                m_mainPage.MainPageLoaded += async (_, _) =>
                {
                    // 等待部分资源加载，否则会白屏
                    await Task.Delay(500);
                    // Remove the startup snapshot before queuing the restored tabs.
                    await EnqueueWrite(db =>
                    {
                        db.PageSavedItems.RemoveRange(db.PageSavedItems.Where(page => savedIds.Contains(page.Id)));
                    });
                    foreach (var page in pages)
                    {
                        MessageCenter.NavigateToPage(null, new NavigationInfo()
                        {
                            icon = JsonConvert.DeserializeObject<Symbol>(page.Icon),
                            page = JsonConvert.DeserializeObject<Type>(page.Type),
                            parameters = JsonConvert.DeserializeObject<object>(page.Parameters),
                            title = page.Title,
                        });
                    }
                };
            }
            catch (Exception ex)
            {
                _logger.Error("打开上次的标签页失败", ex);
            }
        }

        // SQLite's async methods still execute database I/O synchronously. Serialize writes
        // on a worker using a separate context so tab navigation never waits for disk.
        private Task EnqueueWrite(Action<BiliLiteDbContext> write)
        {
            lock (m_queueLock)
            {
                var previous = m_pendingWrite;
                m_pendingWrite = Task.Run(async () =>
                {
                    await previous;
                    try
                    {
                        using var db = new BiliLiteDbContext(false);
                        write(db);
                        db.SaveChanges();
                    }
                    catch (Exception ex)
                    {
                        _logger.Error(ex.Message, ex);
                    }
                });
                return m_pendingWrite;
            }
        }

        public string AddPage(string title, Type type, object parameters, Symbol icon)
        {
            try
            {
                var page = new PageSavedDTO
                {
                    Parameters = JsonConvert.SerializeObject(parameters),
                    Type = JsonConvert.SerializeObject(type),
                    Title = title,
                    Icon = JsonConvert.SerializeObject(icon),
                };
                _ = EnqueueWrite(db => db.PageSavedItems.Add(page));
                return page.Id;
            }
            catch (Exception ex)
            {
                _logger.Error(ex.Message, ex);
                return string.Empty;
            }
        }

        public Task UpdatePage(string id, string title, Type type, object parameters, Symbol icon)
        {
            if (string.IsNullOrEmpty(id)) return Task.CompletedTask;
            var serializedParameters = JsonConvert.SerializeObject(parameters);
            var serializedType = JsonConvert.SerializeObject(type);
            var serializedIcon = JsonConvert.SerializeObject(icon);
            return EnqueueWrite(db =>
            {
                var page = db.PageSavedItems.Find(id);
                if (page == null) return;
                page.Title = title;
                page.Type = serializedType;
                page.Parameters = serializedParameters;
                page.Icon = serializedIcon;
            });
        }

        public Task RemovePage(string id)
        {
            if (string.IsNullOrEmpty(id)) return Task.CompletedTask;
            return EnqueueWrite(db =>
            {
                var page = db.PageSavedItems.Find(id);
                if (page != null) db.PageSavedItems.Remove(page);
            });
        }

        public void SaveMainPageTabIndex(int index)
        {
        }
    }
}
