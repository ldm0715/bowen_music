# 听歌识曲

2026-11-28。协议结论来自安卓 5.9.8 / 5.2.5 arm64 静态反汇编与 `classes5.dex` 原生录音插件核对，
并于同日用桌面请求头 + 匿名态完成实网验证。

## 0. 目标与范围

官方 PC 客户端没有听歌识曲功能，手机端有。本项目以**零新增依赖、零体积增加**的方式在桌面端实现听歌识曲，
覆盖三种输入方式：

1. **系统音频（内录）**（默认）：直接采集 Windows 当前默认音频输出设备的混音（`WasapiLoopbackCapture`），浏览器看视频、打游戏时戴着耳机也能识曲，无需麦克风与系统录音权限。
2. **麦克风**：采集默认麦克风（`WasapiCapture`），支持外放识曲，并提供一个轻量的**「哼唱模式」开关**（仅切请求体 `type` 字段）。
3. **音频文件**：选择或拖放本地音频 / 视频文件（`MediaFoundationReader` 解码），自动跳过冗长前奏抽样识别。

---

## 1. 协议（已实测）

### 1.1 接口与鉴权

```http
POST https://bd-api.kuwo.cn/api/service/music_match/v2/discern?uid=...&token=...&timestamp=...&sign=...
Content-Type: application/json
```

- **请求头**：沿用本项目现有桌面头（`plat=win`、`channel=W1`、`ver=1.1.7`、`svrver=13`），无需移动端头或移动端签名。
- **匿名态**：实测 `uid=-1`、`token=""` 可直接命中并返回完整曲目信息；已登录态下随传输层自动带当前账号 `uid`/`token`。
- **与 `service/music_match/match` 的区分**：后者是手机端本地音乐元信息匹配（`LocalMusicMatcher`），不是听歌识曲。

### 1.2 请求体

```json
{
  "type": "0",
  "libFlag": "1",
  "format": "pcm",
  "os": "1",
  "trait": "<Base64(原始无头 PCM 字节)>"
}
```

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `type` | `string` | `"0"` = 原声听歌识曲（系统内录 / 麦克风原声 / 音频文件）；`"1"` = 哼唱识曲（仅麦克风模式下开启哼唱开关时使用） |
| `libFlag` | `string` | 固定 `"1"` |
| `format` | `string` | 固定 `"pcm"` |
| `os` | `string` | 固定 `"1"` |
| `trait` | `string` | 原始无头 PCM 字节的 Base64 编码 |

> 证据：`reverse/android-5.9.8-arm64/blutter/asm/allin/discovery/musci_recognize/qq_listen_post_process.dart` → `QQListenPostProcess::syncProcess`；`RecognizeMode` 枚举（`outside=0` → `"0"`、`humming=1` → `"1"`、`inside=2` → `"0"`）。

### 1.3 音频格式要求（关键）

| 参数 | 值 | 说明 |
| --- | --- | --- |
| 采样率 | **`8000 Hz`** | 必须为 8kHz。反汇编里的 `0x3e80` 是 Dart Smi 编码（右移 1 位 = `8000`）；实测传 16kHz 返回空列表 |
| 声道数 | **`1`（Mono）** | 单声道 |
| 样本格式 | **`16-bit signed PCM, little-endian`（`s16le`）** | 每秒 `16,000` 字节 |
| 容器头 | **无头裸 PCM** | 不含 44 字节 WAV 头 |

### 1.4 响应

```json
{
  "code": 200,
  "msg": "success",
  "data": {
    "musicList": [
      { /* 标准 TrackDto，封面/歌手/音质/payInfo/MV/歌词标志齐全 */ }
    ]
  }
}
```

- **命中**：`code == 200` 且 `data.musicList` 非空。元素直接复用现有 `TrackDto` → `Track` 映射，不需要二次调 `service/music/info`。响应无置信度或偏移时间字段。
- **未命中**：HTTP 200、`code == 200`、`data.musicList` 为空数组 `[]`（3 秒静音实测确认）。

---

## 2. 音频采集、解码与抽样策略

全部依赖项目已引入的 `NAudio.Wasapi`（自带 `NAudio.Core`），**不新增任何 NuGet 包或外部二进制**。

### 2.1 实时采集（系统内录 / 麦克风）

