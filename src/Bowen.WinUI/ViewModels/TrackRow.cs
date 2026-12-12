using System.Globalization;
using Bowen.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace Bowen.WinUI.ViewModels;

/// <summary>
/// 曲目列表里的一行。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么要有这一层包装</b>：<c>ListView</c> 的 <c>DataTemplate</c> 拿不到 item 的下标，
/// 所以要显示「第几首」，序号必须以数据的形式跟着走 —— 仓库里已有的 <c>RankedTrack</c>
/// 出于同一个理由存在。此外「正在播放」高亮也需要一个随外部状态变化的可绑定属性。
/// </para>
/// <para>
/// <b>为什么显示字段是铺开的、而不是直接公开一个 Track 属性</b>：
/// XAML 类型信息生成器会为数据类型的每个公开属性生成 <c>new 该类型()</c>
/// （生成代码里能看到 <c>Activate_48_Track() { return new Track(); }</c>）。
/// 而 <see cref="Track"/> 是带 <c>required</c> 成员的领域模型，不允许空构造 ——
/// 公开它会让整个项目编不过。所以原始曲目留成 <c>internal</c>，显示用到的字段铺开。
/// </para>
/// <para>
/// 属性一律是普通的 <c>get; set;</c>，不用 <c>required</c> / <c>init</c>：
/// 生成器要给它生成 setter，<c>init</c> 会让那行生成代码编不过（CS8852）。
/// </para>
/// <para>
/// 序号列是四态互斥的：<b>多选 → 复选框；正在播放 → 起伏条；鼠标悬停 → 播放键；其余 → 序号</b>。
/// 都由本类算，绑定方不必自己拼条件；起伏条自己管显隐（见 <c>Controls/PlayingBars</c>）。
/// <b>多选态排在最前面</b>：勾选过程中看到起伏条或播放键会让人以为点错了。
/// </para>
/// <para>
/// 行尾的「更多」按钮同样由本类算：<b>悬停或菜单开着时可见</b>，见 <see cref="MoreVisibility"/>。
/// </para>
/// </remarks>
public sealed partial class TrackRow : ObservableObject
{
    /// <summary>这一行对应的原始曲目。<b>不给 XAML 用</b>，理由见类型说明。</summary>
    internal Track Source { get; set; } = null!;

    /// <summary>从 1 开始的序号（榜单里是名次）。超过 99 时自然变成三位，不截断。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OrdinalText))]
    public partial int Ordinal { get; set; }

    /// <summary>
    /// 序号是否补零成两位数。
    /// </summary>
    /// <remarks>
    /// 曲目列表补零（<c>01</c> <c>02</c>）让列宽稳定；<b>榜单的名次不补零</b> ——
    /// 「第 1 名」写成 <c>01</c> 是错的。两种列表共用这个控件，所以由数据源决定。
    /// </remarks>
    public bool PadOrdinal { get; set; } = true;

    public string OrdinalText => PadOrdinal
        ? Ordinal.ToString("D2", CultureInfo.InvariantCulture)
        : Ordinal.ToString(CultureInfo.InvariantCulture);

    public string Title => Source.Title;

    public string ArtistText => Source.ArtistText;

    /// <summary>行内那格显示的艺人串。超过两位时压缩成「首位 等 N 人」。</summary>
    public string ArtistDisplayText => Formats.ArtistDisplayText(ArtistText, Source.Artists);

    /// <summary>压缩过才给完整名单做 ToolTip；没压缩时是 <c>null</c>。</summary>
    public string? ArtistToolTip => Formats.ArtistToolTip(ArtistText, Source.Artists);

    /// <summary>
    /// 专辑名。**不在这里按字数截断**：截断交给列的宽度与 <c>MarqueeText</c>，
    /// 悬停时才能滚出完整名称（此前 12 字符硬截断会先丢掉后半段，滚动也看不回来）。
    /// </summary>
    public string AlbumName => Source.AlbumName ?? "";

    public Uri? CoverImage => Source.CoverImage;

