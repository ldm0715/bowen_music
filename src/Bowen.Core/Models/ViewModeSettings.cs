namespace Bowen.Core.Models;

/// <summary>
/// 列表页的显示偏好：封面卡片 / 行列表，以及曲目列表右下角快捷操作栏的排列方向。
/// </summary>
/// <remarks>
/// <para>
/// 「封面卡片还是行列表」管的是**所有「一屏多条封面、靠封面认东西」的地方**：
/// 搜索结果的歌单 / 专辑 / 歌手三个页签，以及「收藏的专辑」「收藏的歌单」两页。
/// 行列表看得快、封面网格认得准，各有各的用处。
/// 曲目表格（单曲、歌单详情、专辑详情那些）不受这个开关影响。
/// </para>
/// <para>
/// <b>全局共用一份</b>，不按页面各记一份：它是「这个人习惯怎么看东西」，
/// 不是「专辑这一类结果天生该怎么排」。按页面分开的话，用户在一处切了卡片、
/// 换一处又是列表，只会觉得这个开关没生效。
/// </para>
/// </remarks>
public sealed record ViewModeSettings
{
    /// <summary>
    /// 是否用封面卡片而不是行列表。
    /// </summary>
    /// <remarks>
    /// <b>默认关（行列表）。</b> 卡片是后加的形态，默认停在原来那一套上，
    /// 老用户升级上来不会一打开就觉得列表变了样。
    /// </remarks>
    public bool UseGrid { get; set; }

    /// <summary>
    /// 歌曲列表右下角快捷操作栏（回到顶部 / 定位当前播放歌曲）的排列方向。
    /// </summary>
    /// <remarks>
    /// <b>默认竖排。</b> 竖排只占一颗按钮的宽度，对列表内容的横向遮挡更少；
    /// 横排更矮，适合窗口下方空间紧张的场景。
    /// </remarks>
    public QuickActionsLayout QuickActionsLayout { get; set; } = QuickActionsLayout.Vertical;

    /// <summary>
    /// 歌单与专辑详情页顶部信息栏是否收起为紧凑态。
    /// 默认 true（紧凑态），页面内切换时自动持久化记住上次状态。
    /// </summary>
    public bool CompactDetailHeader { get; set; } = true;

    /// <summary>默认设置：行列表、快捷操作栏竖排、详情页信息栏紧凑态。</summary>
    public static ViewModeSettings Default { get; } = new();

    /// <summary>
    /// 把越界的值收进合法范围。
    /// </summary>
    /// <remarks>
    /// 布尔项没有可越界的取值，只有排列方向需要挡一手手改坏文件或降级写入的枚举值。
    /// </remarks>
    public ViewModeSettings Normalized() => this with
    {
        QuickActionsLayout = Enum.IsDefined(QuickActionsLayout)
            ? QuickActionsLayout
            : QuickActionsLayout.Vertical,
    };
}