- **采集器**：
  - 系统音频内录：`WasapiLoopbackCapture`（默认音频输出设备）。
  - 麦克风：`WasapiCapture`（默认音频输入设备）。
- **重采样管线**：
  - 将采集到的 float / PCM 帧混成单声道（多声道算术平均），使用 `NAudio.Dsp` / `WdlResamplingSampleProvider` 实时重采样至 **`8000 Hz`**，再量化限幅为 `short`（`s16le`）追加到内存缓冲（上限 15 秒 = `240,000` 字节）。
  - 同时按帧计算归一化 RMS 音量（`0.0..1.0`），供 UI 做实时律动反馈（不落盘、不写临时文件）。
- **静音检测提示**：
  - 采集开始后若连续超过 3 秒 RMS 接近 0（系统内录时当前无软件在出声，或麦克风静音），在状态文字提示「未检测到声音，请确认音频正在播放 / 检查麦克风」，但仍按轮询节奏继续等待（避免误中断）。
- **轮询策略**（对齐官方 `tryDur = [3, 3, 3, 3, 3]`）：
  - 每 **3 秒**取当前累计的裸 PCM（3s → 6s → 9s → 12s → 15s）发一次 `discern` 请求，串行不重叠（前一次请求未返时跳过或等待，防止请求堆积）。
  - 任一次返回非空 `musicList` 立即停止采集并展示结果；累计满 15 秒（5 次尝试）仍为空，停止采集并进入「未匹配到结果」态，提供一键重试。
  - 若期间发生网络错误或采集设备中断，立即停止采集并展示可读错误。
- **与当前播放器的协调**：
  - 启动**系统音频内录**或**麦克风**识曲时，若本应用正在播放音乐，先自动暂停当前播放（避免把波纹自己放的歌录进去，与手机端行为一致）。
  - 音频文件识曲不强制暂停播放。
- **系统音频无声音的 WASAPI 细节**：
  - Windows `WasapiLoopbackCapture` 在系统完全静音时不会触发 `DataAvailable` 回调，录音计时应由独立 `DispatcherTimer` / `Stopwatch` 驱动，而不是按收到的字节数推进；若某轮到达 3 秒但累计有效 PCM 字节为 0，直接跳过本次网络请求（避免白发全空包），给出「未检测到系统声音」提示。

### 2.2 本地声音文件输入

- **解码**：使用 `NAudio.Wave.MediaFoundationReader` 读取本地文件（Windows 原生覆盖 `.mp3` / `.flac` / `.wav` / `.m4a` / `.aac` / `.wma` / `.mp4` / `.mkv` 等常见音视频格式），配合 `WdlResamplingSampleProvider` 转成 `8000 Hz / Mono / s16le` 裸 PCM。
- **多点抽样策略**（避免长前奏或片头静音导致误判，并控制单次包体在 ~128 KB）：
  - 文件总时长 **≤ 15 秒**：整段解码后直接发送 1 次（至少保留 1 秒以上有效音频）。
  - 文件总时长 **> 15 秒**：按优先级依次抽样 **8 秒**片段（单次 `128,000` 字节 PCM，Base64 约 171 KB），最多尝试 3 次，任一次命中即停：
    1. **40% 位置起 8 秒**（大多数歌曲的主歌 / 副歌段）；
    2. **65% 位置起 8 秒**（第二段副歌 / 高潮）；
    3. **20% 位置起 8 秒**（前奏较短或较短曲目的主歌）。
  - 若抽到的某段 RMS 低于静音阈值，自动向后顺延偏移或跳过到下一候选点；全静音则直接提示「文件中未检测到有效音频」，不发无效请求。
- **不支持的格式**：如 `.ogg` / `.ape` 等 Media Foundation 无内置解码器的文件，捕获异常并给出清晰提示「暂不支持该音频格式（支持 MP3 / FLAC / WAV / M4A / AAC / WMA / MP4）」。

---

## 3. 界面与交互设计

### 3.1 入口

- **位置**：`MainWindow` 顶部标题栏 `SearchBarHost` 内，**`SearchBox` 右侧**新增一颗 32×32 图标按钮（与左侧 `BackButton` 同尺寸、同底色、同悬停态），图标使用听歌识曲/声波样式，Tooltip 为「听歌识曲」。
- **行为**：点击后通过 `INavigationService.Navigate<MusicRecognizePage>()` 压栈进入独立识曲页；已在识曲页时再次点击不重复压栈。点顶部返回按钮返回原页面。
- **离开页面自动清理**：`MusicRecognizePage` 实现 `INavigationAware`，`OnNavigatedFrom()` 时若正在录音或请求，立即停止采集并取消进行中的识曲任务（避免切走后麦克风/内录一直占用）。

