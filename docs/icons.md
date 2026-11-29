# 图标体系替换方案

**写于 2026-10-04。** 本文是「把全应用的图标换成一套矢量图标」的选型与落地定稿。
写于动手之前 —— 定稿后再改代码。

**先读**：`ui-refresh.md` §0（许可边界）、§18.2（播放模式那四个路径图标的来历）。

---

## 0. 要解决的问题

现在应用里同时跑着**三套**图标：

| 套 | 是什么 | 用在哪 |
| --- | --- | --- |
| Segoe MDL2 Assets | 系统字体的字形，`FontIcon` 渲染 | 全应用约 30 个码位：上一首 / 下一首 / 播放 / 暂停 / 队列 / 收藏 / 分享 / 评论 / 刷新 / 新建 / 删除 / 更多 / 主题 / 全屏 … |
| 路径图标 | 手写 `PathIcon`，24 单位视框 | 播放模式的四个图标（`PlayerBar`、歌词页、托盘菜单） |
| 汉字当图标 | `FontIcon` + `Microsoft YaHei UI` | 歌词页入口（「词」） |

**症状是两个字：对不齐、调不了大小。**

根子在于 MDL2 是**字体字形**而不是图形：每一颗的墨水大小和上下位置都由字体的基线与字身框决定，彼此不同。于是：

- **想对齐**只能逐颗加偏移。现存补丁：`PlayerBar` 的「词」和 `VolumeButton` 的音量各带 `Margin="0,-4,0,0"`（`TrackStatisticButton` 里那两颗也带了），就是为了把墨水从中心线下面拉回来。
- **想同大小**只能逐颗换算补偿。「词」是汉字、占满字身框，MDL2 只占八成，所以得压到 14 号才能对上 MDL2 的 16 号。

这些补偿都是目测出来的数，换字号、换 DPI、换主题都可能重新失衡。

### 0.1 为什么不能用「WinUI 自带的」

WinUI **不提供图标库**。它只有 `SymbolIcon` / `FontIcon` 两条路，背后的字体就是 Segoe MDL2 Assets —— 也就是我们现在这套，换与不换一回事。

微软新的一代图标字体 **Segoe Fluent Icons** 观感确实统一，但它：

- **只在 Windows 11 随系统装**。本机（Windows 10.0.19045）实测字体目录里只有 `segmdl2.ttf`，没有它 —— 在 Win10 上引用会画成方块。
- **字体文件不允许随应用分发**，也不能打包进去。
- WinUI 3 / Windows App SDK 也**没有**把它捆绑进来。

结论：想统一，只能**由应用自己携带图标资源**。

---

## 1. 选型

**采用 Fluent System Icons（MIT）。**

| | |
| --- | --- |
| 仓库 | `github.com/microsoft/fluentui-system-icons` |
| 许可 | MIT —— 与本项目 GPL-3.0 兼容 |
| 形式 | SVG / 路径数据（**不是**字体），可合法打包进应用 |
| 观感 | 就是 Fluent 设计语言本身，和 WinUI 系统控件同一套笔画与圆角 |

三条理由：

1. **已经开了一半的头。** 播放模式那几个路径图标本来就是从这个仓库抄的（MIT，`play-queue.md` §7 有记录）。这次只是把剩下的补齐，不是引一套新东西。
2. **和系统控件同源。** 换成 Lucide / Tabler 那类通用现代风，反而要重新和 WinUI 控件打架。
3. **不依赖操作系统。** 路径数据随应用走，Win10 / Win11 一个样。

**明确排除：**

- **图标字体**（不管是 Segoe Fluent Icons 还是自己打包一套）。字体字形正是本文要逃离的东西，换一套字体只是把 MDL2 的毛病原样重来。
- **照抄参照物 LyciaMusic 的图标资源** —— 它是 AGPL-3.0，见 `ui-refresh.md` §0 的硬约束。

---

## 2. 落地形式

### 2.1 一个路径字典

新建 `Themes/Icons.xaml`，每颗图标一条**路径文本**，**全部画在 24 单位视框里**（与现有播放模式路径一致）：

