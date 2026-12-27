# 侧栏精简与顶部自定义快捷入口：设计稿

**日期：2026-12-13。状态：已实现（Core + WinUI 构建 0 错误 0 警告，Core 测试全部通过），待前端验收。**

起因：当前侧栏有 9 个固定导航项 + 1 个分组头（发现、排行榜、乐库与歌手 + 我的音乐 6 项），
在默认和最小窗口下压缩了底部「创建的歌单」可视高度；高频入口与低频个人资产平铺在同一层级，
且「收藏的歌单」与「创建的歌单」割裂在两处。

相关：[`library-sidebar.md`](library-sidebar.md)（原侧栏与导航栈语义）、
[`settings-storage.md`](settings-storage.md)（统一 `config.json` 与 `{ get; set; }` 规则）、
[`settings.md`](settings.md)（默认启动页 `StartupSection`）、
[`collect-follow.md`](collect-follow.md)（收藏歌单与关注歌手端点）。

---

## 0. 已拍板的决策（2026-12-13）

| 决策 | 结论 |
| --- | --- |
| 顶部 6 格样式 | **小图标 + 2~4 字短名**（歌手格为圆形小头像 + 歌手名），不做纯图标 |
| 顶部自定义范围 | **功能入口 + 歌手（关注 / 最近常听）一起支持**，上限 6 格 |
| 个人入口承接 | **先做轻量版**：升级标题栏 `AccountFlyout`，把统计项做成可点击入口并补齐个人二级入口，不另建完整个人页 |
| 底部歌单区 | 将「收藏的歌单」并入底部 `PaneFooter`，与「创建的歌单」做成 **`自建 \| 收藏`** 切换；自建保留刷新/导入/新建，收藏仅留刷新 |

---

## 1. 整体结构：三段式侧栏

```text
┌────────────────────────────┐
│ [图标 发现]    [图标 排行]  │  ← 1. 顶部自定义区（Nav.PaneCustomContent，最多 6 格）
│ [图标 乐库]    [头像 歌手]  │     展开 2 列宫格，行数自适应；收起态 48 DIP 折为单列
│ [       + 自定义快捷       ]│     满 6 格时文案变为「管理快捷」
├────────────────────────────┤
│ ♡  我喜欢的                │  ← 2. 固定核心区（Nav.MenuItems，不再保留分组头）
│ 🕐 最近播放                │     未登录时仅显示「最近播放」
├────────────────────────────┤
│ 自建 | 收藏       ↻  ↓  +  │  ← 3. 底部歌单区（Nav.PaneFooter，独立内滚）
│  [封面] 流行乐          42 │     自建 Tab：启动加载，保留刷新 / 导入 / 新建
│  [封面] 深夜电台        18 │     收藏 Tab：首次切入懒加载，仅留刷新，支持翻页
└────────────────────────────┘
```

- 固定导航项从 **9 项 + 1 分组头** 压减到 **2 项**。
- `MainWindow.SyncPlaylistSectionHeight()` 按 `Nav.MenuItems` 最后一个可见项测量底边；
  顶部自定义区放入 `Nav.PaneCustomContent`（而非 `PaneHeader`，因为 WinUI 模板中 `PaneHeader`
  与折叠按钮同行争宽，且在 `ListSizeCompact` 收起态会被强制隐藏），底边坐标自动随顶部行数变化，
  高度计算逻辑无需重写。

---

## 2. 各区规范

### 2.1 顶部自定义区（`Nav.PaneCustomContent`）

| 维度 | 规范 |
| --- | --- |
| 默认配置 | 首次升级或恢复默认预置 3 格：`发现`、`排行`、`乐库`，留出 3 个空位供用户自选 |
| 展开态（200 DIP） | 2 列宫格，每格约 84×36 DIP，左右边距与下方 `MenuItems` 对齐；1~2 格占 1 行、3~4 格占 2 行、5~6 格占 3 行，0 格时只留下方自定义按钮 |
| 格子内容 | • **功能格**：14 DIP 图标 + 2~4 字短名（单行省略 + 完整名 ToolTip）<br>• **歌手格**：20 DIP 圆形头像 + 歌手名（单行省略 + 完整名 ToolTip）；无头像时显示默认人物图标 |
| 收起态（48 DIP） | 自动切为单列 40×36 居中按钮（仅显示图标或 22 DIP 圆形头像 + ToolTip）；底部自定义按钮收为 40×32 `+` 图标按钮 |
| 选中态 | 使用 `SelectionPillBrush` 独立块高亮；选中顶部任一格时清空 `Nav.SelectedItem` 并隐藏中部 `SelectionPill` |
| 未登录过滤 | 渲染阶段自动隐藏需登录的功能格（`收藏专辑`、`关注歌手`、`音波回忆`），**不改动已保存配置**，重新登录后自动恢复；歌手格匿名也可看歌手详情页，保持可见 |

