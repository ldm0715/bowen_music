# 歌词页全屏专用样式

**日期：2026-12-14。** 为歌词页的沉浸全屏态（F11 / 右上角全屏按钮）提供一套独立的居中大歌词布局：整屏通栏显示大字号歌词，四周仅在交互时浮现轻量控件与品牌标识，3 秒无操作自动淡出；同时在设置页与歌词外观面板保留完整可调项。

## 启用条件与配置项

全屏专用样式与窗口态的 `LyricsPageLayout`（经典 / Apple Music）正交：

- 仅当 `_window.IsLyricsFullscreen == true` 且 `LyricsSettings.UseFullscreenStyle == true` 时生效。
- 关闭总开关后，全屏沿用窗口态当前布局（经典或 Apple Music），行为与现有版本一致。
- 退出全屏时自动恢复窗口态布局、对齐方式与字号，不污染用户窗口态偏好。

`LyricsSettings` 新增字段（持久化在 `config.json` 的 `lyrics` 段，缺省回退默认值，兼容旧配置）：

| 字段 | 类型 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `UseFullscreenStyle` | `bool` | `true` | 是否在全屏时启用专用样式 |
| `FullscreenShowLogo` | `bool` | `true` | 全屏左上角是否显示波纹音乐图标与名称 |
| `FullscreenKeepChromeVisible` | `bool` | `false` | 静默时是否保持曲目信息与播控可见（关闭时随 3 秒计时淡出） |
| `FullscreenCenterLyrics` | `bool` | `true` | 全屏时是否强制居中歌词（关闭则跟随歌词页当前对齐设置） |
| `FullscreenFontSize` | `double` | `56` | 全屏独立字号（DIP，范围 `24`–`112`），与窗口态字号解耦 |
| `FullscreenLineGap` | `double` | `24` | 全屏独立行距（DIP，范围 `0`–`64`），与窗口态行距解耦 |
| `FullscreenHorizontalOffsetPercent` | `double` | `0` | 全屏独立水平偏移（百分比，范围 `-30`–`30`），与窗口态偏移解耦 |
| `FullscreenVerticalOffsetPercent` | `double` | `0` | 全屏独立垂直偏移（百分比，范围 `-25`–`25`），与窗口态偏移解耦 |

### 调整入口

1. **设置页 -> 歌词分组**：提供「全屏专用样式」总开关；开启后展示下方 4 个子项（显示品牌标识、静默时保持显示曲目与播控、全屏歌词居中、全屏字号），总开关关闭时子项置灰。
2. **歌词外观面板（`AppearancePane`）**：在全屏专用样式激活时，外观面板中的字号、行距、水平偏移、垂直偏移自动切换为读写全屏独立配置，互不污染窗口态设置；同时可即时切换全屏专用样式开关及子项。

## 布局结构

全屏专用样式启用时，隐藏窗口态的 `LeftStagePanel`（左侧大封面 / 黑胶 / 随身听 / 磁带机 / Apple Music 卡片）、`HeadingHost`、`ControlDeck`、`AppleBottomPill` 与 `SpectrumHost`，改为单层通栏画布 + 四角浮层 + 底边进度条：

```
┌──────────────────────────────────────────────────────────────┐
│  [Logo 波纹音乐]                       [A 外观] [译] [退出]   │  顶栏热区
│                                                              │
│                   And now you gon' be...                     │
│                                                              │
│            It's been a long day without you                  │  通栏大歌词
│                 没有老友你的陪伴 日子真是漫长                  │
│                                                              │
│                  And I'll tell you all...                    │
│                                                              │
│  ┌────┐  See You Again                                       │
│  │封面│  Wiz Khalifa & Charlie Puth  [喜欢]   [|<][||][>|][音量][...] │  底角浮层
│  └────┘                                                      │
├──────────────────░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░┤  2px 底边进度条
└──────────────────────────────────────────────────────────────┘
```

### 1. 主舞台（通栏歌词）

- `LyricsColumnHost` 横跨整屏宽度（左右保留对称留白，如 96–140 DIP 随屏宽自适应），上下留出顶底边缘安全区，避免歌词在极端高度下紧贴屏幕边缘。
- 歌词对齐：`FullscreenCenterLyrics == true` 时临时以 `LyricsAlignment.Center` 渲染；否则沿用 `Lyrics.Alignment`。
- 歌词字号：在 `Lyrics.FontSize` 基础上乘以 `FullscreenFontScale` 并裁剪到安全范围，保持译文字号按既有比例联动。
- 背景复用现有 `BackdropLayer`（封面模糊 / Mica / 自定义图片 / 纯色），不做额外叠加层。

### 2. 左上角：品牌标识

- `Assets/RippleLight.png`（28×28）+ 文本 `波纹音乐`（半透明白色，轻量字重），`IsHitTestVisible="False"`，不拦截鼠标事件。
- 仅在 `FullscreenShowLogo == true` 时显示；默认随 3 秒无操作淡出。
- 全屏态不显示窗口态的「收起歌词 ↓」按钮，避免与「退出全屏」混淆。

### 3. 右上角：调整与退出

横向排列三颗圆形图标按钮（复用 `PlayerRoundIconButtonStyle`）：

1. **歌词外观（`A`）**：打开现有 `AppearancePane`，支持实时调整字号、行距、字体、背景、译文与全屏样式子项。
2. **译文开关**：仅当 `Lyrics.HasTranslation == true` 时显示。与旧版「全屏强制藏译文按钮」不同，全屏专用样式下允许随 chrome 一起浮现，方便在全屏内切换双语。
3. **退出全屏**：调用现有 `ToggleFullscreenAsync()`（与 F11 / Esc 行为一致）。