```xml
<x:String x:Key="IconPlay">M5 5.27368C5 3.56682 ...</x:String>
<x:String x:Key="IconPause">M5.74609 3C4.7796 3 ...</x:String>
```

> ★★ **是字符串，不是 `<Geometry>` —— 这一条是拿「应用打不开」换来的，见 §5。**

取 Fluent 仓库里 **24 尺寸**的那一版（它同时提供 16 / 20 / 24 / 28 / 32 / 48 的独立几何，
小尺寸是重新画过的）。先一律用 24 版靠 Viewbox 缩放；某颗在 16 附近显细时，再单独换用它的 20 版。

### 2.2 一个展示控件

新建 `Controls/Icon.xaml(.cs)` 与 `Controls/IconGeometry.cs`，两个属性就够：

```xml
<controls:Icon Data="{StaticResource IconNext}" Size="28" />
```

- `Data`（**string**，路径文本）：`IconGeometry.From` 把它转成**属于这颗图标的** `Geometry`。
- `Size`（double）：套一层 `Viewbox`。

**为什么是字符串而不是 `Geometry`**：资源字典里的 `Geometry` 赋不进 Geometry 属性，
连内置的 `PathIcon.Data` 都会在启动时抛异常。详见 §5 —— 这是本方案唯一一处反直觉的地方，
代价是一次「双击打不开」。

只有**需要由代码切图标**的地方（歌词页全屏两态）才在 code-behind 里查一次资源，
见 `LyricsPage.ResourceIcon`。

**为什么必须有这个控件**：`PathIcon` 不按 `Width`/`Height` 缩放，只按几何的原始尺寸出图
（`ui-refresh.md` §18.2 记录过这个坑，皇冠会被裁掉一半）。所以每处用点都得外套一层
`Viewbox` —— 三十来个用点各写一遍太啰嗦，收进控件里只写一次。

### 2.2.1 控件内部：固定 24×24 SVG 坐标

```text
Viewbox(Size) → Canvas(24×24) → Path(Stretch=None)
```

`PathIcon` 的内部尺寸与包围盒行为曾造成边缘缺损。当前直接保留完整 SVG 坐标，用 `Viewbox` 缩放。
`Icon` 在前景色、实际主题和加载状态变化后将当前有效 `Foreground` 同步到 `Path.Fill`，
并监听最近的 `ContentPresenter` 或控件前景变化。按钮模板中的 `ContentPresenter.Foreground` 负责继承按钮状态色。
不能只依赖继承前景的 `Binding`：WinUI 在主题和禁用态切换时可能保留旧画刷。SVG 的 nonzero 填充规则使用路径前缀 `F1`。

### 2.3 尺寸按角色，一个数决定

不再有「同样是 20 号，字形看起来不一样大」这件事 —— 路径的墨水范围是常量。按角色取：

| 角色 | 尺寸 |
| --- | --- |
| 传输区上一首 / 下一首 | 28 |
| 播放 / 暂停 | 24 |
| 队列 | 22 |
| 列表工具栏、面板标题 | 14 ~ 16 |
| 右区图标按钮、播放条常规 | 16 ~ 20 |

### 2.4 C# 里的动态字形

有 7 处在代码里返回字形字符串或需要在两态间切。别让 ViewModel 去持有 `Geometry`，按情况分两种：

| 情况 | 做法 | 例子 |
| --- | --- | --- |
| 两态、View 能判断 | ViewModel 出一个 `bool`，XAML 里叠两颗 `Icon` 靠 `Visibility` 切 | 音量（`PlayerViewModel.IsMuted`）、播放/暂停 |
| 两态、状态不在 ViewModel | code-behind 查一次资源给 `Icon.Data` | 歌词页全屏（`LyricsPage.ResourceIcon`） |

要改的 7 处：`PlayerViewModel.VolumeGlyph`、`PlayPauseGlyph`、`Formats.CollectGlyph`、
`Formats.FollowGlyph`、`BangListViewModel.IconGlyph`、`ThemeViewModel.CurrentGlyph`、
`LyricsPage.FullscreenIcon`。

---

## 3. 替换清单

