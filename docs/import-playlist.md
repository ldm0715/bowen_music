# 导入波点歌单

2026-12-12 实现。支持通过波点音乐分享链接导入歌单为当前账号的自建歌单，仅面向波点歌单，不支持外部平台歌单导入。

## 1. 路线选择与解包依据

从 `reverse/android-5.9.8-arm64/blutter/` 静态分析得到两部分信息：

1. 官方「外部歌单导入」链路（`allin/models/playlist/import_songlist.dart`、`import_outer_list_model.dart`、`api_service.dart`）：
   - `POST playlist/import/qq/music`（`taskType`: 1=文本 / 2=图片 / 3=链接）
   - `GET playlist/import/list`、`POST playlist/import/remove`、`GET playlist/import/repeatable`、`POST playlist/import/remove/done`
   - 该链路为安卓独有、面向外部平台歌单的异步爬歌匹配队列，客户端本地不做域名与类型校验，且未在桌面头下实测。
2. 波点分享链接模板与深链路由（`allin/share/share_utils.dart::buildNowWebPageLink`、`allin/models/UniLinkCallbackModel.dart`）：
   - 默认 Web 分享前缀：`https://h5app.kuwo.cn/m/bodian/`
   - 歌单模板：`collection.html?uid={uid}&playlistId={id}&source={source}[&ownerId={ownerId}]`（`source` 缺省或为空时按官方 `_jumpSongListPage` 默认回退为 `4`）
   - 其他波点页面：歌曲 `playMusic.html`、专辑 `album.html`、歌手 `singer.html`、榜单 `rank.html` / `rank_search.html`、MV `play.html`、话题 `topic.html` / `topicRes.html`、下载落地页 `bodian-oia.kuwo.cn/bodian/download.html`
   - App Scheme：`bodian.kuwo.cn://`、`bodianmusic://`（歌单路由参数为 `songlist` + 可选 `source`）

综合可靠性与体验，采用**方案 A（纯客户端直导）**：

- 本地三级校验并提取 `(playlistId, source)`
- 通过已实测接口拉取歌单详情与全量曲目（`service/playlist/info/{id}`、`service/playlist/{id}/musicList`）
- 调用已实测的 `POST service/playlist` 建歌单，再经 `PlaylistMusicWriter.WriteAsync` 写入 `POST service/playlist/music`

## 2. 链接三级校验规则

入口支持直接粘贴 URL，也支持粘贴带分享文案的整段文本（自动提取其中的候选 URL），随后严格按以下三级顺序校验：

| 级别 | 失败枚举 | 触发条件 | 提示要点 |
| --- | --- | --- | --- |
| 0. 判空 | `EmptyInput` | 输入为空或全空白 | 提示粘贴波点歌单链接 |
| 1. 链接正确性 | `InvalidLink` | 文本中提取不到 URL；URL 非法；非支持协议；`http/https` 缺少有效域名；显式 `source` 参数不是正整数 | 提示链接格式不正确 |
| 2. 是否波点 | `NotBodianLink` | 域名不属于波点（仅接受 `h5app.kuwo.cn/m/bodian/...`、`bodian-oia.kuwo.cn`、`bodian.kuwo.cn`、`ab-bodian.kuwo.cn`、`bd-api.kuwo.cn` 及 `bodian.kuwo.cn://`、`bodianmusic://`） | 提示不是波点音乐链接 |
| 3. 是否歌单 | `NotPlaylistLink` / `MissingPlaylistId` | 是波点链接但属于歌曲 / 专辑 / 歌手 / 榜单 / MV / 话题 / 个人页等非歌单页；或是歌单页但缺少有效正整数 `playlistId` | 精确指出具体链接类型（如波点歌曲链接）或缺少歌单 ID |

## 3. 导入流程

1. **解析预览（`IPlaylistImportService.PreviewAsync`）**
   - 先做本地三级校验，不通过不发网络请求。
   - 调 `GetPlaylistInfoAsync(playlistId, source)` 获取歌单名称、封面、创建者与曲目数。
   - 若指定 `source` 下 `info` 返回空，按候选来源（公开 `4` / 自建 `5`）及首屏曲目 `GetPlaylistTracksAsync` 做一次兜底校验，避免部分 `source` 下 `info` 返空导致的误判。
   - 详情与首屏曲目均拿不到时，返回「未找到该歌单，可能已删除或为私密歌单」。
2. **执行导入（`IPlaylistImportService.ImportAsync`）**
   - 使用 `PagedCursor.OneBased(100)` 分页拉取全量曲目（设置页数上限防止异常响应死循环），过滤非正 ID 并保序去重。
   - 调 `CreatePlaylistAsync(targetName, isPrivate)` 创建新歌单。
   - 通过 `PlaylistMusicWriter.WriteAsync` 写入曲目并实时上报进度，支持中途取消与失败计数统计。

## 4. 实现分层

### Core（`src/Bowen.Core/`）

| 文件 | 说明 |
| --- | --- |
| `Services/BodianPlaylistLinkParser.cs` | 链接提取、三级校验与参数解析 |
| `Services/Abstractions/IPlaylistImportService.cs` | 预览 / 导入模型与服务接口 |
| `Services/Implementations/PlaylistImportService.cs` | 预览、全量曲目拉取、建歌单与写入编排 |

### UI（`src/Bowen.WinUI/`）

| 文件 | 说明 |
| --- | --- |
| `Themes/Icons.xaml` | 新增 `IconImport` 图标（Fluent System Icons 24 视框） |
| `Controls/ImportPlaylistDialogContent.xaml(.cs)` | 导入波点歌单对话框内容（链接输入与实时校验、预览卡片、名称与隐私设置、导入进度） |
| `MainWindow.xaml(.cs)` | 展开态与收起态浮层「创建的歌单」标题行新增导入按钮及对话框接线 |
| `ViewModels/SidebarViewModel.cs` | 导入成功后在侧栏首位插入新歌单条目 |
| `App.xaml.cs` | DI 注册 `IPlaylistImportService` |
