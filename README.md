<div align="center">

<img src="src/Bowen.WinUI/Assets/Ripple.png" width="108" height="108" alt="波纹音乐" />

# 波纹音乐

**为 Windows 重塑的非官方波点音乐桌面客户端**

[![官网](https://img.shields.io/badge/官网-访问主页-00C98D?style=flat-square&logo=vercel&logoColor=white)](https://bowen.gcnanmu3125.cyou)
[![Platform](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-1F2328?style=flat-square&logo=data:image/svg+xml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZpZXdCb3g9IjAgMCAyNCAyNCIgZmlsbD0iI2ZmZiI%2BPHBhdGggZD0iTTMgM2g4LjV2OC41SDN6bTkuNSAwaDguNXY4LjVoLTguNXpNMyAxMi41aDguNVYyMUgzem05LjUgMGg4LjVWMjFoLTguNXoiLz48L3N2Zz4%3D)](#-下载安装)
[![License](https://img.shields.io/badge/License-GPL--3.0-57606A?style=flat-square&logo=gnu&logoColor=white)](LICENSE)
[![Release](https://img.shields.io/github/v/release/ldm0715/bowen_music?style=flat-square&logo=data:image/svg+xml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZpZXdCb3g9IjAgMCAyNCAyNCIgZmlsbD0iI2ZmZiI%2BPHBhdGggZD0iTTIxLjQxIDExLjU4bC05LTlBMiAyIDAgMCAwIDExIDJINGEyIDIgMCAwIDAtMiAydjdhMiAyIDAgMCAwIC41OSAxLjQybDkgOWEyIDIgMCAwIDAgMi44MiAwbDctN2EyIDIgMCAwIDAgMC0yLjg0ek02LjUgOEExLjUgMS41IDAgMSAxIDggNi41IDEuNSAxLjUgMCAwIDEgNi41IDh6Ii8%2BPC9zdmc%2B&label=版本&color=0078D4)](https://github.com/ldm0715/bowen_music/releases/latest)
[![Stars](https://img.shields.io/github/stars/ldm0715/bowen_music?style=flat-square&logo=data:image/svg+xml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZpZXdCb3g9IjAgMCAyNCAyNCIgZmlsbD0iI2ZmZiI%2BPHBhdGggZD0iTTEyIDJsMy4wOSA2LjI2TDIyIDkuMjdsLTUgNC44NyAxLjE4IDYuODhMMTIgMTcuNzdsLTYuMTggMy4yNUw3IDE0LjE0IDIgOS4yN2w2LjkxLTEuMDFMMTIgMnoiLz48L3N2Zz4%3D&label=Star&color=F59E0B)](https://github.com/ldm0715/bowen_music/stargazers)

[🌐 访问官网](https://bowen.gcnanmu3125.cyou) · [📦 下载安装](#-下载安装) · [📋 更新记录](changes.md) · [📚 开发文档](docs/README.md)

<sub>如果波纹音乐对你有帮助，欢迎点一颗 ⭐ Star 支持持续更新</sub>

</div>

<p align="center">
  <img src="website/src/assets/screenshots/main.png" alt="波纹音乐主界面" width="860" />
</p>

官方 PC 端缺少评论、收藏歌单、听歌识曲，也不向系统暴露播放状态。波纹音乐基于 **WinUI 3** 与自建精简 **libmpv** 重写了桌面端，在补齐核心体验的同时，把原生质感、沉浸歌词与系统联动做到位。

## ✨ 核心特性

<table>
  <tr>
    <td width="50%" valign="top">
      <h4>🎨 沉浸歌词与视觉自定义</h4>
      <ul>
        <li>封面、黑胶、复古磁带、经典 MP3 四种歌词样式，支持逐字渐变高亮与实时频谱</li>
        <li>主界面与歌词页均可切换封面动态取色、Mica、自定义图片或纯色背景</li>
        <li>界面、全屏歌词、小窗与桌面歌词四处字体独立配置</li>
      </ul>
    </td>
    <td width="50%" valign="top">
      <h4>🎧 轻量音频栈与丰富玩法</h4>
      <ul>
        <li>自建纯音频精简 <code>libmpv</code>（裁至 <strong>8.07 MiB</strong>），断流自动缓存重连</li>
        <li>内置 15 套预设音效、12 种可叠加环境音与 20 组自定义十段均衡器</li>
        <li>支持系统内录 / 麦克风 / 本地文件听歌识曲，全窗沉浸 MV 播放</li>
      </ul>
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <h4>🪟 Windows 原生系统融合</h4>
      <ul>
        <li>完整接入系统媒体控制（SMTC），兼容 Lyricify、咕咚等第三方歌词工具</li>
        <li>独立透明桌面歌词浮窗，支持双行逐字高亮、锁定、穿透与边缘吸附</li>
        <li>贴边自动收起的迷你小窗，以及一键控音量、音效与队列的托盘效率面板</li>
      </ul>
    </td>
    <td width="50%" valign="top">
      <h4>💬 完整社区与音波回忆</h4>
      <ul>
        <li>补齐评论浏览 / 发布 / 点赞 / 回复，支持歌单、专辑、歌手全量收藏与同步</li>
        <li>内置「本周最爱」与「听歌月报」，一键建月度歌单并导出精美分享海报</li>
        <li>未登录即可浏览与试听，支持手机号 / 扫码登录及多账号一键切换</li>
      </ul>
    </td>
  </tr>
</table>

## 🖼️ 界面预览

<table>
  <tr>
    <td width="50%" align="center">
      <img src="website/src/assets/screenshots/lyrics-cover.png" alt="全屏沉浸歌词" />
      <br /><sub>💿 全屏歌词 · 标准封面</sub>
    </td>
    <td width="50%" align="center">
      <img src="website/src/assets/screenshots/lyrics-Vinyl.png" alt="全屏歌词黑胶模式" />
      <br /><sub>📀 全屏歌词 · 黑胶模式</sub>
    </td>
  </tr>
</table>

<details>
<summary>📂 展开查看更多场景截图（复古样式 · 自定义背景 · MV · 音波回忆 · 桌面浮窗与 SMTC）</summary>
<br />

**🎬 复古歌词样式、自定义背景与沉浸 MV**

<table>
  <tr>
    <td width="50%" align="center">
      <img src="website/src/assets/screenshots/lycris-Tapes.png" alt="磁带模式" />
      <br /><sub>📼 复古磁带</sub>
    </td>
    <td width="50%" align="center">
      <img src="website/src/assets/screenshots/lyrics-Mp3.png" alt="MP3 模式" />
      <br /><sub>📟 经典 MP3</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="website/src/assets/screenshots/index-Customization.png" alt="自定义主界面背景" />
      <br /><sub>🎨 自定义窗口背景</sub>
    </td>
    <td width="50%" align="center">
      <img src="website/src/assets/screenshots/mv.png" alt="沉浸 MV 播放" />
      <br /><sub>🎬 沉浸 MV 播放</sub>
    </td>
  </tr>
</table>

**📊 音波回忆与分享卡片**

<table>
  <tr>
    <td width="25%" align="center" valign="top">
      <img src="website/src/assets/screenshots/month-report-card-dark.png" alt="月报海报" />
      <br /><sub>📅 月报总览海报</sub>
    </td>
    <td width="25%" align="center" valign="top">
      <img src="website/src/assets/screenshots/month-songs-card-dark.png" alt="听歌月报" />
      <br /><sub>🎵 听歌月报</sub>
    </td>
    <td width="25%" align="center" valign="top">
      <img src="website/src/assets/screenshots/Lyrics_poster.png" alt="歌词海报" />
      <br /><sub>✨ 精选歌词海报</sub>
    </td>
    <td width="25%" align="center" valign="top">
      <img src="website/src/assets/screenshots/comment2.png" alt="评论分享卡片" />
      <br /><sub>💬 评论分享卡片</sub>
    </td>
  </tr>
</table>

**🧩 桌面浮窗与系统媒体联动**

<table>
  <tr>
    <td width="50%" align="center" valign="middle">
      <img src="website/src/assets/screenshots/desktop-lyrics.png" alt="悬浮桌面歌词" width="380" />
      <br /><sub>✨ 悬浮桌面歌词</sub>
    </td>
    <td width="50%" align="center" valign="middle">
      <img src="website/src/assets/screenshots/mini-player.png" alt="迷你播放器" width="380" />
      <br /><sub>🎛️ 迷你小窗</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center" valign="middle">
      <img src="website/src/assets/screenshots/smtc.png" alt="Windows SMTC" width="400" />
      <br /><sub>🔊 Windows 系统媒体面板（SMTC）</sub>
    </td>
    <td width="50%" align="center" valign="middle">
      <img src="website/src/assets/screenshots/Lyricify-Fusion1.png" alt="Lyricify 联动" width="400" />
      <br /><sub>🔗 Lyricify 第三方歌词联动</sub>
    </td>
  </tr>
</table>

完整功能介绍与交互演示可前往 **[项目主页](https://bowen.gcnanmu3125.cyou)** 查看。

</details>

## 📦 下载安装

支持 **Windows 10 2004（19041）+** / **Windows 11（仅 x64）**，前往 **[GitHub Releases](https://github.com/ldm0715/bowen_music/releases/latest)** 或 **[项目主页](https://bowen.gcnanmu3125.cyou)** 获取最新版本：

| 发布包 | 体积（压缩 / 解压） | 需要预装 .NET 10 | 说明 |
| --- | --- | --- | --- |
| `BowenMusic_x.y.z_x64_setup.exe` | ~50 / 190 MiB | 否 | **推荐**，安装向导，支持应用内检查与下载更新 |
| `BowenMusic_x.y.z_x64_portable.zip` | ~70 / 190 MiB | 否 | 自包含便携版，解压即用 |
| `BowenMusic_x.y.z_x64_noruntime_portable.zip` | **~37 / 113 MiB** | **是（x64）** | 无运行时轻量便携版，适合已安装 .NET 10 的机器 |

> 🔒 SHA-256 校验和附在每次 Release 说明末尾。所有数据保存在本机 `%LOCALAPPDATA%\Bowen`，账号凭据经 Windows DPAPI 加密，无遥测与日志上报。

## 🛠️ 从源码构建

| 依赖项 | 版本 / 要求 |
| --- | --- |
| 操作系统 | Windows 10 2004（19041）+ / Windows 11（x64） |
| .NET SDK | [.NET 10 SDK](https://dotnet.microsoft.com/download)（`10.0.400`+） |
| Windows SDK | `10.0.26100` |
| C++ 工具链 | Visual Studio 2022 MSVC C++ 生成工具 |

> 仓库已自带精简版 `libmpv-2.dll`（位于 `libmpv/`），克隆后无需额外下载音频库。

```powershell
git clone https://github.com/ldm0715/bowen_music.git
cd bowen_music
dotnet build Bowen.sln -c Debug
dotnet test --project tests/Bowen.Core.Tests/Bowen.Core.Tests.csproj
./src/Bowen.WinUI/bin/Debug/net10.0-windows10.0.26100.0/win-x64/BowenMusic.exe
```

开发环境说明、协议与设计文档见 [`docs/README.md`](docs/README.md)。

## ⚖️ 声明与开源协议

- **非官方声明**：本项目为个人学习用途的非官方第三方客户端，与波点音乐官方无任何关联，未获其授权或认可；不包含官方客户端文件，不绕过任何服务端权限，请通过官方渠道支持正版。
- **已知限制**：暂不支持音频下载与 ARM64；音质提供标准 / HQ / SQ 三档。
- **许可证**：基于 **[GPL-3.0](LICENSE)** 协议开源，© 2026 gcnanmu。主要依赖包括 [mpv / libmpv](https://github.com/mpv-player/mpv)、[Windows App SDK](https://github.com/microsoft/WindowsAppSDK)、[Win2D](https://github.com/microsoft/Win2D)、[CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) 与 [NAudio](https://github.com/naudio/NAudio)，完整依赖见 [`src/Directory.Packages.props`](src/Directory.Packages.props)。

## 🙏 致谢

感谢 [Linux.do](https://linux.do/) 社区的所有成员，是你们的真诚、友善、团结、专业让这个社区充满活力。