    /// <summary>这首歌当前没有可播音源（下架 / 版权失效）。</summary>
    public bool IsUnavailable => Source.IsUnavailable;

    /// <summary>
    /// 不可播行的内容不透明度。
    /// </summary>
    /// <remarks>
    /// 只调内容层，不调整行：整行变淡会连悬停高亮和定位闪烁一起压暗，
    /// 看起来像「这一行坏了」而不是「这首歌暂时不能播」。
    /// </remarks>
    public double ContentOpacity => IsUnavailable ? 0.45 : 1.0;

    // ── 付费：显示逻辑收口在 Formats，这里只做转发 ──

    public Visibility PayLabelVisibility => Formats.PayLabelVisibility(Source.RequiresVip, Source.RequiresPurchase);

    public string PayLabel => Formats.PayLabel(Source.RequiresVip, Source.RequiresPurchase);

    public string DurationText => Formats.Duration(Source.Duration);

    /// <summary>
    /// 右侧附加列的自定义文案（例如「本周最爱」里的播放次数）。
    /// 不设时默认显示曲目时长 <see cref="DurationText"/>。
    /// </summary>
    public string? TrailingText { get; set; }

    /// <summary>右侧附加列实际显示的文案：优先 <see cref="TrailingText"/>，否则为时长。</summary>
    public string RightColumnText => TrailingText ?? DurationText;

    // ── MV：有 MV 才显示那颗角标 ──

    /// <remarks>
    /// 判据在 <c>Track.HasMv</c>（<c>isMv == 1 || vid &gt; 0</c>）—— 只看 <c>isMv</c>
    /// 会让搜索结果里的 MV 全漏掉，见 <c>reverse/findings/15-mv.md</c> §4。
    /// </remarks>
    public Visibility MvLabelVisibility => Formats.Visible(Source.HasMv);

    // ── 行状态 ──────────────────────────────────────────────────────────────

