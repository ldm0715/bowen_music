# 文档索引

面向开发者的设计文档与逆向勘查记录。**对外说明看仓库根的 [`README.md`](../README.md)**，这里是从前挂在它下面的那份索引。

## 开始前

**先读 [`roadmap.md`](roadmap.md)** —— 分阶段执行计划；未完成事项看 [`backlog.md`](backlog.md)。

## 目录结构

| 路径 | 说明 |
| --- | --- |
| `src/Bowen.Core/` | `net10.0`，零 UI 依赖：传输层 / 门面 / DTO / 领域模型 / 分页 / 歌词解码 / 凭据。**可独立单测** |
| `src/Bowen.WinUI/` | `net10.0-windows10.0.26100.0`，WinUI 3。页面 / ViewModel / libmpv 播放引擎 / 导航 |
| `tests/Bowen.Core.Tests/` | xunit.v3，用 `fixtures/` 的真实响应做断言，**零真实网络请求** |
| `docs/` | 逆向勘查记录与设计方案 |
| `tools/Bodian.Probe/` | P0 协议探针，一次性控制台工具。**不参与 `Bowen.sln`**，但必须保持可独立构建 |
| `tools/Bodian.AudioProbe/` | 只读音源审计：核对实际返回的码率、容器与解密结果，不输出账号标识或签名地址 |
| `tools/Bodian.ImeProbe/` | 输入法对照探针，复核 WinUI 文本框候选框问题；见 [`ime-candidate-window.md`](ime-candidate-window.md) |
| `tools/Measure-PlayerResources.ps1` | 按进程采样播放期间 CPU 与资源占用 |
| `tools/Verify-WinUIResources.ps1` | 检查 WinUI 输出目录中的 PRI / 资源完整性 |
| `tools/mpv/` | libmpv 音频精简构建的工具链锁定与构建脚本 |
| `libmpv/` | 音频精简版原生库（8.07 MiB）。**已随仓库提供**，克隆后无需额外下载 |
| `installer/` | NSIS 安装脚本。设计与构建方式见 [`release.md`](release.md) |
| `website/` | 官网静态站点（纯静态 Astro，部署于 GitHub Pages）。设计方案见 [`website.md`](website.md) |
| `fixtures/` | 已脱敏的真实响应样本，单测的输入 |
| `apk/` | 逆向用的原始安装包，**不入版本控制**（283 MB 第三方二进制，需自行放置） |
| `artifacts/` | 本机可再生的中间产物，**不入版本控制** |

## 按主题

### 计划与工程

| 文档 | 用途 |
| --- | --- |
| [`roadmap.md`](roadmap.md) | 分阶段执行计划，先读这份 |
| [`backlog.md`](backlog.md) | 未完成事项交接单 |
| [`tech-stack.md`](tech-stack.md) | 技术栈选型：.NET / WinAppSDK / 音频引擎 / SMTC / 工程结构 |
| [`transport.md`](transport.md) | 工程骨架与传输层的落地设计稿：csproj 全文 / 类清单 / DTO 映射 / 测试清单 / 验收命令 |
| [`dev-environment.md`](dev-environment.md) | 开发环境（本机实测状态，换机器时对照） |
| [`settings-storage.md`](settings-storage.md) | **配置文件统一**：单份 `config.json` 的结构、存储层、容错与分阶段迁移 |
| [`release.md`](release.md) | **打包与发布**：三个产物的差别、NSIS 安装器设计、本地复现、首次发版准备 |
| [`website.md`](website.md) | **产品官网**：Fluent 2 视觉规范、5 屏结构、截图替换与 GitHub Pages 部署 |
| [`update.md`](update.md) | **检查更新与安装**：启动自动检查、安装版应用内下载、发布说明展示、跳过此版本 |
| [`proxy.md`](proxy.md) | **网络与代理**：业务请求固定直连、更新通道的代理设置、为什么音频不纳入 |
| [`size-optimization.md`](size-optimization.md) | **编译产物体积优化主文档**：AI/ML 组件剔除、语言资源裁剪、PDB 开关、自包含发布的取舍 |

### 接口与协议