按现在的码位列全（30 个）。Fluent 的图标名以官方仓库为准，落地时逐个核对。

| 现在 | 是什么 | 用在哪 | → Fluent |
| --- | --- | --- | --- |
| `E768` / `E769` | 播放 / 暂停 | 播放条、歌词页、专辑页、歌单页、搜索页、曲目行 | `play` / `pause` |
| `E892` / `E893` | 上一首 / 下一首 | 两页传输区；「下一首播放」菜单项 | `previous` / `next` |
| `E142` | 队列 | 播放条；「加入队列」菜单项 | `text_bullet_list_ltr` |
| `E72D` | 分享 | 播放条、歌词页、专辑页、歌手页 | `share` |
| `EB51` / `EB52` | 收藏 空心 / 实心 | 播放条、歌词页、工具栏、菜单 | `heart` / `heart_filled` |
| `E90A` | 评论 | 歌词页 | `comment` |
| `词` | 歌词页入口 | 播放条 | `music_note_2`（或 `lyrics` 类字形） |
| `E740` / `E73F` | 全屏 / 退出全屏 | 歌词页 | `full_screen_maximize` / `full_screen_minimize` |
| `E70D` / `E76C` | 展开 / 收起 | 榜单页、播放队列 | `chevron_down` / `chevron_right` |
| `E711` | 关闭 / 清除 | 评论图片、播放队列、评论面板、工具栏 | `dismiss` |
| `E710` | 新建 | 侧栏、工具栏 | `add` |
| `E712` | 更多 | 曲目行、歌单页 | `more_horizontal` |
| `E72C` | 刷新 | 侧栏、工具栏、主窗口 | `arrow_clockwise` |
| `E74D` | 删除 | 工具栏、歌单页 | `delete` |
| `E72B` | 返回 | 主窗口标题栏、评论面板 | `arrow_left` |
| `E72E` | 移除 | 侧栏歌单、歌单列表 | `subtract` |
| `E8FD` | 专辑 | 工具栏、菜单「查看专辑」 | `album` |
| `E77B` | 歌手 | 菜单「查看歌手」 | `person` |
| `E706` / `E708` | 浅色 / 深色主题 | 标题栏 | `weather_sunny` / `weather_moon` |
| `E770` | 跟随系统主题 | 标题栏 | `desktop` |
| `E74F` / `E767` | 静音 / 音量 | 播放条、歌词页 | `speaker_mute` / `speaker_2` |
| `E738` | 放大 | 评论图片查看 | `zoom_in` |
| `E8CD` | 评论空态 | 评论面板 | `chat` |
| `E762` | 排序 | 曲目工具栏 | `arrow_sort` |
| `E70F` | 编辑 | 歌单页 | `edit` |
| `E76B` | 上一页 | 首页横滑 | `chevron_left` |
| `播放模式 ×3` | 顺序 / 列表循环 / 随机 | 播放条 | 已经是 Fluent 路径，迁进新字典即可 |
| —— | 新增（没有 MDL2 前身） | 行内 MV 角标、菜单「播放 MV」、播放条 | `video` |

---

## 4. 实施顺序

每步一个提交，可独立验收。

| 步 | 内容 | 状态 |
| --- | --- | --- |
| 1 | 基建：`Themes/Icons.xaml` + `Controls/Icon` + `IconGeometry`；现有三颗播放模式路径迁入 | ✅ |
| 2 | 播放条 + 歌词页（补丁最密的地方，那两条 `Margin` 补偿删掉） | ✅ |
| 3 | 曲目列表 + 工具栏 + 评论面板 | ✅ |
| 4 | 侧栏 + 标题栏 + 其余页面 + 动态字形（收藏/关注/主题/展开箭头/曲目菜单） | ✅ |

**完成后全项目状态**：`Themes/Icons.xaml` 42 条路径；XAML 里 `FontIcon` 0 处；
C# 里码位字符串 0 处；构建 0 错误 0 警告；1062 项离线测试通过。
图标几何转换有一条启动自检记录（成功 30 / 失败 0），验证后已撤掉。

### 4.1 动态字形怎么接