    /// <summary>鼠标是否在这一行上。由行的 <c>PointerEntered</c> / <c>PointerExited</c> 驱动。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IndexVisibility), nameof(PlayGlyphVisibility),
        nameof(MoreVisibility), nameof(RowHighlightVisibility))]
    public partial bool IsPointerOver { get; set; }

    /// <summary>
    /// 这一行的「更多」菜单是不是开着。
    /// </summary>
    /// <remarks>
    /// <b>没有这个状态位，菜单一打开就会自己关掉</b>：菜单在 <c>Popup</c> 里，鼠标移进去的瞬间
    /// 行收到 <c>PointerExited</c>、<see cref="IsPointerOver"/> 变回 <c>false</c>，按钮随之折叠，
    /// 而按钮折叠会把它的 Flyout 一起带走。症状是「点了没反应」，光看代码很难发现。
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoreVisibility), nameof(RowHighlightVisibility))]
    public partial bool IsMenuOpen { get; set; }

    /// <summary>这一行是不是当前正在播放的那首。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IndexVisibility), nameof(PlayGlyphVisibility), nameof(ShowPlayingBars))]
    public partial bool IsCurrent { get; set; }

    /// <summary>
    /// 列表是不是处在多选态。
    /// </summary>
    /// <remarks>
    /// 由 <c>TrackListView</c> 在切换多选时统一下发到每一行 —— 行自己不知道列表的状态。
    /// <b>它不是容器状态而是行状态</b>，这样虚拟化回收时不用做任何事：容器去装另一行时
    /// <c>x:Bind</c> 自然重读那一行的值。
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IndexVisibility), nameof(PlayGlyphVisibility),
        nameof(MoreVisibility), nameof(SelectionCheckVisibility), nameof(ShowPlayingBars),
        nameof(CanOpenArtist), nameof(CanOpenAlbum))]
    public partial bool IsSelectionMode { get; set; }

    /// <summary>多选态下这一行有没有被勾上。</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>列表是不是处在排序态。排在多选态之前，显示拖拽手柄与快捷移动入口。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IndexVisibility), nameof(PlayGlyphVisibility),
        nameof(MoreVisibility), nameof(SelectionCheckVisibility), nameof(ShowPlayingBars),
        nameof(ReorderHandleVisibility), nameof(ReorderActionsVisibility),
        nameof(CanOpenArtist), nameof(CanOpenAlbum))]
    public partial bool IsReordering { get; set; }

    // 起伏条的显隐不在这里：它是 Controls/PlayingBars，自己按传来的布尔值管显隐，
    // 行模板绑 ShowPlayingBars。多算一个 Visibility 反而多一处要同步的状态。

    /// <summary>起伏条要不要出现。排序态与多选态下让位。</summary>
    public bool ShowPlayingBars => IsCurrent && !IsSelectionMode && !IsReordering;

    public Visibility PlayGlyphVisibility => Vis(!IsReordering && !IsSelectionMode && !IsCurrent && IsPointerOver);

    public Visibility IndexVisibility => Vis(!IsReordering && !IsSelectionMode && !IsCurrent && !IsPointerOver);

    /// <summary>行尾「更多」按钮：悬停或菜单开着时可见，<b>排序态与多选态一律收起</b>。</summary>
    /// <remarks>
    /// <b>无音源行也收起</b>：菜单里的播放入口点了只会失败，留着等于给用户挖坑。
    /// </remarks>
    public Visibility MoreVisibility => Vis(!IsReordering && !IsSelectionMode && !IsUnavailable && (IsPointerOver || IsMenuOpen));

    /// <summary>
    /// 行高亮底：菜单打开且指针已离开本行时显示，替代 <c>ListViewItem</c> 的悬停底。
    /// </summary>
    /// <remarks>
    /// 菜单在 <c>Popup</c> 里，指针一移进去本行就收到 <c>PointerExited</c>，原生的悬停底随之消失；
    /// 没有这一层，用户会忘记菜单属于哪一行。指针仍在行上时交给原生悬停底，
    /// 否则两层同色叠加会明显发深。
    /// </remarks>
    public Visibility RowHighlightVisibility => Vis(IsMenuOpen && !IsPointerOver);

    /// <summary>多选态下的勾选框。</summary>
    public Visibility SelectionCheckVisibility => Vis(!IsReordering && IsSelectionMode);

    /// <summary>排序态下左侧的拖拽手柄。</summary>
    public Visibility ReorderHandleVisibility => Vis(IsReordering);

    /// <summary>排序态下行尾的快捷移动按钮（置顶 / 上移 / 下移 / 置底）。</summary>
    public Visibility ReorderActionsVisibility => Vis(IsReordering);

    // ── 行内跳转：名字能不能点开 ────────────────────────────────────────────

    /// <summary>
    /// 行里的歌手名能不能点开。与播放条第二行那一段是同一个入口。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>多选态排在最前</b>：那时点行是勾选，行里不该再开第二个入口 ——
    /// 与「更多」按钮在多选态收起是同一口径。
    /// </para>
    /// <para>
    /// <b>判据只看名字非空</b>，不在这里查有没有有效 id：那件事交给
    /// <c>TrackActionsViewModel.OpenArtistAsync</c> 的降级链条去辨
    /// （<c>Artists</c> → 详情补查 → 按 <c>&amp;</c> 拆串）。拆出来的候选一律没有 id，
    /// 于是最坏也只是弹出几格点不动的卡片，绝不会跳错人。
    /// </para>
    /// </remarks>
    public bool CanOpenArtist => !IsReordering && !IsSelectionMode && ArtistText.Length > 0;

    /// <summary>
    /// 行里的专辑名能不能点开。
    /// </summary>
    /// <remarks>
    /// <c>AlbumId == 0</c> 表示服务端没给这个字段（本地历史重建的曲目就是这样），跳不过去 ——
    /// 与播放条第二行、曲目菜单里「查看专辑」灰掉用的是同一个判据。
    /// 名称为空时同样不给点：那会变成一段点得到的空白。
    /// </remarks>
    public bool CanOpenAlbum => !IsReordering && !IsSelectionMode && Source.AlbumId > 0 && AlbumName.Length > 0;

    private static Visibility Vis(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
}
