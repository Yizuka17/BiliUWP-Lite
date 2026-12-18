# PiliPili 源码对照与本轮修正

对照仓库：https://github.com/Yizuka17/PiliPili

2026-11-18 已 fetch 核对，远端 HEAD 与本地均为 `22b8a310686e7b9ba728d76b613d66343d003f42`。以下路径均指该提交。不是只根据截图推测交互。

| 功能 | PiliPili 实现位置与实际行为 | 本项目对应处理 |
| --- | --- | --- |
| 视频整片标记 | `lib/http/sponsor_block.dart:getSkipSegments` 传 BVID、CID；`lib/pages/sponsor_block/block_mixin.dart:handleSBData` 将启用分类中的 `[0,0]` 片段追加到 `videoLabel` | 详情基础信息加载后即请求，移出播放后的延迟任务；请求带 CID。截图视频 BV1RBnB6pEGr 实测接口返回 sponsor/full/[0,0]。 |
| 评论详情界面 | `lib/pages/video/reply/controller.dart:replyReply` 在视频子区域展示 `VideoReplyReplyPanel`；`lib/pages/video/reply_reply/view.dart` 显示主评论、相关回复数、排序、关闭及独立滚动回复列表 | 共用 CommentControl 增加区内详情层，不创建 ContentDialog 或系统窗口，关闭保留原列表滚动位置。 |
| 热门回复定位 | `lib/pages/video/reply/widgets/reply_item_grpc.dart` 传主评论与 child.id；`lib/pages/video/reply_reply/controller.dart` 使用 root/rpid 请求，按 id 定位后清空临时 id，后续只传分页 offset | 热门摘要仅作入口，使用完整线程接口；服务端只回目标摘要且缺少分页游标时回退完整根评论分页；按 RpId 去重并高亮。 |
| 评论分页协议 | `lib/grpc/reply.dart:detailList` 使用 mode 与 FeedPagination；控制器读取 root.count、cursor.isEnd、paginationReply.nextOffset | 对齐协议字段与请求；修正原 gRPC 帧仅支持 255 字节请求的错误，兼容压缩响应和帧边界。 |
| 动态 UP 侧栏 | `lib/pages/dynamics/widgets/up_panel.dart` 展示全部、我、关注 UP 与未读点；`lib/pages/dynamics/controller.dart` 获取 portal/uplist，选择用户切 UP 分类；`lib/pages/dynamics_tab/controller.dart` 向服务器传 hostMid | 读取相同 portal/uplist 列表并分页。选中跳 UP 页签，使用当前工程已有 gRPC 模型对应的 DynAllPersonal 服务端个人 feed，不仅过滤当前已加载卡片。 |
| 触底加载 | `lib/pages/dynamics_tab/view.dart`、`lib/pages/video/reply_reply/view.dart` 在尾项出现时调用 onLoadMore；公共控制器限制加载中及末尾状态 | 审核列表尾部入口，24 个 XAML 页面/控件的加载按钮增加进入可视区域自动触发，保留失败时手动重试。评论详情具备加载锁、错误锁和过期响应检查。 |
| 云端历史列表 | `lib/pages/history/controller.dart` 调 UserHttp.historyList，使用 max/viewAt 翻页 | 原 HistoryViewModel.HistoryWbi 已是云端；历史卡片移除分区、增加文字空间。 |
| 续播来源 | `lib/pages/video/controller.dart` 采用响应 lastPlayCid 与 lastPlayTime，时间为毫秒；显式传 progress 时优先使用它 | 接入播放信息接口 last_play_cid/last_play_time；云端成功时覆盖本地旧进度，失败/离线时保留本地后备。 |
| 字幕优先性 | `lib/models/common/video/subtitle_pref_type.dart` 四项偏好，`lib/pages/video/controller.dart:_setSubtitle` 对排序后的字幕选择；手动 setSubtitle 不修改全局偏好 | 回查现有四项设置及手动当前视频选择。桌面静音自动项允许按播放器静音状态变化，符合本应用环境。 |
| 空降助手设置与时间 | `lib/pages/sponsor_block/view.dart`、`lib/models/common/sponsor_block/skip_type.dart` 提供分类策略、颜色、最短时长、用户 ID 和统计；block_mixin 内部以毫秒处理片段，播放器监听按秒触发 | 回查现有分类/颜色/统计设置；进度条包括完整与最小化两种；本应用按精确秒数判断区间，避免提前一秒跳过，未照搬按秒提前触发条件。 |
| 首页保留推荐 | `lib/pages/rcmd/controller.dart:handleListResponse` 将旧推荐接到新推荐后并维护 lastRefreshAt；旧列表超过 200 时仅保留前 50 | 回查现有向前追加、去重、刷新位置标记及失败保留；列表截断策略未完全照搬。 |
| 编码优先级 | `lib/pages/video/controller.dart:findVideoByQa` 依据 preferCodecs 在目标画质中选择可用编码；没有匹配时采用可用列表第一项 | 回查已持久化的 AVC/HEVC/AV1 顺序与可用编码回退；引擎明确报不支持时额外尝试其他编码。Shaka 解码实现不改。 |
| Windows SMTC | `lib/services/windows_smtc.dart`、`windows_smtc_artwork.dart`、`audio_handler.dart` 同步标题、封面、时间、状态和播放/暂停/切换/拖动；封面转 PNG，有过期异步保护 | 回查现有 UWP SMTC 所有权、元信息、时间和命令路由。并非直接复制 Flutter 原生桥。 |
| 弹幕字体 | `lib/plugin/pl_player/utils/danmaku_options.dart` 采用 canvas_danmaku 字形文本绘制、字号和字重；非 UWP 位图路径 | 用户截图笔画碎裂已在旧安装包复现。检查本项目 NS/Frost 的字形几何路径，改回 DirectWrite DrawTextLayout 绘制，保留字重、墨迹边界留白与 DPI；4.8.20.8 已在同一视频实测确认字形完整。追加修正：缩放/字重变化只重绘当前表面，不清空屏上弹幕，保留暂停与动画时间。 |

