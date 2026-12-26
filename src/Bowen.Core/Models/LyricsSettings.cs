using System.Text.Json.Serialization;
using Bowen.Core.Services;

namespace Bowen.Core.Models;

/// <summary>全屏歌词的横向对齐方式。</summary>
[JsonConverter(typeof(TolerantEnumConverter<LyricsAlignment>))]
public enum LyricsAlignment
{
    /// <summary>居左。</summary>
    Left = 0,

    /// <summary>居中。</summary>
    Center = 1,

    /// <summary>居右。</summary>
    Right = 2,
}

/// <summary>全屏歌词页的整体布局样式。</summary>
[JsonConverter(typeof(TolerantEnumConverter<LyricsPageLayout>))]
public enum LyricsPageLayout
{
    /// <summary>经典布局：顶部标题 + 左侧封面 + 右侧歌词 + 底部控制栏。</summary>
    Default = 0,

    /// <summary>Apple Music 风格：左侧集成封面与核心播控卡片，右侧通栏歌词。</summary>
    AppleMusic = 1,
}

/// <summary>全屏歌词页左侧封面的呈现样式。</summary>
[JsonConverter(typeof(TolerantEnumConverter<LyricsCoverStyle>))]
public enum LyricsCoverStyle
{
    /// <summary>圆角方形封面，带倒影。</summary>
    Cover = 0,

    /// <summary>黑胶唱片：圆盘、纹路、中心标签与唱臂。</summary>
    Vinyl = 1,

    /// <summary>极简播放器：上方屏幕，下方方向键与中央播放键。</summary>
    Mp3 = 2,

    /// <summary>磁带机：透明外壳，专辑封面贴在正面标签上。</summary>
    Cassette = 3,
}

/// <summary>全屏歌词页的背景来源。</summary>
[JsonConverter(typeof(TolerantEnumConverter<LyricsBackgroundMode>))]
public enum LyricsBackgroundMode
{
    /// <summary>当前封面的模糊背景。</summary>
    CoverBlur = 0,

    /// <summary>系统 Mica 材质，仅 Windows 11 支持。</summary>
    Mica = 1,

    /// <summary>自定义图片。尚未实现，仅占位。</summary>
    CustomImage = 2,

    /// <summary>纯色。尚未实现，仅占位。</summary>
    SolidColor = 3,

    /// <summary>封面驱动的流动渐变。</summary>
    FlowGradient = 4,
}

/// <summary>
/// 歌词相关界面的偏好：全屏歌词页与小窗歌词。
/// </summary>
/// <remarks>
/// <para>
/// <b>与 <see cref="DesktopLyricsSettings"/> 分开一份文件</b>：那份管桌面歌词条的外观，
/// 这份管全屏歌词页显示什么 —— 不同界面的偏好挤进一个文件，只会让读写互相牵制。
/// </para>
/// <para>
/// <b>译文不是单独一条轨。</b> 外文歌那份歌词内容里原文与译文成对出现，解析时就分好了
/// （<see cref="Lyrics.LyricLine.IsTranslation"/>）。这里的开关只决定要不要把它们
/// 从文档里剔掉，<b>不产生任何网络请求</b>。
/// </para>
/// </remarks>
public sealed record LyricsSettings
{
    /// <summary>
    /// 歌词页是否显示译文。
    /// </summary>
    /// <remarks>
    /// <b>默认开。</b> 译文本来就在歌词内容里，客户端此前一直显示着；
    /// 这个开关的意义是给用户一个关掉它的办法，不是新增一种显示。
    /// </remarks>
    public bool ShowTranslation { get; set; } = true;

    /// <summary>
    /// 全屏歌词的字体族名；空串表示跟随系统默认。
    /// </summary>
    /// <remarks>
    /// <b>只存名字，不校验是否存在。</b> 缺字体时渲染层回退系统默认，与界面字体同一条规矩。
    /// 改它即时生效（重排当前文档），不需要重启。
    /// </remarks>
    public string FontFamily { get; set; } = string.Empty;

    /// <summary>
    /// 小窗歌词的字体族名；空串表示跟随界面字体。
    /// </summary>
    /// <remarks>
    /// 小窗那一行歌词是 XAML TextBlock，默认吃全局界面字体；这里单独存一份，
    /// 选了字体就覆盖它。只存名字，缺字体时窗口回退系统默认。
    /// </remarks>
    public string MiniPlayerFontFamily { get; set; } = string.Empty;

