# 播放与界面反馈改进

本次对应反馈的变更：

| 项目 | 行为与入口 |
| --- | --- |
| 自动播放下一条 | 全局播放设置和播放器“…”→播放均有独立开关；与连续播放分 P 分开控制。 |
| 默认画质、音质 | 播放设置顶部可直接选择；音质支持自动、最高可用和指定音轨，不可用时回退。 |
| Shaka 性能 | 沿用现有解码实现。 |
| 投票弹幕 | 按出现时间显示投票卡片，支持登录后选择、查看结果和手动刷新；隐藏弹幕时同步隐藏卡片。 |
| 回复头像 | 楼中楼和热门回复摘要均展示可点击的回复者头像。 |
| 编码 | 支持 AVC、HEVC、AV1 六种优先顺序；缺少码流或引擎报解码不支持时尝试其他可用编码；播放器“…”→播放显示当前编码和引擎。网络故障不触发编码回退。 |
| 空降助手 | 进度条按分类着色；播放设置的“空降助手”统一提供 12 类颜色和总是跳过、跳过一次、手动跳过、仅显示、禁用五种策略，以及最短片段时长、跳过提示、统计跟踪、用户 ID、服务器检查和贡献统计。工具栏保留标记、预览、提交和评价。 |
| 首页刷新 | 默认开启保留推荐列表；新推荐去重后插入前方，旧卡片保持顺序，用一个空位显示上次刷新位置；继续加载时追加到末尾。请求失败或没有新卡片时保留原列表和标记。 |
| 触摸链接 | 富文本中的链接优先接收点击，避免被文本选择截获。 |
| 字幕 | 播放设置→字幕→字幕选择优先性提供默认关闭、优先非 AI、跳过 AI、按静音状态自动选择四种模式；播放器“…”→字幕可手选源。手选仅当前分 P 有效，切换视频后恢复全局偏好。 |
| 页面字体 | 页面、视频弹幕和直播弹幕共用字体列表、TTF / OTF / TTC 导入和字重选择；界面文字（图标除外）即时生效，默认项恢复原样。 |
| 历史续播 | 在媒体打开时应用历史位置，Native / FFmpeg 启动同步时钟后保留位置；每秒、暂停、挂起、切换和退出时保存本地进度，避免未播放时覆盖历史。取消固定两秒回看，保留小数秒位置。 |
| 回复定位 | 在原展开列表中滚动定位并高亮，不打开弹窗；接入新版 DetailList 分页协议，可加载此前和后续回复。 |
| 弹幕绘制 | NSDanmaku 接入实际弹幕字体属性；保留调度和碰撞检测，使用同一套 Win2D 测量绘制字形并留足描边空间，正确缩放高 DPI 图面。寒霜引擎纳入 MIT 源码，修正字形外伸、DPI、连续字号缩放和字重。 |
| 缓存位置 | 性能设置可选目录并保留文件夹授权；播放临时文件立即使用新位置，图片缓存下次启动使用新位置，现有文件不搬迁。下载目录仍在下载设置中单独指定。 |
| 标题标记 | 显示空降助手返回的全视频赞助 / 恰饭、独家访问 / 抢鲜体验等标签，不作为跳过片段。 |
| 空降精度 | 按实际片段边界检测，取消提前半秒触发；FFmpeg 使用精确定位。展开和折叠进度条均显示片段颜色。 |
| SMTC | 增加封面、主标题与分 P/UP 信息、进度同步与拖动、前后分 P、停止和倍速请求；标签页按窗口管理事件所有权，避免重复响应。 |
| 标签页暂停 | 播放设置的“离开视频标签页时自动暂停”默认开启；覆盖加载中切走的情况，返回后手动恢复。 |

