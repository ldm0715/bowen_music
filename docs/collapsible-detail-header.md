# 歌单与专辑详情页：可折叠头部

2026-12-12 实现。优化歌单详情页与专辑详情页的顶部信息栏占位，把更多纵向空间留给曲目列表。AI 歌单页与榜单页本身头部紧凑、显示空间充足，不启用折叠。

## 1. 两态设计

| 形态 | 歌单详情页（`PlaylistDetailPage`） | 专辑详情页（`AlbumDetailPage`） |
| --- | --- | --- |
| **紧凑态（默认）** | 52×52 封面 + 歌单名 + 创建者/曲目数 + 「播放全部」+ 他人歌单显示「收藏」+「展开」+ 自建歌单最右侧「更多」；隐藏副标题、分享与简介栏 | 52×52 封面 + 专辑名 + 可点击歌手入口/曲目数 + 「播放全部」+「收藏」+「展开」；隐藏发行日、分享与简介栏 |
| **展开态** | 完整 150×150 封面、标题、播放/收藏统计、创建者头像行、播放全部/收藏/分享、歌单简介 + 右上角「收起」与最右侧 `⋯` 菜单 | 完整 150×150 封面、标题、发行日、歌手头像入口、播放全部/收藏/分享、专辑简介 + 右上角「收起」按钮 |

封面复用同一个 `Border` / `Image`（通过 `Formats.DetailCoverSize(bool compact)` 在 `52` 与 `150` 间切换），保留 `Motion.SharedCoverKey` 共享封面转场动画；展开/收起切换通过 `Services/DetailHeaderMotion.cs` 播放 FLIP 过渡动画（封面缩放 + 信息块/简介淡入 + 下方曲目区平滑位移）。

## 2. 设置与状态记忆

- 存储在 `ViewModeSettings.CompactDetailHeader`（布尔值，默认 `true`，即默认紧凑态），随统一配置文件持久化。
- 页面右上角点击「展开 / 收起」会直接写回 `ViewModeService.CompactDetailHeader` 并落盘，歌单页与专辑页共享并记住上次状态。
- 「设置 → 外观 → 页面与输入」新增「详情页信息栏」选项（紧凑 / 展开），与页面内按钮实时双向同步。

## 3. 实现分层

- **Core**：`Models/ViewModeSettings.cs` 新增 `CompactDetailHeader`（默认 `true`），更新 `ViewModeSettingsStoreTests`。
- **WinUI**：
  - `Themes/Icons.xaml`：新增 `IconChevronUp`
  - `Formats.cs`：新增 `DetailCoverSize`、`DetailToolbarMargin`、`CompactHeaderSummary`
  - `Services/DetailHeaderMotion.cs`：头部切换的 FLIP Composition 动画
  - `ViewModels/ViewModeService.cs`：新增 `CompactDetailHeader`、`IsDetailHeaderExpanded` 与 `ToggleDetailHeaderCommand`
  - `ViewModels/SettingsViewModel.cs`、`Views/SettingsPage.xaml(.cs)`：新增「详情页信息栏」设置项与外部变更同步
  - `ViewModels/PlaylistDetailViewModel.cs`、`AlbumDetailViewModel.cs` 及对应 XAML 页面、`App.xaml.cs`：接入 `ViewModeService` 实现紧凑 / 展开两态切换