    /// <summary>歌词基础字号下限（DIP）。</summary>
    public const double MinimumFontSize = 24;

    /// <summary>歌词基础字号上限（DIP）。</summary>
    public const double MaximumFontSize = 80;

    /// <summary>歌词默认基础字号（DIP）。</summary>
    public const double DefaultFontSize = 48;

    public const double MinimumMaximizedFontScale = 1;
    public const double MaximumMaximizedFontScale = 2;
    public const double DefaultMaximizedFontScale = 1.2;
    public const double MaximumMaximizedFontSize = MaximumFontSize * MaximumMaximizedFontScale;

    /// <summary>行距下限（DIP）。0 表示只保留文本自身行高。</summary>
    public const double MinimumLineGap = 0;

    /// <summary>行距上限（DIP）。</summary>
    public const double MaximumLineGap = 64;

    /// <summary>默认行距（DIP）。</summary>
    public const double DefaultLineGap = 24;

    /// <summary>译文相对歌词字号的缩放下限。</summary>
    public const double MinimumTranslationFontScale = 0.5;

    /// <summary>译文相对歌词字号的缩放上限。</summary>
    public const double MaximumTranslationFontScale = 1;

    /// <summary>译文默认按歌词字号的 72% 排版。</summary>
    public const double DefaultTranslationFontScale = 0.72;

    /// <summary>译文与原文之间的间距下限（DIP）。</summary>
    public const double MinimumTranslationLineGap = 0;

    /// <summary>译文与原文之间的间距上限（DIP）。</summary>
    public const double MaximumTranslationLineGap = 32;

    /// <summary>译文与原文之间的默认间距（DIP）。</summary>
    public const double DefaultTranslationLineGap = 6;

    /// <summary>视口边缘模糊范围下限，占视口高度的比例；0 表示关闭边缘模糊。</summary>
    public const double MinimumEdgeBlurRatio = 0;

    /// <summary>视口边缘模糊范围上限，占视口高度的比例。</summary>
    public const double MaximumEdgeBlurRatio = 0.5;

    /// <summary>默认让视口上下各 30% 的范围逐渐模糊。</summary>
    public const double DefaultEdgeBlurRatio = 0.3;

    /// <summary>封面模糊背景的黑色暗度下限。</summary>
    public const double MinimumCoverBlurDim = 0;

    /// <summary>封面模糊背景的黑色暗度上限。</summary>
    public const double MaximumCoverBlurDim = 0.8;

    /// <summary>
    /// 封面模糊背景的默认暗度：只轻微压暗，保留封面颜色；白封面下用户可自行调高。
    /// </summary>
    public const double DefaultCoverBlurDim = 0.2;

    /// <summary>封面模糊强度的下限（DIP）。</summary>
    public const double MinimumCoverBlurAmount = 0;

    /// <summary>封面模糊强度的上限（DIP）。</summary>
    public const double MaximumCoverBlurAmount = 80;

    /// <summary>封面模糊的默认强度（DIP），与旧实现的固定值一致。</summary>
    public const double DefaultCoverBlurAmount = 52;

    /// <summary>未高亮歌词不透明度的下限。</summary>
    public const double MinimumInactiveLineOpacity = 0.2;

    /// <summary>未高亮歌词不透明度的上限。</summary>
    public const double MaximumInactiveLineOpacity = 1;

    /// <summary>未高亮歌词的默认不透明度，与旧实现的固定值一致。</summary>
    public const double DefaultInactiveLineOpacity = 0.38;

    /// <summary>自定义背景图片的暗度下限。</summary>
    public const double MinimumBackgroundDim = 0;

    /// <summary>自定义背景图片的暗度上限。</summary>
    public const double MaximumBackgroundDim = 0.8;

    /// <summary>自定义背景图片的默认暗度。</summary>
    public const double DefaultBackgroundDim = 0.6;

    /// <summary>自定义背景图片的模糊下限（DIP）。</summary>
    public const double MinimumBackgroundBlur = 0;

    /// <summary>自定义背景图片的模糊上限（DIP）。</summary>
    public const double MaximumBackgroundBlur = 40;