功能候选清单与短名映射：

| `Key` | 完整名称 | 顶部短名 | 需要登录 | 对应页面 |
| --- | --- | --- | --- | --- |
| `discover` | 发现 | 发现 | 否 | `DiscoverPage` |
| `bangs` | 排行榜 | 排行 | 否 | `BangListPage` |
| `library` | 乐库与歌手 | 乐库 | 否 | `LibraryPage` |
| `collected-albums` | 收藏的专辑 | 专辑 | 是 | `CollectedAlbumsPage` |
| `followed-artists` | 关注的歌手 | 歌手 | 是 | `FollowedArtistsPage` |
| `audio-memory` | 音波回忆 | 回忆 | 是 | `AudioMemoryPage` |

### 2.2 自定义管理面板

点击顶部虚线 `+` 按钮（或收起态 `+` 图标）弹出应用内居中圆角卡片（`ContentDialog` 或亚克力浮层，风格对齐现有对话框）：

1. **布局**随窗口逻辑尺寸调整，内容宽度上限 1056 DIP。左栏宽 184 至 260 DIP，右栏独立滚动。可用内容宽度不足 592 DIP 时改为上下排列。高度随内容收缩，底部固定「恢复默认」和「完成」。
2. **已固定**：左侧显示计数 `N / 6` 和固定项。上下拖动调整顺序，点 `×` 移除。增删和排序即时保存。
3. **常用功能**（普通窗口两列，候选区达到 600 DIP 时三列）：
   - 列出全部 6 项功能，右侧 `+` / `−` 切换固定；已满 6 格时未选项的 `+` 禁用并提示「最多固定 6 项」。
   - 未登录时需登录的 3 项隐藏或置灰标注「登录后可用」。
   - **点击卡片主体**（非右侧 `+`/`−` 按钮）直接关闭面板并 `NavigateRoot` 到该页面，作为未固定功能的兜底直达入口。
4. **关注的歌手**（默认 3 列，空间较窄时 2 列，仅已登录显示，**始终最多展示 6 位**）：
   - 打开面板时按需调用 `IBodianApi.GetFollowedArtistsAsync`（`service/collect/7/list`，一次全量），不在应用启动时提前拉取。
   - 未搜索时优先排已固定歌手并截断至 6 位；总数超过 6 位时标题右侧提供本地搜索框实时筛选（同样只显示前 6 位匹配结果），不展开整表。
   - 头像、歌手名与固定按钮横排。点击右侧 `+` / `−` 切换固定状态。
5. **最近常听**（与关注歌手使用相同的卡片布局，**始终最多展示 6 位**）：
   - 已登录时优先调 `IBodianApi.GetWeeklyPlayRankingAsync`（`ucenter/playdata/play_ranking`），按真实播放次数累加聚合 Top 6 歌手；周播放为空或失败时回落本地 `IPlayHistoryStore`（最多 500 条）聚合。
   - 未登录时直接从本地 `IPlayHistoryStore` 聚合；均为空时显示简短提示。

### 2.3 轻量版个人入口（`AccountFlyout` 升级）

标题栏右上角 `AccountFlyout` 的已登录面板升级为个人资产收口（不依赖统计接口成败）：

- **统计区改为可点击块**（保持 2 列布局，悬停出微底色）：
  - `关注歌手`（数值）→ 关闭弹层并 `Navigate<FollowedArtistsPage>()`
  - `听歌时长`（数值）→ 关闭弹层并 `Navigate<AudioMemoryPage>()`
- **固定个人入口区**（常驻于已登录面板内，即使统计接口超时或失败也始终可用）：
  - `收藏的专辑` → `Navigate<CollectedAlbumsPage>()`
  - `关注的歌手` → `Navigate<FollowedArtistsPage>()`
  - `音波回忆` → `Navigate<AudioMemoryPage>()`
- 导航走 **压栈（`Navigate`）** 而非换根，与标题栏「设置」一致：点左上角返回可回到原处。

### 2.4 底部歌单区（`PaneFooter` 与 `PlaylistsOverlay`）

