import type { ScreenshotSlot } from './screenshots';

export interface FeatureSlotItem {
  slot: ScreenshotSlot;
  label: string;
  alt: string;
}

export interface FeatureHighlight {
  id: string;
  index: string;
  eyebrow: string;
  title: string;
  description: string;
  points: string[];
  slots: FeatureSlotItem[];
  fallbackKind: 'floating' | 'customize' | 'comments' | 'effects' | 'memory';
  alt: string;
  reverse?: boolean;
}

export interface BentoItem {
  icon: string;
  metric: string;
  unit: string;
  title: string;
  detail: string;
}

export const FEATURES: FeatureHighlight[] = [
  {
    id: 'lyrics',
    index: '01',
    eyebrow: '沉浸歌词',
    title: '逐字渐变高亮、真实频谱，还有四套可交互封面外观',
    description:
      '全屏沉浸页将逐字扫色歌词、弹簧滚动与真实音频频谱叠在封面倒影之上；提供方形封面、黑胶唱片、简易随身听与磁带机四种外观，点唱臂或机身实体按键就能直接控制播放，播放时工具栏自动收起。',
    points: [
      'Win2D 逐字渐变高亮、长音效果与真实音频频谱',
      '方形 / 黑胶 / 随身听 / 磁带机四套封面外观，支持机身配色',
      '滚轮自由浏览、点击任意一句歌词即时跳转',
    ],
    slots: [
      {
        slot: 'lyrics',
        label: '全屏歌词',
        alt: '波纹音乐全屏沉浸歌词界面，展示逐字高亮、真实音频频谱与封面倒影',
      },
      {
        slot: 'lyrics-styles',
        label: '封面外观',
        alt: '波纹音乐黑胶唱片、简易随身听与磁带机封面外观展示',
      },
    ],
    fallbackKind: 'floating',
    alt: '波纹音乐全屏沉浸歌词界面',
  },
  {
    id: 'floating',
    index: '02',
    eyebrow: '桌面歌词与小窗',
    title: '不切回主窗口，桌面上随时看词、切歌与控场',
    description:
      '独立的透明悬浮桌面歌词条支持双行对齐、横向长句滚动、鼠标穿透、锁定、自由拉伸与屏幕边缘吸附；透明圆角迷你小窗支持悬停切歌与贴边自动收起，配合托盘效率面板，不开主窗口也能调音量、音效、音质与队列。',
    points: [
      '桌面歌词：悬停控制、双行对齐、鼠标穿透、锁定与边缘吸附',
      '迷你小窗：360×64 透明圆角浮窗、悬停抽屉与贴边自动收起',
      '托盘效率面板：右键托盘直控播放队列、音效、音质与主题',
    ],
    slots: [
      {
        slot: 'desktop-lyrics',
        label: '桌面歌词',
        alt: '波纹音乐悬浮桌面歌词条与悬停控制栏展示',
      },
      {
        slot: 'mini-player',
        label: '迷你小窗',
        alt: '波纹音乐透明圆角迷你小窗与悬停控制抽屉展示',
      },
      {
        slot: 'tray-panel',
        label: '托盘效率面板',
        alt: '波纹音乐系统托盘效率面板，直接控制音量、音效、音质与队列',
      },
    ],
    fallbackKind: 'floating',
    alt: '波纹音乐桌面歌词悬浮条与透明圆角迷你小窗展示',
    reverse: true,
  },
  {
    id: 'customize',
    index: '03',
    eyebrow: '深度自定义',
    title: '字体、背景与歌词位置，从外壳到歌词页都能按你调',
    description:
      '界面、全屏歌词、小窗歌词与桌面歌词四处字体独立配置；主界面与歌词页各自支持封面取色/模糊、Mica、自定义图片（含裁剪与暗度模糊）与纯色背景；歌词对齐、水平垂直偏移、字号行距与高亮色均可实时微调。',
    points: [
      '界面 / 全屏 / 小窗 / 桌面歌词四处字体独立选择',
      '外壳与歌词页独立背景：封面取色、Mica、自定义图、纯色',
      '歌词三档对齐、水平/垂直偏移、高亮色与未高亮亮度精调',
    ],
    slots: [
      {
        slot: 'customize',
        label: '歌词外观调节',
        alt: '波纹音乐歌词外观浮层：字体、背景、对齐与位置偏移调节',
      },
      {
        slot: 'customize-bg',
        label: '外壳背景模式',
        alt: '波纹音乐主界面背景模式：封面取色、Mica 与自定义图片展示',
      },
    ],
    fallbackKind: 'customize',
    alt: '波纹音乐字体、背景与歌词位置自定义演示',
  },
  {
    id: 'gaps',
    index: '04',
    eyebrow: '补齐原生能力',
    title: '把官方 PC 端缺的评论、收藏与系统控制一次补齐',
    description:
      '完整支持看评、发表、点赞与楼层回复，覆盖歌曲、歌单、专辑、歌手四处收藏；并通过 SMTC 将播放状态、进度与封面交给 Windows 系统媒体面板，Lyricify 等第三方歌词工具直接可用。',
    points: [
      '完整评论、点赞、回复与面板内图片缩放',
      '歌曲 / 歌单 / 专辑 / 歌手四处两态收藏',
      '独立 AUMID 的 SMTC 系统媒体集成',
    ],
    slots: [
      {
        slot: 'comments',
        label: '评论与 SMTC',
        alt: '波纹音乐评论面板、四处收藏与 Windows SMTC 系统媒体控制展示',
      },
    ],
    fallbackKind: 'comments',
    alt: '波纹音乐评论面板与系统媒体控制集成展示',
    reverse: true,
  },
  {
    id: 'effects',
    index: '05',
    eyebrow: '音效与环境音',
    title: '15 套音效预设与 12 种环境音，可独立或叠加',
    description:
      '内置清澈人声、重低音、3D 环绕、黑胶等经典与增强预设，支持自定义十段均衡器与细雨、壁炉、海浪等程序化环境音循环；播放条、歌词页与托盘效率面板均可直接切换。',
    points: [
      '15 套经典与增强音效预设',
      '12 种程序化环境音，独立调节音量叠加',
      '最多 20 套自定义十段均衡器实时试听',
    ],
    slots: [
      {
        slot: 'effects',
        label: '音效与环境音',
        alt: '波纹音乐音效预设、自定义均衡器与环境音叠加面板',
      },
    ],
    fallbackKind: 'effects',
    alt: '波纹音乐音效预设、自定义均衡器与环境音叠加面板',
  },
  {
    id: 'memory',
    index: '06',
    eyebrow: '音波回忆与分享',
    title: '周榜、月度听歌报告，以及多主题分享海报',
    description:
      '自动汇总最近一周常听排行与月度听歌报告，并可将月报总览、常听曲目、精选歌词与评论一键导出为多主题海报，主题配色与海报字体均可按喜好自由搭配。',
    points: [
      '每周常听排行与月度听歌报告',
      '月报、歌词、评论一键生成高清海报',
      '多套海报配色主题与独立海报字体',
    ],
    slots: [
      {
        slot: 'memory',
        label: '音波回忆',
        alt: '波纹音乐音波回忆页面：每周常听与月度听歌报告',
      },
      {
        slot: 'poster',
        label: '分享海报',
        alt: '波纹音乐多主题歌词与月报分享海报导出预览',
      },
    ],
    fallbackKind: 'memory',
    alt: '波纹音乐音波回忆月度报告与多主题分享海报导出预览',
    reverse: true,
  },
];

export const BENTO_ITEMS: BentoItem[] = [
  {
    icon: 'flash',
    metric: '8.07',
    unit: 'MiB',
    title: '自建精简 libmpv 音频栈',
    detail: '原生音频库从 115.22 MiB 裁减 93%，只留解码与输出必需模块，无需另装编解码包。',
  },
  {
    icon: 'person_accounts',
    metric: 'DPAPI',
    unit: '本机加密',
    title: '多账号侧栏一键切换',
    detail: '支持手机号与扫码登录，记住多个账号免重复认证，凭据由当前 Windows 用户加密保护。',
  },
  {
    icon: 'apps_list',
    metric: '批量整理',
    unit: '队列与多选',
    title: '点歌不冲队列，多选批量整理',
    detail: '点单曲追加队尾不覆盖现有播放队列；列表一键多选批量喜欢、加入或移出歌单，右侧抽屉随时调整顺序。',
  },
  {
    icon: 'code',
    metric: 'GPL-3.0',
    unit: '完全开源',
    title: '源码公开、干净独立',
    detail: '客户端与精简 libmpv 构建脚本全部开源，配置与日志留在本机，不打包官方客户端任何二进制。',
  },
];