    /// <summary>自定义背景图片的默认模糊（DIP）。</summary>
    public const double DefaultBackgroundBlur = 8;

    /// <summary>水平偏移下限，占歌词区域宽度的百分比。</summary>
    public const double MinimumHorizontalOffsetPercent = -30;

    /// <summary>水平偏移上限，占歌词区域宽度的百分比。</summary>
    public const double MaximumHorizontalOffsetPercent = 30;

    /// <summary>垂直偏移下限，占歌词区域高度的百分比。</summary>
    public const double MinimumVerticalOffsetPercent = -25;

    /// <summary>垂直偏移上限，占歌词区域高度的百分比。</summary>
    public const double MaximumVerticalOffsetPercent = 25;

    /// <summary>默认位置偏移百分比。</summary>
    public const double DefaultOffsetPercent = 0;

    /// <summary>歌词时间偏移下限（毫秒）；负数表示歌词延后。</summary>
    public const int MinimumTimeOffsetMs = -1000;

    /// <summary>歌词时间偏移上限（毫秒）；正数表示歌词提前。</summary>
    public const int MaximumTimeOffsetMs = 1000;

    /// <summary>歌词时间偏移步进（毫秒）。</summary>
    public const int TimeOffsetStepMs = 50;

    /// <summary>歌词时间偏移默认值（毫秒）。</summary>
    public const int DefaultTimeOffsetMs = 0;

    /// <summary>全屏专用样式字号下限（DIP）。</summary>
    public const double MinimumFullscreenFontSize = MinimumFontSize;

    /// <summary>全屏专用样式字号上限（DIP）。</summary>
    public const double MaximumFullscreenFontSize = 112;

    /// <summary>全屏专用样式默认字号（DIP）。</summary>
    public const double DefaultFullscreenFontSize = 56;

    /// <summary>默认高亮色：不透明白色。</summary>
    public const uint DefaultHighlightColor = 0xFFFFFFFF;

    /// <summary>默认纯色背景：深蓝，够暗且能看出颜色。</summary>
    public const uint DefaultBackgroundColor = 0xFF24324A;

    /// <summary>播放器外壳的默认颜色：石墨。</summary>
    public const uint DefaultMp3ShellColor = 0xFF2B2B31;

    /// <summary>磁带机外壳的默认颜色：银灰。</summary>
    public const uint DefaultCassetteShellColor = 0xFFB9BDC1;

    /// <summary>
    /// 纯色背景的预设。压到低亮度保证白色歌词可读，但保留明显的色相差异。
    /// </summary>
    public static readonly (uint Argb, string Name)[] BackgroundPalette =
    [
        (0xFF24324A, "深蓝"), (0xFF2B2B31, "石墨"), (0xFF1F3B33, "墨绿"), (0xFF3A2E1C, "琥珀棕"),
        (0xFF3A2230, "梅红"), (0xFF2C2542, "深紫"), (0xFF1E3A44, "青灰"), (0xFF33302A, "暖灰"),
    ];

    /// <summary>
    /// 可选的高亮色。与桌面歌词一样只给基础色，不做色轮。
    /// </summary>
    /// <remarks>
    /// 默认白色放在首位：未唱部分固定白色半透明，高亮保持白色时两者只差透明度。
    /// </remarks>
    public static readonly (uint Argb, string Name)[] HighlightPalette =
    [
        (0xFFFFFFFF, "白色"), (0xFF00E5BF, "青绿"), (0xFF4D9CFF, "蓝色"),
        (0xFFFF6FB5, "粉色"), (0xFFFF922B, "橙色"), (0xFFFADB14, "黄色"),
        (0xFF37D67A, "绿色"), (0xFFFF4D4F, "红色"),
    ];

    /// <summary>歌词基础字号，DIP。</summary>
    public double FontSize { get; set; } = DefaultFontSize;

    /// <summary>仅在窗口最大化时应用的字号倍率。</summary>
    public double MaximizedFontScale { get; set; } = DefaultMaximizedFontScale;

    /// <summary>全屏歌词的横向对齐方式。</summary>
    public LyricsAlignment Alignment { get; set; } = LyricsAlignment.Left;

