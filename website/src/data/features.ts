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
      '全屏界面把逐字歌词与真实频谱叠在封面倒影之上，点唱臂或机身按键就能直接控播，听歌时工具栏自动收起。',
    points: [
      { label: '逐字扫色', detail: 'Win2D 逐字渐变高亮、弹簧滚动与真实音频频谱' },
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
      '切到其他应用时不用回主窗口，桌面悬浮条、迷你小窗与托盘面板各司其职，随时看词、切歌与调参。',
    points: [
      { label: '桌面歌词', detail: '双行对齐、长句滚动、鼠标穿透、锁定与边缘吸附' },
      { label: '迷你小窗', detail: '360×64 透明圆角浮窗，支持悬停切歌与贴边自动收起' },
      { label: '效率面板', detail: '右键系统托盘直控音量、音效、音质与播放队列' },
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
      '字体、背景与歌词版式相互独立且实时生效，不用重启就能把主界面和歌词页调成顺手的样子。',
    points: [
      { label: '独立字体', detail: '界面、全屏、小窗与桌面歌词四处字体各自配置' },
      { label: '双层背景', detail: '主界面与歌词页独立切换封面取色、Mica、自定义图与纯色' },
      { label: '歌词精调', detail: '对齐方式、水平垂直偏移、字号行距与高亮色均可微调' },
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
    title: '把官方 PC 端缺的评论、听歌识曲与系统控制一次补齐',
    description:
      '官方 PC 端一直缺席的评论、识曲与系统媒体联动全部原生补齐，不用再在电脑和手机之间来回切。',
    points: [
      { label: '评论互动', detail: '看热评、发表、点赞、楼层回复与评论图片缩放' },
      { label: '听歌识曲', detail: '支持系统音频内录、麦克风哼唱与本地音视频文件识别' },
      { label: 'SMTC 集成', detail: '独立 AUMID 接入系统媒体面板，Lyricify 等工具直接可用' },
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
    title: '15 套音效预设与 12 种环境音，可独立或叠加',
    description:
      '无论是补足低频、拉宽声场，还是雨声壁炉伴听，在播放条、歌词页或托盘面板里点一下就能实时切换。',
    points: [
      { label: '预设音效', detail: '内置清澈人声、重低音、3D 环绕、黑胶等 15 套预设' },
      { label: '环境叠加', detail: '雨声、壁炉、海浪等 12 种环境音循环，独立音量自由叠加' },
      { label: '十段均衡', detail: '自定义十段均衡器，最多保存 20 套曲线并实时试听' },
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
      '听歌记录会自动整理成周榜与月报，常听曲目、精选歌词与热评也能随时导出成高清海报分享出去。',
    points: [
      { label: '听歌报告', detail: '每周常听排行与月度听歌报告，一键生成当月歌单' },
      { label: '海报分享', detail: '月报总览、精选歌词与评论卡片一键导出高清图片' },
      { label: '主题字体', detail: '亮 / 暗两套主题与独立海报字体，导出前即时预览' },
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
        slot: 'month-songs-card-dark',
        label: '听歌月报（暗色）',
        alt: '波纹音乐月度歌曲总览海报（暗色主题）：本月最爱单曲焦点与 Top 10 播放榜单',
      },
      {
        slot: 'month-songs-card-light',
        label: '听歌月报（亮色）',
        alt: '波纹音乐月度歌曲总览海报（亮色主题）：本月最爱单曲焦点与 Top 10 播放榜单',
      },
      {
        slot: 'lyrics-poster',
        label: '歌词海报',
        alt: '波纹音乐精选歌词海报：高清专辑封面、原文译文层次排版与扫码分享页脚',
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
    detail: '原生音频库从 115.22 MiB 裁减 93%，只留解码与输出必需模块，无需另装编解码包。',
  },
  {
    icon: 'slide_transition',
    metric: '衔接动效',
    unit: '共享封面',
    title: '封面双向衔接，进退流畅跟手',
    detail: '封面与头像在列表、详情页、播放条与全屏歌词间平滑飞入往返，侧栏收起与主题切换同样过渡自然。',
  },
  {
    icon: 'image_copy',
    metric: '分享卡片',
    unit: '歌词 · 评论 · 月报',
    title: '随手出卡分享，也可只复制歌词',
    detail: '选句歌词、热评与听歌月报均可生成带二维码的高清卡片，支持亮暗主题、独立字体与直接复制图片或文本。',
  },
  {
    icon: 'my_location',
    metric: '一键定位',
    unit: '列表与评论',
    title: '一键回顶定位，重开不忘位置',
    detail: '长歌单和曲目列表支持一键回顶与定位当前播放曲目，同一首歌的评论区关掉重开仍保留上次浏览位置。',
  },
  {
    icon: 'headphones_sound_wave',
    metric: '预取续传',
    unit: '音频缓冲',
    title: '提前预取秒切，断流自动续播',
    detail: '播放时提前预取下一首音源并整首落盘缓存，拖动已缓冲进度条瞬时出声，断网恢复从断点续播不跳歌。',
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
    detail: '点单曲追加队尾不覆盖现有播放队列，列表一键多选批量喜欢、加入或移出歌单，右侧抽屉随时调序。',
  },
  {
    icon: 'code',
    metric: 'GPL-3.0',
    unit: '完全开源',
    title: '源码公开、干净独立',
    detail: '客户端与精简 libmpv 构建脚本全部开源，配置与日志留在本机，不打包官方客户端任何二进制。',
  },
];