- **Header**：
  - 左侧轻量文本 Tab：`自建` | `收藏`（选中态主色加粗，未选中次要色）。
  - 右侧操作按钮：
    - `自建` Tab：`刷新`、`导入`、`新建`。在 200 DIP 宽度下，三颗图标按钮收紧到 24×24 DIP（Spacing=2），如仍偏挤则将「新建 / 导入」合并为一颗 `+` 按钮的 `MenuFlyout`（实现时按实际像素确认）。
    - `收藏` Tab：仅保留 `刷新`。
- **列表与加载策略**：
  - `自建` Tab：保持现有 `SidebarViewModel.Playlists`（启动加载 + 本地新建/导入/编辑/删除即时同步）。
  - `收藏` Tab：复用 `SidebarPlaylistList` 同款 32 DIP 封面行，数据源对接 `IBodianApi.GetCollectedPlaylistsAsync`（`service/collect/4/list`）。**首次切到「收藏」Tab 时才发起请求（懒加载）**，切号或登出时清空并重置懒加载状态。
  - 若收藏歌单超过一页，列表底部自动翻页或展示「加载更多」行，不截断列表。
  - 点击任一收藏歌单 → `NavigateRoot` 到 `PlaylistDetailPage`（携带该歌单 `SourceType`），底部列表高亮该项。
- **收起态浮层（`PlaylistsOverlay`）**：同步支持 `自建歌单` | `收藏歌单` Tab 切换，展开态与收起态共享同一份状态与数据。

---

## 3. 代码核对结论与数据模型

### 3.1 `PlayHistoryEntry` 补齐艺人 ID（向后兼容）

核对 `src/Bowen.Core/Models/PlayHistoryEntry.cs` 确认：当前本地播放历史仅保存 `ArtistText`（拼接串）和 `CoverImage`（专辑封面），**未保存 `ArtistId`**；而 `Track.Artists`（`IReadOnlyList<TrackArtist>`）在记录播放时本身就是完整的。

调整方式：

- 在 `PlayHistoryEntry` 新增可选属性（不破坏旧 `history.json` 反序列化，旧记录自动为空数组）：
  ```csharp
  public TrackArtist[] Artists { get; init; } = [];
  ```
- `PlayHistoryEntry.From(Track, DateTimeOffset)` 拷贝有效条目（`Id > 0 && !string.IsNullOrWhiteSpace(Name)`），`ToTrack()` 同步还原 `Artists`。
- **常听歌手聚合规则**：
  - 仅统计 `Artists` 非空的记录（不从 `ArtistText` 猜 ID）。
  - 按 `Artist.Id` 聚合出现次数（同曲目在 500 条去重历史中记 1 次，按曲目覆盖数与最近播放时间排序）。
  - **头像兜底**：若该歌手同时在已关注列表里，直接复用关注列表里的真实歌手肖像；否则先用该歌手最近播放曲目的 `CoverImage` 兜底；用户点击固定到侧栏时，异步调一次 `GetArtistDetailAsync`（若成功）把真实歌手头像回写进快捷配置快照并刷新 UI。

### 3.2 持久化配置模型（并入统一 `config.json`）

按 `docs/settings-storage.md` §6 的强约束：**所有进入 `config.json` 的属性一律 `{ get; set; }`，不用 `init`**；只加新 section 不升 `schemaVersion`。

在 `AppSettings` 新增：

```csharp
public SidebarSettings Sidebar { get; set; } = new();
```

模型定义（`src/Bowen.Core/Models/SidebarSettings.cs`）：

```csharp
public enum SidebarShortcutKind
{
    Feature,
    Artist,
}

public sealed record SidebarShortcut
{
    public SidebarShortcutKind Kind { get; set; } = SidebarShortcutKind.Feature;

    /// <summary>功能 tag（如 "discover"）或歌手 ID 字符串。</summary>
    public string Key { get; set; } = "";

    /// <summary>仅 Artist 类型使用的展示名快照，保证重启首帧即可渲染。</summary>
    public string Name { get; set; } = "";

    /// <summary>仅 Artist 类型使用的头像 URL 快照。</summary>
    public string AvatarUrl { get; set; } = "";
}

public sealed record SidebarSettings
{
    public const int MaxShortcuts = 6;

    /// <summary>
    /// null 表示从未保存过，Normalized() 补入默认 3 项（发现 / 排行 / 乐库）；
    /// 空数组表示用户主动清空，保留为空。
    /// </summary>
    public SidebarShortcut[]? Shortcuts { get; set; }

    public SidebarSettings Normalized() { ... }
}
```

- `Normalized()` 负责：
  - `Shortcuts == null` → 填充默认 `[discover, bangs, library]`；
  - 过滤非法 `Kind`、未知功能 `Key`、非正数歌手 ID；
  - 按 `(Kind, Key)` 去重并截断至最多 `MaxShortcuts`（6）项。