UI 验证结果、构建版本与剩余限制见本轮交付说明。源码阅读不等于所有账户、视频及硬件上的实际行为均已验证。

实机记录：4.8.20.8 标题赞助标记在开始播放前可见，同视频 00:03–00:15 密集弹幕字形正常；服务端详情日志验证一个 18 条回复楼完整返回 18 条，一个 310 条回复楼返回 23 条且 hasMore=true。用户实测截图已展示主评论、完整回复数与目标高亮。4.8.20.7 的云端读取调用使用了未注册的 PlayerVM 服务，已在 4.8.20.8 改为复用播放器实例，重新打开及播放通过。

新增手势对照：`lib/plugin/pl_player/view/view.dart:_onPanUpdate` 将画面横向分三等份，累计方向采用 3:1 锁定，中间区域以累计纵向位移超过 2.5 触发一次全屏目标；`lib/pages/setting/models/play_settings.dart` 的 enableSlideFS 默认开启，fullScreenGestureReverse 默认关闭。本项目增加相同两个持久化开关（全局播放设置与播放器播放菜单均可访问），上滑进入/下滑退出，可反向；中间禁用后不劫持亮度音量。指针坐标改为播放器局部坐标，避免窗口位置偏移影响分区。规则有边界、反向、禁用、斜向和阈值检查。

## 最终构建与验证范围

- 最终版本：4.8.20.12 x64 Release，已安装，包状态正常。
- 129 项行为检查（含 gRPC 大帧/压缩/截断以及全屏手势方向、边界、禁用、反向和阈值）；885 个 UWP C# 文件语法检查；86 个页面/控件 XAML 解析；Release 工作流 YAML 与 MSIX 上传路径检查通过。
- MSIX：401 个载荷文件、2741 个数据块、118 个整文件哈希校验通过；签名由构建脚本完成密码学验证并核对证书。
- SHA256：B54D15534305214B484E74A2CE215C026A1CC0054AD98ED0321C5F29A8E6E82E。
- 4.8.20.10 实机确认历史卡片作者正常显示、分类移除、触底追加；动态侧栏及选中 UP 后的个人服务端 feed 正常。4.8.20.8 已确认同视频标题标记、正常播放、密集弹幕字形、评论完整楼与定位；用户截图也确认 18 条回复楼的根评论和目标高亮。
- 暂停时缩放弹幕的重绘修正和实际触屏全屏手势未完成最终实机复核。窗口控制工具反复将 UWP 窗口映射成 ApplicationFrameHost，最终停止界面输入。相关逻辑已编译并通过规则检查，不能将其描述为完成了触屏实测。
- 本地 release 输出只有 MSIX 与公开 CER；GitHub release.yml 也改为直接上传 MSIX、CER，尚未在远端执行工作流。
- 暂停会按既有“上报播放记录”开关同步云端进度；云端读取失败仍保留本地续播后备。

## 4.8.20.14 高画质加载回归修复

- 用户报告杜比与 4K 一直加载。2026-11-18 本机日志确认 Native 高画质保护切换至 Shaka 时，新增的缓存目录映射先于 WebView2 初始化，`LoadUrl` 抛出空引用。改为串行等待 `EnsureCoreWebView2Async` 完成后再映射；关闭/重新加载使用版本号丢弃过期请求，失败清理允许再次初始化。
- 调试包 4.8.20.13 的事件回调使用 CoreWebView2 COM 包装对象引用比较，实测导航成功仍收不到媒体事件。4.8.20.14 改为捕获所属 XAML WebView2 控件来检查生命周期，避免错误丢弃有效回调。
- 播放参数 Base64 经 URL 转义，防止 query 中的 `+` 被当作空格。切换异常会退出加载状态并显示可重试提示。未改 Shaka JavaScript 的解码实现。
- 4.8.20.14 实机：BV1h3W76wE6A，qn=120，媒体状态 3840×2160，画面正常，进度从 00:00 至 00:12；BV1zAhY6MEfj，qn=126，媒体状态 3840×2160，杜比片头及后续动画正常出画面。均由 Native 自动切换至 Shaka，收到 MediaReady 与 NavigationCompleted(success=true)。
- 129 项行为检查与 885 个 C# 语法检查通过；签名构建成功。MSIX 的 401 个文件、2741 个块、118 个整文件哈希校验通过。SHA256：`3A3D5B7CA2CE633BD810338B5CFE2575FB8F664929DF2F74690661A596159102`。