    /// <summary>已唱部分的高亮色，<c>0xAARRGGBB</c>；未唱部分固定白色半透明。</summary>
    public uint HighlightColorArgb { get; set; } = DefaultHighlightColor;

    /// <summary>未高亮歌词的不透明度，0.2–1；默认 0.38。</summary>
    /// <remarks>不跟随背景模式；亮背景上可调高，保证非当前行可读。</remarks>
    public double InactiveLineOpacity { get; set; } = DefaultInactiveLineOpacity;

    /// <summary>行与行之间的额外间距，DIP；0 表示只保留文本自身行高。</summary>
    public double LineGap { get; set; } = DefaultLineGap;

    /// <summary>
    /// 译文是否跟随原文同步扫色。默认开。
    /// </summary>
    /// <remarks>
    /// 关掉后译文仍按原文下方显示，但不再跟随演唱进度染色，保持未播放行的暗色。
    /// </remarks>
    public bool SyncTranslationHighlight { get; set; } = true;

    /// <summary>译文相对歌词字号的缩放，0.5–1；默认 0.72。</summary>
    public double TranslationFontScale { get; set; } = DefaultTranslationFontScale;

    /// <summary>译文与原文之间的间距，DIP；默认 6。</summary>
    public double TranslationLineGap { get; set; } = DefaultTranslationLineGap;

    /// <summary>
    /// 视口边缘模糊范围，占视口高度的比例，0–0.5；默认 0.3。
    /// </summary>
    /// <remarks>
    /// 歌词在视口中部保持清晰，越靠近上下边缘越模糊；0 表示不按边缘模糊。
    /// </remarks>
    public double EdgeBlurRatio { get; set; } = DefaultEdgeBlurRatio;

    /// <summary>全屏歌词页的整体布局样式；默认经典布局。</summary>
    public LyricsPageLayout PageLayout { get; set; } = LyricsPageLayout.Default;

    /// <summary>经典布局下是否显示底部音频频谱；默认开启。</summary>
    public bool ShowClassicSpectrum { get; set; } = true;

    /// <summary>经典布局下是否显示底部进度条；默认开启。</summary>
    public bool ShowClassicProgress { get; set; } = true;

    /// <summary>全屏态是否启用独立的全屏专用样式；默认开启。</summary>
    public bool UseFullscreenStyle { get; set; } = true;

    /// <summary>全屏专用样式左上角是否显示应用品牌标识；默认开启。</summary>
    public bool FullscreenShowLogo { get; set; } = true;

    /// <summary>全屏专用样式在静默时是否保持曲目信息与核心播控常驻显示；默认关闭（3 秒淡出）。</summary>
    public bool FullscreenKeepChromeVisible { get; set; }

    /// <summary>全屏专用样式是否强制居中歌词；默认开启，关闭则跟随窗口态对齐设置。</summary>
    public bool FullscreenCenterLyrics { get; set; } = true;

    /// <summary>全屏专用样式下的独立字号，DIP；默认 56。</summary>
    public double FullscreenFontSize { get; set; } = DefaultFullscreenFontSize;

    /// <summary>全屏专用样式下的独立行距，DIP；默认 24。</summary>
    public double FullscreenLineGap { get; set; } = DefaultLineGap;

    /// <summary>全屏专用样式下的独立水平偏移，占歌词区域宽度的百分比；默认 0。</summary>
    public double FullscreenHorizontalOffsetPercent { get; set; } = DefaultOffsetPercent;

    /// <summary>全屏专用样式下的独立垂直偏移，占歌词区域高度的百分比；默认 0。</summary>
    public double FullscreenVerticalOffsetPercent { get; set; } = DefaultOffsetPercent;

    /// <summary>全屏歌词页左侧封面的样式；默认方形封面。</summary>
    public LyricsCoverStyle CoverStyle { get; set; } = LyricsCoverStyle.Cover;

    /// <summary>全屏歌词页的背景来源；默认封面模糊。</summary>
    public LyricsBackgroundMode BackgroundMode { get; set; } = LyricsBackgroundMode.CoverBlur;

    /// <summary>封面模糊背景上叠加的黑色暗度，0–0.8；默认 0.4。</summary>
    public double CoverBlurDim { get; set; } = DefaultCoverBlurDim;

    /// <summary>封面模糊强度，DIP；默认 52。</summary>
    public double CoverBlurAmount { get; set; } = DefaultCoverBlurAmount;