有 6 处图标由 ViewModel 按状态选，XAML 里写不出 `{StaticResource}`。做法是
**ViewModel 只给出资源键**（如 `IconHeart`），XAML 用 `Formats.IconPaths(key)` 换成路径文本
（见 §5 里为什么不能函数套函数）。

| 位置 | ViewModel 侧 | XAML 侧 |
| --- | --- | --- |
| 收藏两态（专辑 / 歌单） | — | `Formats.CollectIcon(bool?)` |
| 关注两态 | — | `Formats.FollowIcon(bool?)` |
| 主题三态 | `ThemeViewModel.CurrentIcon` | `Formats.IconPaths(...)` |
| 榜单展开箭头 | `BangListViewModel.IconKey` | 同上 |
| 曲目「更多」菜单 | `TrackMenuEntry.IconKey` | 同上 |

---

## 5. 风险与边界

- **许可**：Fluent System Icons 是 MIT。要在 `NOTICE` 或 `README` 里记一笔（项目已有 VipBadge 与
  播放模式路径两处先例）。**不许**从参照物、APK 或任何闭源客户端里取图标。
- **笔画粗细**：Fluent 的 24 版缩到 14 会偏细。清单里 14 号那几个（工具栏、面板标题）先按 24 版缩放看，
  显细就换该图标自己的 20 版几何。
- ★★ **`Geometry` 不能当资源用 `{StaticResource}` 赋给 Geometry 属性**（实施时踩到，付出一次
  「双击打不开」的代价）。资源字典里写 `<Geometry x:Key="IconHeart">M ...</Geometry>`，
  用点写 `Data="{StaticResource IconHeart}"` —— 编译期 **0 错误**，启动时**必崩**：

  ```
  XamlParseException: Failed to assign to property 'Bowen.WinUI.Controls.TrackStatisticButton.Data'
  Failed to assign to property 'Microsoft.UI.Xaml.Controls.PathIcon.Data'   ← 连内置控件也一样
  ```

  定位过程：先把失败点从自定义控件换成内置 `PathIcon`，两边都炸 —— 于是排除了自定义控件与
  自定义枚举，锁定到「Geometry 来自资源字典」这一件事。**这属于运行期**（解析 XBF）**才暴露的问题，
  构建通过完全不能作为「能跑」的证据。**

  **解法**：字典里存路径**文本**（`<x:String>`），控件内部逐个转成各自的 `Geometry` 实例
  （`Controls/IconGeometry.From`）。文本到 Geometry 走的是 XAML 自己的类型转换器，
  与 `<Geometry>M ...</Geometry>` 是同一套解析。
- **XAML 编译器会拿上一次的元数据**（实施时踩到的第二坑）：改完 `Icon.Data` 的类型后直接构建，
  生成的 `*.g.cs` 还在按旧类型转换，报一堆 `CS1503 无法从 string 转换为 Geometry`，
  夹杂 `WMC9999 未将对象引用设置到对象的实例`。**清掉 `obj/` 重建**才恢复
  （清 `obj` 会连 `project.assets.json` 一起删掉，要重新还原一次包）。
- ★ **`x:Bind` 的函数绑定不支持函数套函数**（实施时踩到）。
  `Data="{x:Bind Formats.IconPaths(Formats.CollectIconKey(x))}"` 生成的是缺参数的代码，
  编译期报一堆 `CS0103: 名称 p0 不存在` / `obj 不存在`，报错指在 `*.g.cs` 里，看不出是哪儿。
  **两级要合成一个函数**（`Formats.CollectIcon(bool?)` 内部自己去查资源）。
- **`MenuFlyoutItem.Icon` 只接受 `IconElement`**：我们的 `Controls/Icon` 是 `UserControl`，塞不进去。
  这类位置（歌单的「编辑 / 删除」两项）沿用 `PathIcon` —— 实测 **`PathIcon.Data="{StaticResource IconX}`
  吃字符串资源是可以的**，XAML 解析器会做那一次转换。（P.S. `PathIcon` 不会按 `Width/Height` 缩放，
  所以它只用在菜单里这种固定尺寸的场合。）