### 4. 左下角：曲目信息与喜欢

- 56×56 圆角小封面（`CornerRadius="8"`，绑定 `Player.CoverImage`）+ 歌名（单行省略，18px SemiBold）+ 付费/试听微标（如有）+ 歌手名（14px 次级浅白）。
- 右侧紧跟 **喜欢按钮**（复用 `Player.ToggleFavoriteCommand` 与 `Player.Statistics.IsFavorite`）。
- 仅当 `Player.HasTrack == true` 时显示。

### 5. 右下角：核心播控与扩展菜单

横向排列：

1. **上一首 / 播放暂停 / 下一首**：无底色大图标，播放暂停键略大突出，直接绑定 `Player.PreviousCommand` / `TogglePlayPauseCommand` / `NextCommand`。
2. **音量按钮**：复用 `VolumeButton`，悬停在上方弹出竖向滑条；弹层打开期间锁定 chrome 不自动隐藏。
3. **扩展菜单（`...`）**：点击弹出 `Flyout`（`Placement="Top"`，亚克力底），收纳全屏下低频但需要保留的功能，避免底部堆满按钮：
   - **播放模式**（点击循环切换，右侧显示当前模式名）
   - **播放列表**（打开队列抽屉）
   - **评论**（打开评论面板，带评论数角标文本）
   - **音效**（打开音效面板 / 弹出层）
   - **音质**（切换当前曲目音质，显示当前音质标签）
   - **分享**（复制分享链接 / 制作歌词海报）
   - **播放 MV**（仅 `Player.HasMv == true` 时显示）
   - 分割线 + 现有曲目操作项（复用 `TrackActionsMenu`，`Scope="Player"`：查看歌手、查看专辑、加入歌单、下载等）
4. **回到当前歌词**：当用户手动滚动歌词脱离跟随态时，浮在右下角播控上方，与播控区保留明确纵向间距，不重叠。

### 6. 最底边：极细进度条

- 复用现有 `PositionSlider`（贴屏幕最底边）。
- 静默态保持 0.25 透明度、极细高度；鼠标移到底部或拖拽时抬高变亮并弹出 `ProgressTimePopup`。

## 显隐与交互规则

- **复用现有 `_chromeTimer`（3 秒）**：
  - 移动鼠标或按键唤醒全屏四角浮层（淡入 300ms），3 秒无操作淡出（240ms）并关闭命中测试（`IsHitTestVisible = false`），只留通栏歌词与 0.25 透明度的底边进度条。
  - 当 `FullscreenKeepChromeVisible == true` 时，左下角曲目信息与右下角三颗播控常驻可见（保持可点击），右上角调整按钮、左上角 Logo、音量与扩展菜单仍可随 chrome 淡出或统一保持；为避免割裂感，常驻开关开启时仅保持「左下角曲目信息 + 右下角上一首/播放暂停/下一首」常驻，其余辅助控件仍按 3 秒淡出。
  - 任一浮层打开（`AppearancePane`、`CommentsPane`、队列抽屉、音量弹层、扩展 `Flyout`）或正在拖拽进度条时，暂停隐藏计时器，关闭后恢复。
- **快捷键**：
  - `F11`：进入 / 退出全屏。
  - `Esc`：全屏态下优先退出全屏（复用现有 `OnEscapeInvoked` 逻辑），不直接收起整个歌词页。
  - `Space`：播放 / 暂停。
- **无先露后跳**：
  - 进出全屏时先在 `SyncFullscreen()` 内一次性切换布局可见性与渲染参数，再做单次淡入过渡，避免先以窗口态双栏露面再跳成全屏居中。
  - 共享封面飞行动画（收起歌词页）仅在非全屏态触发；如果在全屏态直接收起，先同步切回或直接淡出，不依赖隐藏中的 `DetailCover` 位置。

## 实施步骤

1. **Core 层**：
   - `LyricsSettings` 新增 `UseFullscreenStyle`、`FullscreenShowLogo`、`FullscreenKeepChromeVisible`、`FullscreenCenterLyrics`、`FullscreenFontScale` 及范围规范化。
   - 更新 `LyricsSettingsJsonContext` 与 `LyricsSettingsStoreTests`，验证默认值、旧配置兼容与非法倍率裁剪。
2. **ViewModel 与设置页**：
   - `LyricsViewModel` 暴露上述属性并接入持久化与通知。
   - `SettingsViewModel` 与 `SettingsPage.xaml` 在「歌词」分组增加「全屏专用样式」总开关及 4 个子项。
3. **歌词页全屏专用层**：
   - `LyricsPage.xaml` 增加全屏专用顶栏（Logo + 外观/译文/退出）与底栏（左下小封面+信息+喜欢、右下播控+音量+扩展菜单），复用现有命令、Flyout 面板与图标资源。
   - `LyricsPage.xaml.cs` 在 `SyncFullscreen()`、`ApplyPageLayout()`、`SetChromeVisibility()`、`SyncTranslationButtonVisibility()` 与渲染参数组装处接入全屏专用样式逻辑，确保退出全屏与切换开关时完整还原。
   - `AppearancePane` 增加全屏专用样式调整区（或快捷开关 + 倍率滑条）。
4. **构建与验证**：
   - 运行 `dotnet test tests/Bowen.Core.Tests` 与 `dotnet build src/Bowen.WinUI`。
   - 输出前端检查清单供用户验证。