> 接口主文档、逆向勘查记录与音质复核这三份**已不再公开**，见下面[不公开的部分](#不公开的部分)。

| 文档 | 用途 |
| --- | --- |
| [`play-history-sync.md`](play-history-sync.md) | 播放历史同步：手机端最近播放的写入链路、`sourceType` 语义、上报时机与实施方案 |
| [`play-stats.md`](play-stats.md) | 播放统计上报：`service/music/record`、`operate` 语义、按已播比例触发、探针结论与待实现方案 |
| [`audio-memory.md`](audio-memory.md) | 音波回忆：最近一周排行、听歌月报、月度歌单接口与页面方案 |
| [`music-recognize.md`](music-recognize.md) | 听歌识曲：`service/music_match/v2/discern` 协议实测、系统内录 / 麦克风（含哼唱开关）/ 本地文件设计与实现方案 |
| [`collect-follow.md`](collect-follow.md) | 收藏歌单与关注歌手：接口、判定机制、两态按钮与取消确认、验收清单 |
| [`comments-ui.md`](comments-ui.md) | 评论入口与角标、列表与回复、发布和点赞、主题与图片查看、接口约束及验证 |
| [`mv.md`](mv.md) | MV 播放：三处入口、沉浸 MV 页、画面比例、音视频互斥与验收 |
| [`list-paging.md`](list-paging.md) | 列表滚到末尾自动续加载：触发机制、补屏行为、失败重试、挂载点与验收 |

### 界面与交互

| 文档 | 用途 |
| --- | --- |
| [`ui-refresh.md`](ui-refresh.md) | UI 设计与实施记录：主题、渐变与外壳；§10 底部播放器，§11 标题栏与登录，§12 侧栏与列表间距 |
| [`icons.md`](icons.md) | 图标来源与许可（Fluent System Icons） |
| [`animations.md`](animations.md) | 页面 / Tab / 卡片切换、共享封面、歌词展开回位、主题资源保护与验证 |
| [`ambient-color.md`](ambient-color.md) | 封面驱动的动态取色：当前规则、白底封面取色失效的实测、900ms 颜色过渡与验收 |
| [`shell-background.md`](shell-background.md) | 首页背景模式（封面取色 / Mica / 自定义图片 / 纯色）、多色提取改进、Mica 与亚克力联动 |
| [`lyrics-ui.md`](lyrics-ui.md) | 歌词界面方案与第三方代码的许可边界 |
| [`fullscreen-lyrics.md`](fullscreen-lyrics.md) | 全屏歌词实现、滚动选句与点击跳转、验证及性能待办 |
| [`lyrics-appearance.md`](lyrics-appearance.md) | 歌词页外观浮层：字体、字号、行距、对齐、高亮色、亚克力与存储 |
| [`lyrics-appearance-subpages.md`](lyrics-appearance-subpages.md) | 歌词外观面板折叠分组：5 个单开手风琴分组、摘要规则与底部时间偏移 |
| [`lyrics-share-card.md`](lyrics-share-card.md) | 歌词海报：分享面板入口、歌词选择、可自定义卡片、二维码与导出 |
| [`comment-share-card.md`](comment-share-card.md) | 评论分享卡片与图片导出：右键复制 / 保存、卡片版式、页脚复用 |
| [`desktop-lyrics.md`](desktop-lyrics.md) | 桌面歌词：悬停控制、固定字形扫色、穿透、拉伸、吸附与验收 |
| [`search.md`](search.md) | 搜索入口、热榜与历史悬浮面板、综合分段、分类分页及验证记录 |
| [`play-queue.md`](play-queue.md) | 播放队列与播放模式：队列结构、四种模式语义、加入队列入口、右侧抽屉 |
| [`playlist-detail.md`](playlist-detail.md) | 歌单详情页头部、收藏按钮的显示条件、实现与验收清单 |
| [`cover-images.md`](cover-images.md) | 列表封面：加载转圈、QQ CDN 死链修正与按详情补取 |
| [`track-list-toolbar.md`](track-list-toolbar.md) | 列表工具栏、多选与批量操作；「点行 = 追加一首」的语义变更 |
| [`mini-player.md`](mini-player.md) | 小窗：透明圆角浮窗、悬停抽屉与传输区、贴边收起与验收 |
| [`tray.md`](tray.md) | 系统托盘、关闭到托盘与单实例 |
| [`settings.md`](settings.md) | 设置页：入口与页内布局、三种值的分野、应用内快捷键、封面缓存与存储清理 |
| [`create-playlist.md`](create-playlist.md) | 侧栏新建歌单与刷新：接口实测结论、零歌单门控、对话框与验收 |
| [`edit-playlist.md`](edit-playlist.md) | 歌单编辑 |
| [`like-share.md`](like-share.md) | 收藏与分享入口 |
| [`library-sidebar.md`](library-sidebar.md) | 曲库侧栏 |
| [`artist-directory.md`](artist-directory.md) | 乐库与歌手：手机端歌手分类广场接口实测、双页签整合与筛选分页设计 |
| [`discover-card-strip.md`](discover-card-strip.md) | 发现页的横向卡片 |
| [`ranking-cards.md`](ranking-cards.md) | 榜单页 |
| [`track-link.md`](track-link.md) | 曲目行内的歌手 / 专辑跳转；末尾记着行内链接光标不稳这一**未解决**问题 |
| [`ime-candidate-window.md`](ime-candidate-window.md) | 第三方输入法候选框不显示的排查记录与最终结论 |
| [`multi-account.md`](multi-account.md) | 多账号下的本地数据作用域：设备级 / 个人级 / 账号级三分与旧布局迁移 |
| [`account-switch.md`](account-switch.md) | 账号快捷切换：记住的账号清单（DPAPI）、切号不重新认证、登出语义 |
| [`anonymous-browse.md`](anonymous-browse.md) | 匿名浏览：未登录也能进外壳、匿名可用的能力（含实测表） |
| [`phone-login.md`](phone-login.md) | 手机号登录 |
| [`performance.md`](performance.md) | 120 fps 目标的优化范围与验证限制 |
| [`browse-memory.md`](browse-memory.md) | 浏览时内存增长的排查：诊断工具、实测数据、已排除方向与未验证的根页缓存假设 |
| [`libmpv-audio-build.md`](libmpv-audio-build.md) | **libmpv 精简构建维护主文档**：115.22 → 8.07 MiB、裁剪范围、构建、验证、替换、回退与排障 |
| [`audio-effects.md`](audio-effects.md) | **音效**：经典/增强/环境音、mpv `af` 图、环境音程序化生成、libmpv 滤镜白名单与限制 |

## 归档

[`archive/`](archive/) 放已经完成、不再需要跟进的分阶段记录。