- **`Geometry` 来自资源不行，但 `PathIcon.Data="M ..."` 这种字面量一直是可以的** ——
  这是两者的分界：字面量走类型转换器，资源引用走的是另一条路。
- ★★ **码位要按 MDL2 的官方名字对，不能靠旁边的文字猜**（实施时踩到）。
  私密歌单角标那个 `E72E`，我看旁边的「私密」二字就认成了「移除」，映射到 Fluent 的减号 ——
  实际 `E72E` 就是 **Lock**。症状是锁变成一个减号，而且因为「移除」这个语义听起来合理，
  一路没被怀疑。**不确定的码位去查 MDL2 的图标表**，别推断。
- 使用 `Path` 时必须同步 `Fill` 到宿主当前有效的 `Foreground`，不能依赖隐式颜色继承。
  当前实现见 §2.2.1；仅有 `Binding` 也不能保证继承前景的主题更新及时到达。

- ★★ **批量替换 `FontIcon` 时必须带上原来的全部属性**（实施时踩到，代价是三个可见缺陷）。
  第一版脚本按 `<FontIcon …/>` 重建元素时**只保留字号与字形**，把
  `Visibility` / `Foreground` / `HorizontalAlignment` / `VerticalAlignment` 全丢了 ——
  编译期毫无征兆，症状是：
  - 曲目行的播放键**不再随悬停显隐**，序号也不消失（两态叠在一起）
  - 评论空态、侧栏移除键的**颜色**变成默认前景色

  事后用「逐颗比对改前改后的属性」做了一次审计，6 个文件共找回 **19 个属性**。
  **教训：凡是脚本重建 XAML 元素，写完必须拿改前改后逐元素 diff 一遍属性。**
- **路径文本的写法**：值里不能出现 `<` `>` `&` `"`，Fluent 的路径只含 `M L C A Z` 与数字、逗号、空格，
  安全。写成 `<PathGeometry Figures="M ..."/>` 则编译不过 —— `PathFigureCollection` 没有路径简写的
  类型转换器，报 `WMC0055`。
- **路径方向**：SVG 的隐式分隔必须规范化成 XAML 认的写法，这个坑 `play-queue.md` §7 已经踩过一次。
- **高对比度**：路径图标一律走 `Foreground` 继承，不额外写死颜色，高对比度下自动跟系统配色。
- **本次不动布局**：只换图标来源，各按钮的尺寸、间距、位置保持不变。有任何观感调整另开一轮。

---

## 6. 验证

```powershell
dotnet build src/Bowen.WinUI/Bowen.WinUI.csproj --no-restore --verbosity minimal
dotnet test --project tests/Bowen.Core.Tests/Bowen.Core.Tests.csproj --no-restore --verbosity minimal
```

**已完成**：构建 0 错误 0 警告；1062 项离线测试通过。

**转换这一步怎么验的**：图标画不画得出来，构建通过说明不了 —— `IconGeometry` 失败时是把那颗
图标留空、**不抛异常**。所以做了一次**启动自检**：在 `IconGeometry` 里数成功 / 失败次数，
`App.OnLaunched` 里写一行日志，实跑读到「成功 30 失败 0」，确认后自检代码已撤掉。
`PathIcon` 那条路（歌单菜单的两颗）单独插了一个隐藏 `PathIcon` 到播放条里跑了一次，确认不炸。

> **不要试图自己看效果。** 这里试过三条路，全都不通或代价过高：
> `CopyFromScreen` 拿回来整屏全白（WinUI 走 DirectComposition，屏幕拷贝看不到）；
> `PrintWindow` + `PW_RENDERFULLCONTENT` 没验成；
> `RenderTargetBitmap` 在进程内渲染，对不在可视树里的元素直接抛「参数越界」。
> 而**逐处手动对属性**（脚本比对改前改后）也只能查出属性丢失，查不出颜色反了、
> 大小不对这类渲染结果 —— 这两次都是用户先看出来的。
> 结论：**尺寸与观感的验收交给用户**（也是 `CLAUDE.md` 里定的），
> 助手这一侧的检查只做「属性齐全 + 能编译 + 能启动」。改之前先把这一步说清楚。