### 3.2 页面结构（`MusicRecognizePage`）

独立页面，沿用 `SearchPage` / `AudioMemoryPage` 的页头与内容区留白规范，分上下两区：

1. **顶部识别区（卡片容器）**
   - **输入源切换**：三段分段选择（`系统音频` / `麦克风` / `本地文件`），默认选中 `系统音频`。
     - 选中 `麦克风` 时，下方（或同行右侧）显示一个轻量的 **`ToggleSwitch` / `CheckBox`：「哼唱模式」**（默认关闭；开启时提示「请尽量清晰地哼出主旋律」）。
     - 选中 `系统音频` 时，提示「直接识别电脑正在播放的视频、网页或游戏声音」。
     - 选中 `本地文件` 时，显示可点击、可**拖拽文件进入**的投放区（「选择或拖入音频/视频文件」），支持常见格式过滤器。
   - **主操作按钮 + 动效状态区**：
     - 实时模式（系统音频 / 麦克风）：中央圆形主按钮（空闲「开始识曲」、识别中显示计时 `识别中 6s / 15s` + 实时音量脉冲环 + 点击「停止识别」）。
     - 文件模式：选定/拖入文件后立即开始解码并识别，显示文件名与当前进度（「正在解码…」/「正在识别第 1/3 段…」），允许中途取消。
   - **权限 / 设备异常反馈**：
     - 麦克风被系统隐私拒绝或无设备时，显示可读错误并提供「打开系统麦克风设置」链接（`ms-settings:privacy-microphone`）。

2. **结果与识别历史区**
   - **本次识别结果**：
     - 命中 1 首：突出展示单曲卡片（封面、歌名、歌手/专辑链接、立即播放、下一首播放、收藏红心、更多菜单）。
     - 命中多首：展示候选曲目列表（复用现有曲目行能力，支持播放、收藏、更多操作）。
     - 未命中：给出简明提示与「重新识别」按钮（文件模式则提示可换文件重试）。
   - **识别历史**：
     - 展示本地保存的最近识别记录（最多 200 条，按时间倒序、同曲去重提顶，与手机端一致），支持点击播放、删除单条、清空历史。

### 3.3 本地历史存储作用域

- 归属**账号级目录** `%LOCALAPPDATA%\Bowen\accounts\<uid|anonymous>\recognize-history.json`（与 `history.json`、`search-history.json` 同级，换号隔离，见 `docs/multi-account.md`）。
- 仅本地存储，不涉及任何服务端写入接口。
- 复用 `Track` 的持久化精简快照或独立 DTO，通过源生成 `JsonSerializerContext` 读写（满足 `Bowen.Core` 的 `IsAotCompatible=true`）。

---

## 4. 模块分层与改动清单

### 4.1 `Bowen.Core`（零 UI、零 Windows 依赖，可单测）

| 文件 | 职责 |
| --- | --- |
| `Api/Endpoints.cs` | 新增 `MusicRecognize = "service/music_match/v2/discern"` |
| `Api/Dto/Requests/MusicRecognizeBody.cs` | `MusicRecognizeBody`（`type`, `libFlag`, `format`, `os`, `trait`），注册进 `BodianJsonContext` |
| `Api/Dto/MusicRecognizePayload.cs` | `MusicRecognizePayload`（`musicList: TrackDto[]?`），注册进 `BodianJsonContext` |
| `Api/IBodianApi.cs` / `Api/BodianApi.cs` | 新增 `RecognizeMusicAsync(ReadOnlyMemory<byte> pcm8kMono16Bit, MusicRecognizeMode mode, CancellationToken ct)` |
| `Models/MusicRecognizeMode.cs` | `Standard`（`"0"`）/ `Humming`（`"1"`） |
| `Audio/PcmAudioConverter.cs` | 纯托管算法：多声道 float/short 混单声道、线性/滤波重采样或限幅量化为 8kHz s16le、RMS 音量计算、文件多点抽样偏移计划（`BuildSampleWindows(duration)`）——全部纯数学逻辑，方便单测覆盖 |
| `Services/Abstractions/IRecognizeHistoryStore.cs` + `Services/Implementations/JsonRecognizeHistoryStore.cs` + `RecognizeHistoryJsonContext.cs` | 识别历史读写（最多 200 条、去重提顶、按账号目录隔离） |
| `Services/AppPaths.cs` | 新增 `RecognizeHistoryFileName = "recognize-history.json"` |

