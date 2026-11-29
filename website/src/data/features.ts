import type { ScreenshotSlot } from './screenshots';

export interface FeatureSlotItem {
  slot: ScreenshotSlot;
  label: string;
  alt: string;
}

export interface FeatureSlotGroup {
  id: string;
  label: string;
  slots: FeatureSlotItem[];
}

export interface FeaturePoint {
  label: string;
  detail: string;
}

export interface FeatureHighlight {
  id: string;
  index: string;
  eyebrow: string;
  title: string;
  description: string;
  points: FeaturePoint[];
  slots: FeatureSlotItem[];
  slotGroups?: FeatureSlotGroup[];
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
      { label: '逐字扫色', detail: 'Win2D 逐字渐变高亮、长音效果与真实音频频谱' },
      { label: '四套外观', detail: '方形、黑胶、随身听与磁带机，支持机身配色' },
      { label: '点词跳转', detail: '滚轮自由浏览全文，点击任意一句即时跳转' },
    ],
    slots: [
      {
        slot: 'lyrics-cover',
        label: '方形封面',
        alt: '波纹音乐全屏沉浸歌词（方形封面外观）：逐字渐变高亮、真实音频频谱与封面倒影',
      },
      {
        slot: 'lyrics-vinyl',
        label: '黑胶唱片',
        alt: '波纹音乐全屏沉浸歌词（黑胶唱片外观）：唱片纹路、匀速旋转与可点击唱臂',
      },
      {
        slot: 'lyrics-mp3',
        label: '简易随身听',
        alt: '波纹音乐全屏沉浸歌词（简易随身听外观）：机身屏幕与实体方向播放按键',
      },
      {
        slot: 'lyrics-tapes',
        label: '磁带机',
        alt: '波纹音乐全屏沉浸歌词（磁带机外观）：双卷轴磁带仓窗与机身按键控制',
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
      { label: '桌面歌词', detail: '悬停控制、双行对齐、鼠标穿透、锁定与边缘吸附' },
      { label: '迷你小窗', detail: '360×64 透明圆角浮窗、悬停抽屉与贴边自动收起' },
      { label: '效率面板', detail: '右键系统托盘直控播放队列、音效、音质与主题' },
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
      { label: '独立字体', detail: '界面、全屏、小窗与桌面歌词四处字体各自配置' },
      { label: '双层背景', detail: '外壳与歌词页独立切换封面取色、Mica、自定义图与纯色' },
      { label: '歌词精调', detail: '三档对齐、水平/垂直偏移、高亮色与未高亮亮度' },
    ],
    slots: [],
    slotGroups: [
      {
        id: 'shell',
        label: '主界面',
        slots: [
          {
            slot: 'index-color-selection-for-cover',
            label: '封面取色',
            alt: '波纹音乐主界面背景自定义（封面取色）：随当前播放专辑封面动态提取氛围色',
          },
          {
            slot: 'index-customization',
            label: '自定义图片',
            alt: '波纹音乐主界面背景自定义（自定义图片）：支持裁剪、暗度与模糊调节',
          },
          {
            slot: 'index-solidcolor-from-cover',
            label: '纯色背景',
            alt: '波纹音乐主界面背景自定义（纯色背景）：纯净深色调外壳背景',
          },
        ],
      },
      {
        id: 'lyrics',
        label: '歌词页',
        slots: [
          {
            slot: 'background-cover',
            label: '封面模糊',
            alt: '波纹音乐歌词页深度自定义（封面模糊背景）：自定义字体、居中对齐与封面倒影',
          },
          {
            slot: 'background-customization',
            label: '自定义图片',
            alt: '波纹音乐歌词页深度自定义（自定义图片背景）：支持图片模糊与暗度调节',
          },
          {
            slot: 'background-solidcolor',
            label: '纯色背景',
            alt: '波纹音乐歌词页深度自定义（纯色背景）：纯净深色底色与自定义歌词字体',
          },
        ],
      },
    ],
    fallbackKind: 'customize',
    alt: '波纹音乐字体、背景与歌词位置自定义演示',
  },
  {
    id: 'gaps',
    index: '04',
    eyebrow: '补齐原生能力',
    title: '把官方 PC 端缺的评论、听歌识曲与系统控制一次补齐',
    description:
      '完整支持看评、发表、点赞、楼层回复与图片操作；桌面端补上听歌识曲，支持系统音频内录、麦克风哼唱与本地音视频拖放识别；并通过 SMTC 将播放状态、进度与封面交给 Windows 系统媒体面板，Lyricify 等第三方歌词工具直接可用。',
    points: [
      { label: '评论互动', detail: '浏览热评、发表、点赞、楼层回复与面板内图片缩放' },
      { label: '听歌识曲', detail: '支持系统音频内录、麦克风（含哼唱）与本地音视频文件识别' },
      { label: 'SMTC 集成', detail: '独立 AUMID 接入系统媒体面板，第三方歌词工具可用' },
    ],
    slots: [
      {
        slot: 'smtc',
        label: 'Windows SMTC',
        alt: 'Windows 系统媒体控制面板实时读取波纹音乐当前曲目与封面',
      },
      {
        slot: 'lyricify-fusion1',
        label: '顶部灵动岛',
        alt: 'Lyricify Fusion 顶部灵动岛读取波纹音乐播放状态并同步逐字歌词',
      },
      {
        slot: 'lyricify-fusion2',
        label: '任务栏歌词',
        alt: 'Lyricify Fusion 任务栏歌词实时同步波纹音乐封面与歌词',
      },
      {
        slot: 'gudong',
        label: 'gudong 灵动岛',
        alt: 'gudong 桌面灵动岛实时同步波纹音乐封面、播放进度与歌词',
      },
      {
        slot: 'comment1',
        label: '乐评观点',
        alt: '波纹音乐评论分享卡片：长评全文与歌曲二维码',
      },
      {
        slot: 'comment2',
        label: '带图热评',
        alt: '波纹音乐评论分享卡片：含评论配图与歌曲二维码',
      },
      {
        slot: 'comment3',
        label: '高赞科普',
        alt: '波纹音乐评论分享卡片：1447 赞热评详情',
      },
    ],
    fallbackKind: 'comments',
    alt: '波纹音乐评论面板、听歌识曲与系统媒体控制集成展示',
    reverse: true,
  },
  {
    id: 'effects',
    index: '05',
    eyebrow: '音效与环境音',
    title: '15 套音效预设与 12 种环境音，可独立或叠加',
    description:
      '内置清澈人声、重低音、3D环绕、黑胶等 15 套经典与增强预设，支持自定义十段均衡器与雨声、壁炉、海浪等 12 种环境音循环；播放条、歌词页与托盘效率面板均可直接切换。',
    points: [
      { label: '预设音效', detail: '15 套经典与增强预设，播放条与歌词页同一入口' },
      { label: '环境叠加', detail: '12 种程序化环境音循环，独立调节音量自由叠加' },
      { label: '十段均衡', detail: '最多保存 20 套自定义曲线，拖动滑杆实时试听' },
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
    title: '周榜、月度听歌报告，以及海报分享',
    description:
      '自动汇总最近一周常听排行与月度听歌报告，并可将月报总览、常听曲目、精选歌词与评论一键导出为分享海报，亮 / 暗两套主题与海报字体均可按喜好搭配。',
    points: [
      { label: '听歌报告', detail: '每周常听排行与月度听歌报告，一键生成当月歌单' },
      { label: '海报分享', detail: '月报、精选歌词与评论卡片一键导出高清图片' },
      { label: '主题字体', detail: '亮 / 暗两套主题与独立海报字体即时预览' },
    ],
    slots: [
      {
        slot: 'month-report-card-dark',
        label: '暗色主题',
        alt: '波纹音乐月度听歌报告海报分享（暗色主题）：本月最爱、常听封面墙与听歌统计',
      },
      {
        slot: 'month-report-card-light',
        label: '亮色主题',
        alt: '波纹音乐月度听歌报告海报分享（亮色主题）：本月最爱、常听封面墙与听歌统计',
      },
      {
        slot: 'month-card',
        label: '听歌月报',
        alt: '波纹音乐音波回忆听歌月报页面：时长统计、本月最爱歌手与 Top 曲目排行',
      },
      {
        slot: 'weekly',
        label: '本周最爱',
        alt: '波纹音乐音波回忆本周最爱页面：最近一周常听单曲排行与播放次数',
      },
    ],
    fallbackKind: 'memory',
    alt: '波纹音乐音波回忆本周最爱与亮暗双主题海报分享展示',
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