界面部分逐页过一遍（自动检查覆盖不到）：

| 页 | 看什么 |
| --- | --- |
| 播放条 | 传输区图标同高同重心；「词」和音量不再需要 `Margin` 补偿就和音质标签对齐 |
| 歌词页 | 传输区、评论、音量、顶部 ↓ / ⛶ |
| 曲目列表 | 行内播放键、悬停「更多」、工具栏 |
| 评论面板 | 关闭、发送、点赞、空态 |
| 侧栏 / 标题栏 | 新建、刷新、删除、返回、主题三态 |
| 深浅两个主题 + 高对比度 | 图标颜色跟随，不出现黑色底上的黑图标 |


## 2026-10-05 桌面歌词图标验收

桌面歌词使用同一套 Fluent System Icons 路径，新增字号、调色板、行距、左对齐、开锁和鼠标光标两态。
新增 SVG 路径保留完整 24×24 坐标并以 `F1` 指明 nonzero 填充；公共 `Icon` 改用固定 `Canvas` 内的 `Path`，
`Fill` 显式同步控件的当前 `Foreground`。桌面歌词按钮模板同时传递 `ContentPresenter.Foreground`，
避免缺边及选中颜色丢失。用户已确认本轮效果，界面记录见 [`desktop-lyrics.md`](desktop-lyrics.md)。


## 2026-10-05 主题切换前景刷新

复现时 `Button.Foreground` 与 `Icon.Foreground` 已变为新主题颜色，但 `Path.Fill` 仍引用旧画刷；
表现为浅转深仍显示黑色图标、深转浅仍显示白色图标，鼠标触发按钮状态变化后才更新。
禁用按钮也存在模板前景传播延迟，不能只检查正常状态。

公共 `Icon` 监听自身的前景、实际主题和加载事件，同时监听最近的模板前景来源；
即时同步填充，并在当前主题传播结束后合并补一次同步。卸载时退订外部来源，重新加载后重新连接。
显式设置的前景、强调色与禁用状态仍以有效 `Foreground` 为准，不按主题硬编码黑白。

播放条桌面歌词开关的激活前景和背景改为 XAML VisualState 中的 `ThemeResource`；
不再通过 `Application.Resources` 取一次画刷后永久设置。解除激活时由状态恢复主题样式。

验证使用忽略目录中的独立 WinUI 窗口，不操作正式窗口和鼠标，不修改主题偏好；
记录实际按钮前景、图标前景与 Path 填充，连续 20 次双向主题切换，并覆盖禁用／启用、悬停／按下、
显式画刷替换和重新加载，共 **232 项颜色检查通过**，无需鼠标触发刷新。
真实播放条的选中态在浅色显示 `#007A57`、深色显示 `#00F3B0`；解除选中后恢复对应的默认前景。
完整离线回归 **1143 项通过**。验证报告保存在本地 `artifacts/theme-switch-review/states-and-reload.txt`，
该目录不纳入产品源码，实际窗口的视觉观感由用户继续检查。


## 2026-10-05 小窗图标

小窗新增两颗，同样来自 Fluent System Icons 官方仓库（MIT），保留完整 24×24 坐标并以 `F1` 指明 nonzero 填充：

| 资源键 | Fluent 图标 | 用在哪 |
| --- | --- | --- |
| `IconMiniPlayer` | `picture_in_picture_enter_24_regular` | 标题栏那颗「小窗」开关 |
| `IconWindow` | `window_24_regular`（圆角方框轮廓） | 小窗上的 ▢「回到主界面」 |

**新增图标只改 `Themes/Icons.xaml` 一处**，`Controls/IconGeometry.cs` 不用动 ——
它的 `Paths(key)` 是拿资源键去 `Application.Current.Resources` 里查的，没有自己的字典。

标题栏那颗开关的激活态走**元素级 VisualState**，不在这里直接设画刷（理由见上一节）。
一处与播放条不同的写法：`VisualStateManager.GoToState` 的第一个参数必须是 `Control`，
而 `MainWindow` 是 `Window`，所以那组状态挂在 `Button` 自己身上，而不是像 `PlayerBar` 那样挂在
`UserControl` 根上。