### 4.2 `Bowen.WinUI`（Windows 采集、解码与页面）

| 文件 | 职责 |
| --- | --- |
| `Recognition/IAudioCaptureSession.cs` + `WasapiRecognizeCapture.cs` | 封装 `WasapiLoopbackCapture`（系统内录）与 `WasapiCapture`（麦克风），通过 `WdlResamplingSampleProvider` 输出 8kHz Mono s16le 字节块与实时音量电平；资源在单线程安全释放（参考 `AudioSpectrumSource`） |
| `Recognition/AudioFileDecoder.cs` | 使用 `MediaFoundationReader` + `WdlResamplingSampleProvider` 按时间窗口抽取 8kHz Mono s16le PCM，并按 RMS 跳过静音窗口 |
| `ViewModels/MusicRecognizeViewModel.cs` | 状态机（空闲 / 采集中 / 解码识别中 / 已命中 / 未命中 / 失败）、3 秒轮询调度、模式切换、哼唱开关、自动暂停播放、结果操作与识别历史绑定 |
| `Views/MusicRecognizePage.xaml(.cs)` | 独立识曲页（三模式切换、拖放文件支持、音量脉冲动效、结果展示、识别历史列表），实现 `INavigationAware` |
| `MainWindow.xaml(.cs)` | 搜索框右侧增加「听歌识曲」图标按钮并接入导航 |
| `Themes/Icons.xaml` | 补充识曲图标矢量路径（Fluent System Icons） |
| `App.xaml.cs` | DI 注册 `IRecognizeHistoryStore`、`AudioFileDecoder`、`MusicRecognizeViewModel`、`MusicRecognizePage` |

---

## 5. 测试与验收

### 5.1 自动化单测（`Bowen.Core.Tests`）

- `MusicRecognizeBody` 序列化断言：字段名与固定常量（`libFlag="1"`, `format="pcm"`, `os="1"`）及 `type` 映射（`"0"` / `"1"`）。
- `MusicRecognizePayload` 反序列化断言：使用脱敏后的实测 JSON（命中与空数组两种样本）验证完整 `Track` 映射。
- `BodianApi.RecognizeMusicAsync` 传输层断言：验证路径、POST 方法、签名启用、空 PCM 边界保护。
- `PcmAudioConverter` / 抽样窗口计划单测：≤15s 整段、>15s 三段偏移（40% / 65% / 20%）、静音 RMS 检测、混音与量化限幅。
- `JsonRecognizeHistoryStore` 单测：新增提顶去重、200 条上限裁剪、删除与清空、坏文件容错。

### 5.2 前端验证检查列表（交付后由用户实测）

- [ ] 标题栏搜索框右侧可见识曲图标，点击进入识曲页，点击返回正常回到原页。
- [ ] **系统音频模式**：浏览器播放一首音乐，点「开始识曲」，确认波纹当前播放自动暂停、音量动画随声音跳动、3–9 秒内命中并展示结果；切回浏览器窗口时识曲持续运行不中断。
- [ ] **系统静音场景**：系统无任何声音时开启系统音频识曲，提示未检测到声音，不崩溃。
- [ ] **麦克风模式**：对着麦克风外放歌曲可正常识别；打开「哼唱模式」开关后发出请求 `type="1"`；关闭系统麦克风权限时给出清晰提示与设置页跳转。
- [ ] **本地文件模式**：通过文件选择器或直接拖拽 `mp3` / `flac` / `wav` / `m4a` / `mp4` 均可命中识别；拖入不受支持的格式或纯静音文件有明确提示。
- [ ] **结果与历史**：结果可直接播放、加红心、打开更多菜单；历史列表按最新倒序且同曲不重复，重启后仍保留，清空后即刻归空。
- [ ] **生命周期**：正在识曲时点返回或切侧栏，录音指示灯/采集线程立即停止，无残留占用。