- 同步在 `AppSettingsJsonContext`、`TolerantEnumConverter`、`JsonAppSettingsStore`（逐 section 容错解析）和 `AppSettings.Normalized()` 中登记 `Sidebar`。
- 写入统一走 `ISettingsStore.UpdateAndFlush(...)`，无需新建配置文件或独立 store。

### 3.3 歌手快捷入口与导航/高亮联动

核对 `src/Bowen.WinUI/Views/ArtistDetailPage.xaml.cs` 确认：
- 页面已实现 `INavigationIdentity`：`("artist", ViewModel.Artist.Id)`。
- 构造走已有工厂 `Func<Artist, ArtistDetailPage>`，仅需 `new Artist { Id = id, Name = name, CoverImage = avatar }` 即可立刻渲染头部并异步加载详情。

**三区互斥高亮规则（`MainWindow.SyncSelection`）**：

| 当前 `PageHost.Content` | 高亮区域 | 其它两区 |
| --- | --- | --- |
| 命中顶部已显示的 `Feature` 格 | 顶部对应格 | `Nav.SelectedItem = null`（收起 `SelectionPill`），底部取消选中 |
| `ArtistDetailPage` 且 `Artist.Id` 命中顶部 `Artist` 格 | 顶部对应歌手格 | 同上 |
| `FavoritesPage` / `RecentPage` | 中部 `Nav.MenuItems`（`SelectionPill` 滑入） | 顶部与底部均不高亮 |
| `PlaylistDetailPage` 且 ID 命中底部当前 Tab 歌单 | 底部对应歌单行 | 顶部与中部不高亮 |
| 均未命中（如启动页设为未固定的「收藏的专辑」） | 三区均不高亮 | 不报错、不误亮 |

现有「设置 → 外观 → 默认打开的页面（`StartupSection`）」保持完全兼容，所有原页面文件与路由均保留不删。

---

## 4. 分阶段实施与验收

| 阶段 | 内容 | 独立验收点 |
| --- | --- | --- |
| **1. 配置与历史数据层（Core）** | `SidebarSettings` / `SidebarShortcut` 并入 `AppSettings` 与 `config.json`；`PlayHistoryEntry` 补 `Artists` 字段；常听歌手聚合器 + 单元测试 | `dotnet test` 全过：默认 3 项、空数组保留、超 6 项截断、去重、坏 section 隔离、旧 `history.json` 兼容、频次排序 |
| **2. 底部双 Tab + `AccountFlyout` 入口（WinUI）** | `SidebarViewModel` 增加收藏歌单懒加载与翻页；`PaneFooter` 与 `PlaylistsOverlay` 改为 `自建 \| 收藏`；`AccountFlyout` 统计可点 + 个人入口区；从 `MenuItems` 移除 4 个低频项与分组头 | 底部双 Tab 切换正常、启动不额外请求收藏歌单、切号清空、头像弹层可直达原 3 页且支持返回 |
| **3. 顶部 6 格 + 管理面板（WinUI）** | `Nav.PaneHeader` 展开 2 列宫格 + 收起 48px 单列降级；自定义管理面板（排序 / 增删 / 恢复默认 / 功能直达 / 关注歌手 / 最近常听）；三区互斥高亮 | 增删排序重启不丢、未登录隐藏需登录格但登录后恢复、歌手格首帧出头像且可进歌手页、默认与最小窗口不溢出、深浅主题正常 |

### 回归检查清单

- [ ] 默认窗口（1280×800）与最小窗口（957×793）下，顶部 1/3/6 格时底部歌单区高度正常、不溢出。
- [ ] 侧栏收起到 48 DIP 图标轨时，顶部 2 列正常折成单列，歌单浮层可切换自建/收藏。
- [ ] 未登录启动时，顶部需登录功能格隐藏、中部只留「最近播放」、底部隐藏；登录后全部自动恢复且配置不丢。
- [ ] 切换账号后，底部自建/收藏歌单正确刷新，不残留上一账号数据。
- [ ] 顶部功能格 / 歌手格、中部 2 项、底部歌单三区切换时高亮严格互斥，无双高亮或 `SelectionPill` 残影。
- [ ] 从侧栏页面进入搜索、设置或无对应入口的详情页时高亮清空，返回后恢复。从搜索进入已固定歌手或当前列表中的歌单时，只高亮对应项。
- [ ] 启动页设为未固定的「收藏的专辑」或「音波回忆」时正常打开、不崩溃、侧栏无误高亮。