实现与验收见 [`mini-player.md`](mini-player.md)。


## 2026-10-06 视图切换图标

「行列表 ⇄ 封面卡片」这个开关的切换按钮新增两颗，同样来自 Fluent System Icons
官方仓库（MIT），保留完整 24×24 坐标并以 `F1` 指明 nonzero 填充。按钮出现在**搜索结果**的歌单 /
专辑 / 歌手三个页签，以及**收藏的专辑 / 收藏的歌单**两页（共用一个开关，见
[`search.md`](search.md) §「行列表 / 封面卡片」这一个开关）：

| 资源键 | Fluent 图标 | 用在哪 |
| --- | --- | --- |
| `IconViewGrid` | `grid_24_regular`（2×2 圆角方块） | **当前是列表视图**时显示的那颗 |
| `IconViewList` | `list_24_regular`（三条横杠） | **当前是网格视图**时显示的那颗 |

**画的是「点了会变成什么」，不是当前态。** 单颗按钮没有选中态可看，画当前态的话，用户在网格里
看到的还是网格图标，会以为点它没反应。文案同理，Tooltip 与无障碍名称共用 `Formats.ViewToggleLabel` 一份。

> ★ `IconViewList` 与 `IconTextAlignLeft`（歌词页的排版设置）几何几乎重合 —— 同一个 Fluent 字形，
> 只差中间那条横线的位置。之所以还是各存一份，与 `IconNote` / `IconLyrics` 那对同一个理由：
> 前者属于歌词页，将来谁把那个设置换掉，不该顺手把搜索结果这颗也改掉。

同样**只改 `Themes/Icons.xaml` 一处**，`Controls/IconGeometry.cs` 不用动 ——
它的 `Paths(key)` 是拿资源键去 `Application.Current.Resources` 里查的，没有自己的字典。

用点与取舍见 [`search.md`](search.md) § 结果工具栏与视图切换。


## 2026-10-14 网络分类

设置页新增「网络」分类（更新通道的代理，见 [`proxy.md`](proxy.md)），配一颗图标：

| 资源键 | Fluent 图标 | 用在哪 |
| --- | --- | --- |
| `IconGlobe` | `globe_24_regular`（带经纬线的地球） | 设置页分类栏的「网络」那一项 |

**为什么不用现成的 `IconInfo`**：它是「关于」那一页的图标，两层都是实心圆加一个 i，
放在同一列里会因为外形接近被认成同一类。地球的经纬线在 16px 下也还分得出来。

同样**只改 `Themes/Icons.xaml` 一处**。取图标的方式与上两节一致：从
`github.com/microsoft/fluentui-system-icons`（MIT）取 `globe_24_regular` 的 SVG，
路径数据原样搬过来、前面加 `F1` 指明 nonzero 填充。


## 2026-11-29 桌面歌词矢量「词」与音质细框徽标

- **`IconLyrics` 改为矢量等线「词」字**：早期用音符（`music_note_2_24_regular`）作为桌面歌词图标，
  语义不够直观。现改为在 24×24 视框内手绘 1.5px 圆角等线「词」字路径（`F1` nonzero 填充），
  与周围 Fluent 24 regular 图标笔画粗细、居中对齐一致，不再依赖系统字体。
  同步生效于播放条桌面歌词按钮、托盘控制面板、托盘右键菜单和设置页「歌词」分类。
- **MV 页「听歌」按钮改用 `IconNote`**：原 `MvPage.xaml` 借用了 `IconLyrics`，现改回音符图标，避免语义错位。
- **音质 / 画质徽标改为轻量细框形态**：`AudioQualityChip` 与 `MvQualityChip` 由实心方块改为
  透明底 + 1.25px 档位色描边 + 同色加粗字（高约 17px、字号 9.5），并在 `Themes/Quality.xaml`
  中按 `Light` / `Dark` / `HighContrast` 分别配置前景与描边色；`PlayerBar` 和 `LyricsPage` 的
  `QualityButton` 取消 `36×36` 拉伸，改为与相邻圆钮一致的 `32` 高居中容器。