    /// <summary>Mica 之上是否叠一层封面主色，避免暗色下纯黑。</summary>
    public bool MicaTintEnabled { get; set; } = true;

    /// <summary>流动渐变模式的固定配色预设；关闭跟随封面时生效。</summary>
    public FlowGradientPalette FlowPalette { get; set; } = FlowGradientPalette.Indigo;

    /// <summary>流动渐变是否跟随当前封面自动取色。</summary>
    public bool FlowPaletteAuto { get; set; } = true;

    /// <summary>
    /// 自定义背景图片的文件名，位于应用数据目录的 <c>backgrounds</c> 下。
    /// </summary>
    /// <remarks>只存文件名，不存绝对路径；换机器或改目录时不会失效。</remarks>
    public string BackgroundImageFile { get; set; } = string.Empty;

    /// <summary>自定义背景图片上叠加的黑色暗度，0–0.8；默认 0.6。</summary>
    public double BackgroundImageDim { get; set; } = DefaultBackgroundDim;

    /// <summary>自定义背景图片的模糊量，DIP；默认 8。</summary>
    public double BackgroundImageBlur { get; set; } = DefaultBackgroundBlur;

    /// <summary>自定义背景图片的水平裁剪中心，0–1；0.5 为居中。</summary>
    public double BackgroundImageFocusX { get; set; } = 0.5;

    /// <summary>自定义背景图片的垂直裁剪中心，0–1；0.5 为居中。</summary>
    public double BackgroundImageFocusY { get; set; } = 0.5;

    /// <summary>自定义背景图片在 cover 基础上的缩放，1–3；1 表示刚好铺满。</summary>
    public double BackgroundImageZoom { get; set; } = 1;

    /// <summary>纯色背景的颜色，<c>0xAARRGGBB</c>。</summary>
    public uint BackgroundColorArgb { get; set; } = DefaultBackgroundColor;

    /// <summary>自定义取色最近一次选的颜色，供预设行末尾的「自定义」圆点使用。</summary>
    public uint BackgroundCustomColorArgb { get; set; } = DefaultBackgroundColor;

    /// <summary>纯色背景是否跟随当前封面自动取色。</summary>
    public bool BackgroundColorAuto { get; set; }

    /// <summary>播放器外壳的颜色，<c>0xAARRGGBB</c>。</summary>
    public uint Mp3ShellColorArgb { get; set; } = DefaultMp3ShellColor;

    /// <summary>自定义外壳色最近一次选的颜色。</summary>
    public uint Mp3ShellCustomColorArgb { get; set; } = DefaultMp3ShellColor;

    /// <summary>播放器外壳是否跟随当前封面自动取色。</summary>
    public bool Mp3ShellColorAuto { get; set; }

    /// <summary>磁带机外壳的颜色，<c>0xAARRGGBB</c>；默认银灰。</summary>
    public uint CassetteShellColorArgb { get; set; } = DefaultCassetteShellColor;

    /// <summary>磁带机自定义外壳色最近一次选的颜色。</summary>
    public uint CassetteShellCustomColorArgb { get; set; } = DefaultCassetteShellColor;

    /// <summary>磁带机外壳是否跟随当前封面自动取色。</summary>
    public bool CassetteShellColorAuto { get; set; }

    /// <summary>
    /// 水平偏移，占歌词区域宽度的百分比；在对齐结果之上继续左右移动。
    /// </summary>
    public double HorizontalOffsetPercent { get; set; } = DefaultOffsetPercent;

    /// <summary>
    /// 垂直偏移，占歌词区域高度的百分比；正数向下移动。
    /// </summary>
    public double VerticalOffsetPercent { get; set; } = DefaultOffsetPercent;

    /// <summary>
    /// 歌词时间偏移（毫秒），-1000 到 +1000；正数表示歌词提前，负数表示延后。
    /// </summary>
    public int TimeOffsetMs { get; set; } = DefaultTimeOffsetMs;

    /// <summary>默认设置：显示译文、跟随系统字体、白色高亮。</summary>
    public static LyricsSettings Default { get; } = new();

    public static double NormalizeMaximizedFontScale(double scale) => double.IsFinite(scale)
        ? Math.Clamp(scale, MinimumMaximizedFontScale, MaximumMaximizedFontScale)
        : DefaultMaximizedFontScale;