投票弹幕和空降助手协议参考 [PiliPili 互动弹幕](https://github.com/Yizuka17/PiliPili/blob/main/lib/http/interactive_danmaku.dart)、[互动卡片模型](https://github.com/Yizuka17/PiliPili/blob/main/lib/models_new/danmaku/interactive.dart)及 [SponsorBlock API](https://github.com/Yizuka17/PiliPili/blob/main/lib/http/sponsor_block.dart)，使用本项目的 UWP 控件和播放器状态接入。

投票和片段提交仅在用户主动点击后发出。网络结果不明确时提示刷新，不自动重发。自定义文本投票选项、评分弹幕和片段静音动作尚不支持；现有静音片段不会被当作跳过片段处理。

## 验证

```powershell
dotnet run --project tests/PlaybackPreferences/PlaybackPreferences.csproj -c Release
```

验证实际偏好类的编码顺序、下载隔离、音轨回退、字幕 AI 元数据识别，并解析项目 C# 源码检查语法。该检查不能代替 UWP 编译和真实视频播放验证。

## 本地 Release 签名

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/New-ReleaseCertificate.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Build-Release.ps1
```

证书主体取自包清单，RSA 3072/SHA-256，仅用于代码签名，有效期为创建日起 17 年。已存在证书时生成脚本拒绝覆盖。

`.signing/` 内保存 PFX、公开 CER、证书元数据和通过当前 Windows 用户 DPAPI 加密的 PFX 密码，整个目录由 Git 忽略。构建优先使用当前用户证书存储中的私钥，无须把明文密码传给 MSBuild。公开 CER 可用于在需要侧载的机器上确认并信任此自签名发行者；此脚本不会自动修改受信任证书存储。

构建需要 UWP Build Tools、Windows SDK 和可用的 NuGet 依赖；脚本允许通过 `-MSBuildPath`、`-TargetPlatformVersion`、`-BuildToolsOverlay` 和 `-LocalNuGetFeed` 指定本地工具环境。

JSBridge 的 UWP SDK 包已对齐主程序的 6.2.10，避免同一次打包重复还原不同版本的原生编译器和运行库。传入 `-LocalNuGetFeed` 时只使用指定的本地源，便于已缓存依赖的离线构建。

如存在 `.signing/build-tools.json`，构建脚本会读取本机已准备好的 MSBuild、工具覆盖目录和本地 NuGet 源；显式命令行参数优先。此文件不进入 Git。

构建完成后，`artifacts/Release/<版本>/<架构>/` 只输出 MSIX 和公开 CER，构建脚本校验签名，不生成发行压缩包或符号包。

## 本次验证结果

- Release x64 4.8.20.6 构建通过，并已安装到本机，沿用 17 年有效期的签名证书。
- 104 项行为检查、883 个 C# 文件语法检查和 105 个 XAML / 项目 / 清单 XML 检查通过，包括字幕偏好、精确续播、片段边界、重复刷新去重、分类策略和自定义颜色保存。
- Windows MediaTimelineController 实测：178 秒的位置调用 Start 后归零，重新设置后恢复 178 秒；Native 和 FFmpeg 的启动 / 恢复路径均已保留原位置。
- 最终包签名与公开 CER 匹配；401 个负载文件、2741 个数据块、118 个完整文件散列及签名中的块映射摘要校验通过。发行目录仅含 MSIX 和 CER 两个文件。
- 证书有效期为 2026-11-17 至 2043-11-17。
- 保留项目既有的依赖版本冲突、SharpCompress 依赖审计和资源语言告警；本次未升级这些依赖。
- 已在本机安装测试版本，通过界面操作验证页面字体 / 字重即时切换和恢复、空降设置排版、缓存入口、NSDanmaku 实际绘制和原位回复高亮。未发送评论、投票或片段提交。
- 字体文件导入、不同 DPI 屏幕切换、带空降数据的视频自动跳过及全视频标签尚未完成覆盖性设备实测。

参考：[PiliPili 字幕优先性](https://github.com/Yizuka17/PiliPili/blob/main/lib/models/common/video/subtitle_pref_type.dart)、[空降设置](https://github.com/Yizuka17/PiliPili/blob/main/lib/pages/sponsor_block/view.dart)、[推荐列表](https://github.com/Yizuka17/PiliPili/blob/main/lib/pages/rcmd/controller.dart)、[回复定位](https://github.com/Yizuka17/PiliPili/blob/main/lib/grpc/reply.dart)。导入字体使用 UWP 本地字体 URI，参考 [Microsoft 的字体文件示例](https://learn.microsoft.com/en-gb/answers/questions/120521/loading-a-font-with-multiple-files)。

渲染参考：[NSDanmaku](https://github.com/xiaoyaocz/NSDanmaku)、[DanmakuFrostMaster](https://github.com/ywmoyue/DanmakuFrostMaster)（本地保留 MIT 许可证）；布局参考 [SettingsCard](https://learn.microsoft.com/en-us/dotnet/communitytoolkit/windows/settingscontrols/settingscard)。界面验证使用 computer-use 技能。
