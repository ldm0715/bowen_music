# 导入歌单（波点 / 酷我 / QQ音乐）

2026-12-12 实现并扩展。支持通过分享链接或分享文案导入 **波点音乐**、**酷我音乐** 与 **QQ音乐** 歌单为当前账号的自建歌单。

## 1. 路线选择与实测依据

| 平台 | 导入链路 | 实测结论（2026-12-12） |
| --- | --- | --- |
| **波点音乐** | 客户端直导：`service/playlist/info/{id}` + `musicList` → `POST service/playlist` → `PlaylistMusicWriter` → 封面下载并 `POST service/playlist/uploadPic/{id}` 转存 → `PUT service/playlist` 同步元数据 | `PUT` 直接传外部 CDN 封面会被服务端忽略，先经 `uploadPic` 转存到波点图床后生效 |
| **酷我音乐** | 客户端直导（与波点同源，固定 `source=4`） | 实测 `m.kuwo.cn/newh5app/playlist_detail/3693226479` 在波点 `service/playlist/info/3693226479?source=4` 直接返回完整元数据与 49 首曲目 |
| **QQ音乐** | 走波点官方外部歌单导入队列：`POST playlist/import/qq/music`（`taskType=3`、`urls=[链接]`） + 轮询 `GET playlist/import/list` | 桌面头 + 桌面签名实测走通：提交 `7526057833` 返回 200，约 20 秒后在 `importDoneList` 返回新歌单 `playListId`、歌单名与 480 首曲目 |

## 2. 链接三级校验规则

入口支持直接粘贴 URL，也支持粘贴带分享文案的整段文本（自动提取其中的候选 URL），按以下三级顺序校验：

| 级别 | 失败枚举 | 触发条件 |
| --- | --- | --- |
| 0. 判空 | `EmptyInput` | 输入为空或全空白 |
| 1. 链接正确性 | `InvalidLink` | 文本中提取不到 URL；URL 非法；非支持协议；缺少有效域名；显式 `source` 参数不是正整数 |
| 2. 是否支持平台 | `NotBodianLink` | 不属于波点（`h5app.kuwo.cn/m/bodian/*`、`bodian-oia.kuwo.cn`、`bodian.kuwo.cn`、`bodianmusic://`）、酷我（`kuwo.cn` / `www.kuwo.cn` / `m.kuwo.cn`）或 QQ音乐（`*.y.qq.com`） |
| 3. 是否歌单 | `NotPlaylistLink` / `MissingPlaylistId` | 属于上述三平台但为歌曲 / 专辑 / 歌手 / 榜单 / MV 等非歌单页；或是歌单页但缺少有效正整数歌单 ID（QQ 短链 `c6.y.qq.com/base/fcgi-bin/u?__=...` 允许直接交给服务端展开） |

## 3. 实现分层

### Core（`src/Bowen.Core/`）

| 文件 | 说明 |
| --- | --- |
| `Api/Endpoints.cs` | 新增 `PlaylistImportSubmit`（`playlist/import/qq/music`）与 `PlaylistImportList`（`playlist/import/list`） |
| `Api/Dto/Requests/ExternalPlaylistImportBody.cs` | 外部导入提交请求体 |
| `Api/Dto/ExternalPlaylistImportPayloads.cs` | 外部导入任务列表响应 DTO |
| `Models/ExternalPlaylistImport.cs` | 外部导入快照与单条任务领域模型 |
| `Api/IBodianApi.cs`、`Api/BodianApi.cs` | `SubmitExternalPlaylistImportAsync`、`GetExternalPlaylistImportsAsync` |
| `Services/BodianPlaylistLinkParser.cs` | 波点 / 酷我 / QQ音乐链接提取与三级校验 |
| `Services/Abstractions/IPlaylistImportService.cs` | 预览 / 导入模型与服务接口 |
| `Services/Implementations/PlaylistImportService.cs` | 波点/酷我直导（含封面转存）与 QQ音乐服务端异步轮询编排 |

### UI（`src/Bowen.WinUI/`）

| 文件 | 说明 |
| --- | --- |
| `Themes/Icons.xaml` | `IconImport` 矢量图标 |
| `Controls/ImportPlaylistDialogContent.xaml(.cs)` | 导入对话框：波点/酷我支持解析预览 + 自定义名称与隐私；QQ音乐识别后直接可点导入并展示服务端匹配状态 |
| `MainWindow.xaml(.cs)` | 展开态与收起态浮层「创建的歌单」标题行入口与结果通知（含后台排队超时提示） |
| `ViewModels/SidebarViewModel.cs` | `InsertPlaylist` 将导入结果插入侧栏首位 |
| `App.xaml.cs` | DI 注册 `IPlaylistImportService`（注入共享 `HttpMessageHandler` 用于封面转存） |