    /// <summary>最大化时按基础字号计算，关闭放大时保留原值。</summary>
    public static double GetMaximizedFontSize(double fontSize, double scale)
    {
        // 用十进制保留百分比的精度，确保 50 的 115% 按 57.5 舍入。
        if (scale == 1) return fontSize;
        return (double)Math.Round((decimal)fontSize * (decimal)scale, MidpointRounding.AwayFromZero);
    }

    /// <summary>规范化字体名与数值范围。</summary>
    /// <remarks>
    /// 逐项夹取，不整份退回默认：某一项写坏了，不该把字体、对齐、颜色一起抹掉。
    /// 保留这个入口与其他设置同一个形状：新增需要夹取范围的偏好时不必改 store 的调用点。
    /// </remarks>
    public LyricsSettings Normalized() => this with
    {
        FontFamily = FontFamily?.Trim() ?? string.Empty,
        MiniPlayerFontFamily = MiniPlayerFontFamily?.Trim() ?? string.Empty,

        // 0 不是合法的字号，只可能来自旧文件缺字段，按默认处理。
        FontSize = double.IsFinite(FontSize) && FontSize > 0
            ? Math.Clamp(FontSize, MinimumFontSize, MaximumFontSize)
            : DefaultFontSize,

        MaximizedFontScale = NormalizeMaximizedFontScale(MaximizedFontScale),

        LineGap = double.IsFinite(LineGap)
            ? Math.Clamp(LineGap, MinimumLineGap, MaximumLineGap)
            : DefaultLineGap,

        TranslationFontScale = double.IsFinite(TranslationFontScale) && TranslationFontScale > 0
            ? Math.Clamp(TranslationFontScale, MinimumTranslationFontScale, MaximumTranslationFontScale)
            : DefaultTranslationFontScale,

        TranslationLineGap = double.IsFinite(TranslationLineGap)
            ? Math.Clamp(TranslationLineGap, MinimumTranslationLineGap, MaximumTranslationLineGap)
            : DefaultTranslationLineGap,

        EdgeBlurRatio = double.IsFinite(EdgeBlurRatio)
            ? Math.Clamp(EdgeBlurRatio, MinimumEdgeBlurRatio, MaximumEdgeBlurRatio)
            : DefaultEdgeBlurRatio,

        // 0 不是合法的未高亮不透明度，只可能来自旧文件缺字段。
        InactiveLineOpacity = double.IsFinite(InactiveLineOpacity) && InactiveLineOpacity > 0
            ? Math.Clamp(InactiveLineOpacity, MinimumInactiveLineOpacity, MaximumInactiveLineOpacity)
            : DefaultInactiveLineOpacity,

        // 0 不是合法的高亮色；其余颜色把 alpha 顶回不透明（色板不提供透明度）。
        HighlightColorArgb = HighlightColorArgb == 0
            ? DefaultHighlightColor
            : HighlightColorArgb | 0xFF000000,

        HorizontalOffsetPercent = double.IsFinite(HorizontalOffsetPercent)
            ? Math.Clamp(HorizontalOffsetPercent, MinimumHorizontalOffsetPercent, MaximumHorizontalOffsetPercent)
            : DefaultOffsetPercent,

        VerticalOffsetPercent = double.IsFinite(VerticalOffsetPercent)
            ? Math.Clamp(VerticalOffsetPercent, MinimumVerticalOffsetPercent, MaximumVerticalOffsetPercent)
            : DefaultOffsetPercent,

        TimeOffsetMs = Math.Clamp(TimeOffsetMs, MinimumTimeOffsetMs, MaximumTimeOffsetMs),

        Alignment = Enum.IsDefined(Alignment) ? Alignment : LyricsAlignment.Left,
        PageLayout = Enum.IsDefined(PageLayout) ? PageLayout : LyricsPageLayout.Default,
        FullscreenFontSize = double.IsFinite(FullscreenFontSize) && FullscreenFontSize > 0
            ? Math.Clamp(FullscreenFontSize, MinimumFullscreenFontSize, MaximumFullscreenFontSize)
            : DefaultFullscreenFontSize,
        FullscreenLineGap = double.IsFinite(FullscreenLineGap)
            ? Math.Clamp(FullscreenLineGap, MinimumLineGap, MaximumLineGap)
            : DefaultLineGap,
        FullscreenHorizontalOffsetPercent = double.IsFinite(FullscreenHorizontalOffsetPercent)
            ? Math.Clamp(FullscreenHorizontalOffsetPercent, MinimumHorizontalOffsetPercent, MaximumHorizontalOffsetPercent)
            : DefaultOffsetPercent,
        FullscreenVerticalOffsetPercent = double.IsFinite(FullscreenVerticalOffsetPercent)
            ? Math.Clamp(FullscreenVerticalOffsetPercent, MinimumVerticalOffsetPercent, MaximumVerticalOffsetPercent)
            : DefaultOffsetPercent,
        CoverStyle = Enum.IsDefined(CoverStyle) ? CoverStyle : LyricsCoverStyle.Cover,
        BackgroundMode = Enum.IsDefined(BackgroundMode) ? BackgroundMode : LyricsBackgroundMode.CoverBlur,
        FlowPalette = Enum.IsDefined(FlowPalette) && FlowPalette != FlowGradientPalette.Cover
            ? FlowPalette
            : FlowGradientPalette.Indigo,
        FlowPaletteAuto = FlowPaletteAuto,

        CoverBlurDim = double.IsFinite(CoverBlurDim)
            ? Math.Clamp(CoverBlurDim, MinimumCoverBlurDim, MaximumCoverBlurDim)
            : DefaultCoverBlurDim,

        CoverBlurAmount = double.IsFinite(CoverBlurAmount)
            ? Math.Clamp(CoverBlurAmount, MinimumCoverBlurAmount, MaximumCoverBlurAmount)
            : DefaultCoverBlurAmount,

        // 只保留文件名，拒绝目录穿越；空串表示还没选图片。
        BackgroundImageFile = string.IsNullOrWhiteSpace(BackgroundImageFile)
            ? string.Empty
            : Path.GetFileName(BackgroundImageFile.Trim()),

        BackgroundImageDim = double.IsFinite(BackgroundImageDim)
            ? Math.Clamp(BackgroundImageDim, MinimumBackgroundDim, MaximumBackgroundDim)
            : DefaultBackgroundDim,

        BackgroundImageBlur = double.IsFinite(BackgroundImageBlur)
            ? Math.Clamp(BackgroundImageBlur, MinimumBackgroundBlur, MaximumBackgroundBlur)
            : DefaultBackgroundBlur,

        BackgroundImageFocusX = double.IsFinite(BackgroundImageFocusX)
            ? Math.Clamp(BackgroundImageFocusX, 0, 1)
            : 0.5,

        BackgroundImageFocusY = double.IsFinite(BackgroundImageFocusY)
            ? Math.Clamp(BackgroundImageFocusY, 0, 1)
            : 0.5,

        BackgroundImageZoom = double.IsFinite(BackgroundImageZoom)
            ? Math.Clamp(BackgroundImageZoom, 1, 3)
            : 1,

        // 0 不是合法颜色；纯色背景不提供透明度，统一顶回不透明。
        BackgroundColorArgb = BackgroundColorArgb == 0
            ? DefaultBackgroundColor
            : BackgroundColorArgb | 0xFF000000,

        BackgroundCustomColorArgb = BackgroundCustomColorArgb == 0
            ? DefaultBackgroundColor
            : BackgroundCustomColorArgb | 0xFF000000,

        // 外壳颜色同样只接受不透明值。
        Mp3ShellColorArgb = Mp3ShellColorArgb == 0
            ? DefaultMp3ShellColor
            : Mp3ShellColorArgb | 0xFF000000,

        Mp3ShellCustomColorArgb = Mp3ShellCustomColorArgb == 0
            ? DefaultMp3ShellColor
            : Mp3ShellCustomColorArgb | 0xFF000000,

        CassetteShellColorArgb = CassetteShellColorArgb == 0
            ? DefaultCassetteShellColor
            : CassetteShellColorArgb | 0xFF000000,

        CassetteShellCustomColorArgb = CassetteShellCustomColorArgb == 0
            ? DefaultCassetteShellColor
            : CassetteShellCustomColorArgb | 0xFF000000,
    };
}
