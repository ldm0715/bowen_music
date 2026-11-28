# 乐库与歌手（歌手分类广场）

将手机端「歌手」分类广场并入现有「乐库」页，侧栏与页头统一改称「乐库与歌手」，页内以「乐库 / 歌手」双页签切换。

## 1. 接口与实测结论

证据来自 `reverse/android-5.9.8-arm64/blutter/asm/allin/discovery/artist/artist_aggregation_page.dart` 与 `data/discovery_artist_data.dart`，2026-11-28 用 `Bodian.Probe`（桌面请求头、匿名、无签名）实测通过：

| 路径 | 方法 | 参数 | 响应 | 样本 |
| --- | --- | --- | --- | --- |
| `/api/service/artist/categories` | GET | 无 | `{ categories: [{ idname, cats: [{ value, name }] }] }` | `fixtures/artist-categories.json` |
| `/api/service/artist/listByCategories` | GET | `region`、`gender`、`genre`、`pageNum`(1 基)、`pageSize` | `{ pageNum, pageSize, total, pages, rows }` | `fixtures/artist-list-by-categories.json` |

关键边界：
- 分类固定返回三组：`region`（地区）、`gender`（性别）、`genre`（曲风），每组首项均为 `value=0`（「全部」）。
- 分页参数名是 `pageNum` / `pageSize`（1 基），与常规接口的 `pn` / `rn` 不同，在 `PagingConvention` 里新增专用静态约定 `ArtistDirectory`。
- `rows` 元素包含 `id`、`name`、`aliasName`、`pic`、`fansCnt`、`musicCnt`、`albumCnt`，直接映射到现有 `Artist` 模型。
- 空结果（如 `88/3/12`）与越界页号（如 `pageNum=9999`）均返回 `code=200` + `rows: []`，走标准游标结束判定（收到 0 条即 `Exhausted`），不复刻手机端硬编码 `total / 30` 的判断。

## 2. 页面与交互设计

- **入口与命名**：侧栏 `LibraryItem`、页面标题及设置页启动页选项改为「乐库与歌手」（配置键仍为 `StartupSection.Library`，兼容已有配置）。
- **页内页签**：页头下方放 `PillTabBar`（「乐库」 / 「歌手」），默认选中「乐库」；两个内容面板常驻可视树，仅切换 `Visibility` 以保留滚动位置与已加载数据。
- **按需加载**：首次进入页面只拉乐库导航；首次切换到「歌手」页签时再拉分类并在分类到位后拉默认筛选（全部 / 全部 / 全部）的第一页歌手。
- **筛选与分页**：
  - 地区 / 性别 / 曲风三行 `PillTabBar`（`WrapItems="True"`），与 `LibraryCategoryPage` 的分类条风格一致。
  - 切换任一筛选项时立即取消在途请求（递增版本号 + `CancellationToken`），重置游标并拉取新条件下的第一页，避免快速连点导致旧响应覆盖新结果。
  - 歌手展示沿用 132 DIP 圆形 `PersonPicture` 网格卡片，下方显示歌手名与单曲数，挂载 `Motion.SharedCoverKey` 与 `AutoPaging` / `PagingEndNote`，点击进入 `ArtistDetailPage`。
  - 加载与错误状态统一使用 `LoadingView` / `LoadErrorView`。

## 3. 验收检查项

- 侧栏显示「乐库与歌手」，设置页启动页下拉同步显示「乐库与歌手」。
- 首次进入页头默认在「乐库」页签，15 个大类卡片及进入分类详情页行为与原先一致。
- 切到「歌手」页签后加载地区 / 性别 / 曲风三行标签与歌手网格，滚动到底部自动续加载并出现「没有更多了哦~」或「加载失败 / 重试」。
- 切换不同地区 / 性别 / 曲风组合能正确刷新列表；快速连续点击多个筛选标签后结果与最后一次选择一致；无结果组合（日本 + 组合 + 蓝调）显示空态文案不报错。
- 点击歌手卡片能带共享头像动画进入歌手详情页，返回后页签、筛选条件与滚动位置保持不变。
- 断网/失败时展示统一错误页并可点击重试恢复。
