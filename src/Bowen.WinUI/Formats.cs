using System.Globalization;
using Bowen.Core.Models;
using Bowen.WinUI.Controls;
using Bowen.WinUI.Media;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Bowen.WinUI;

/// <summary>
/// XAML 里用到的显示格式化。<c>x:Bind</c> 支持函数绑定，所以不必为每种格式写一个转换器。
/// </summary>
public static class Formats
{
    /// <summary>秒数版本的时长格式化，供绑定到 <c>double</c> 属性的场合使用。</summary>
    public static string Seconds(double seconds) => Duration(TimeSpan.FromSeconds(seconds));

    /// <summary>百分数。音量这类 0–100 的值用它显示。</summary>
    public static string Percent(double value) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Round(value):0}%");

    /// <summary>音效总开关左侧的状态字。</summary>
    public static string OnOff(bool value) => value ? "开" : "关";

    /// <summary>
    /// 播放条上曲名的最大宽度：信息块总宽减去右侧会占位的徽标。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 曲名与徽标放在同一个横向 <see cref="StackPanel"/> 里，徽标才会<b>紧跟曲名</b> ——
    /// 放在 <c>*</c>/<c>Auto</c> 两列的 <c>Grid</c> 里时，<c>*</c> 那一列会吃掉所有剩余宽度，
    /// 徽标就永远钉在最右边界，曲名一短它就飘开。
    /// </para>
    /// <para>
    /// 代价是横向 <c>StackPanel</c> 不约束子元素宽度，长曲名会把徽标顶出信息块 ——
    /// 所以曲名必须自己带 <c>MaxWidth</c>，而它取决于当前显示了几个徽标。
    /// </para>
    /// <para>
    /// <b>徽标宽度是按字号 11 + 左右内边距 6 估的</b>，改徽标样式时要一起改，否则又会被顶出去。
    /// </para>
    /// </remarks>
    /// <param name="rowColumnWidth">
    /// 播放条那一行**左栏**的实际宽度（<c>PlayerBar.xaml</c> 里
    /// <c>TransportRow.ColumnDefinitions[0].ActualWidth</c>）。
    /// </param>
    /// <remarks>
    /// <para>
    /// ★ <b>入参不能是信息块自己的宽度。</b> 信息块是内容自适应的
    /// （<c>HorizontalAlignment="Left"</c>，徽标才会紧跟曲名），它的宽度反过来取决于曲名被限到多宽 ——
    /// 拿它当上限就成了循环：首轮测量时是 0，落在下面的下限上之后再涨不回来。
    /// 曾经因此把**每一首歌名**都卡在 4 个字（2026-10-04 发现）。
    /// 左栏宽度由窗口决定、与内容无关，用它才稳定。
    /// </para>
    /// <para>
    /// 徽标宽度按「字号 11 + 左右内边距 6」估（见 <c>PlayerBar.xaml</c> 里那两个 Border）；
    /// <c>PlayerInfoBlockChrome</c> 那几项同理，改 <c>PlayerBar.xaml</c> 时要一起改。
    /// </para>
    /// </remarks>
    public static double PlayerTitleMaxWidth(double rowColumnWidth, bool hasAuditionBadge, bool hasPayBadge)
    {
        // 徽标宽度是按「字号 11 + 左右内边距 6」估的（见 PlayerBar.xaml 里那两个 Border），
        // 改徽标样式时要一起改，否则又会被顶出去。
        const double badge = 36;

        var used = hasAuditionBadge || hasPayBadge ? PlayerBadgeSpacing : 0;

        if (hasAuditionBadge)
        {
            used += badge;
        }

        if (hasPayBadge)
        {
            used += hasAuditionBadge ? badge + PlayerBadgeSpacing : badge;
        }

        var infoBlock = Math.Min(PlayerInfoBlockMaxWidth, rowColumnWidth) - PlayerInfoBlockChrome;
        return Math.Max(60, infoBlock - used);
    }

    /// <summary>信息块能占的最大宽度。与 <c>PlayerBar.xaml</c> 里 <c>TrackInfoGroup.MaxWidth</c> 一致。</summary>
    public static double PlayerInfoBlockMaxWidth => 376;

    /// <summary>
    /// 信息块里除曲名之外的固定占位：封面 48 + 两段列间距 12×2 + 收藏/分享各 32 + 间距 4。
    /// </summary>
    /// <remarks>
    /// 这几项都写在 <c>PlayerBar.xaml</c> 里，改那边时要一起改 —— 数值估错的表现是
    /// 曲名把徽标或统计按钮顶出去。
    /// </remarks>
    private const double PlayerInfoBlockChrome = 48 + 12 + 12 + 32 + 32 + 4;

    /// <summary>
    /// 歌词页标题行曲名的最大宽度：标题行可用宽度减去付费徽标与行内间距。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="PlayerTitleMaxWidth"/> 同一个理由 —— 标题与徽标在横向
    /// <see cref="StackPanel"/> 里才会紧贴，代价是 StackPanel 不约束子元素宽度，
    /// 所以曲名必须自己带上限，否则长标题会把徽标顶出屏幕。
    /// <b>徽标宽度按字号 10 + 左右内边距 6 + 边框估</b>，改徽标样式时要一起改。
    /// </remarks>
    public static double LyricsHeadingMaxWidth(double availableWidth, bool hasPayBadge)
    {
        const double badge = 52;
        const double spacing = 8;

        var reserved = hasPayBadge ? badge + spacing : 0;
        return Math.Max(160, availableWidth - reserved);
    }

    /// <summary>
    /// 曲目行里歌名之后那两个角标占掉的宽度，配 <c>Controls/TitleClamp</c> 用来算歌名的宽度上限。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 与 <see cref="PlayerTitleMaxWidth"/> 同一个理由 —— 歌名与角标在横向
    /// <see cref="StackPanel"/> 里才会紧贴，代价是 StackPanel 不约束子元素宽度，
    /// 所以歌名必须自己带上限，否则长歌名会把角标顶出列宽、被裁掉一截
    /// （表现是 MV 角标的 V 少一块）。
    /// </para>
    /// <para>
    /// <b>角标宽度按「字号 11 + 左右内边距 6」估，间距取自那个 StackPanel 的 <c>Spacing</c>，
    /// 改 <c>TrackListView.xaml</c> / <c>SearchPage.xaml</c> 里的角标样式时要一起改。</b>
    /// 取的是两个角标里更宽的那个（「付费」是两枚汉字，宽于 "VIP" 与 "MV"），
    /// 所以按数量线性相加即可 —— 少留一点只是歌名早一点省略，多留会重演截断。
    /// </para>
    /// </remarks>
    public static double BadgeReserve(Visibility payBadge, Visibility mvBadge)
    {
        var count = (payBadge == Visibility.Visible ? 1 : 0) + (mvBadge == Visibility.Visible ? 1 : 0);

        // 间距按「每枚角标一个」算：角标紧跟在歌名后面，第一个角标也占一段。
        return count == 0 ? 0 : count * (RowBadgeWidth + RowBadgeSpacing);
    }

    /// <summary>只有付费角标时的预留宽度（发现页单曲行进 <see cref="BadgeReserve"/>）。</summary>
    public static double PayBadgeReserve(bool requiresVip, bool requiresPurchase)
        => BadgeReserve(PayLabelVisibility(requiresVip, requiresPurchase), Visibility.Collapsed);

    /// <summary>曲目行角标的估宽。两处模板里的 <c>Padding="6,1"</c> + 字号 11 撑出来就是这个量级。</summary>
    private const double RowBadgeWidth = 36;

    /// <summary>曲目行歌名与角标、以及角标彼此之间的间距。与那两处模板里 <c>Spacing="6"</c> 一致。</summary>
    private const double RowBadgeSpacing = 6;

    /// <summary>播放条信息块的常规宽度。窄窗口会缩短，曲名按当前宽度为徽标留位。</summary>
    public static double PlayerInfoBlockWidth => 220;

    /// <summary>
    /// 播放条上曲名与徽标之间的间距。<c>PlayerBar.xaml</c> 里那个 <c>Spacing</c> 绑的就是它。
    /// </summary>
    public static double PlayerBadgeSpacing => 6;

    /// <summary>时长。一小时以内用 <c>m:ss</c>，超过用 <c>h:mm:ss</c>。</summary>
    public static string Duration(TimeSpan value) =>
        value.TotalHours >= 1
            ? value.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : value.ToString(@"m\:ss", CultureInfo.InvariantCulture);

    /// <summary>播放条音质按钮：尚未获取实际音质时显示入口名称。</summary>
    public static string PlayerQualityLabel(string quality) =>
        string.IsNullOrWhiteSpace(quality) ? "音质" : quality;

    /// <summary>专辑条目右侧的曲目数。0 时留空 —— 「0 首」在列表里只是噪音。</summary>
    public static string AlbumCount(int count) => count > 0 ? $"{count} 首" : "";

    /// <summary>分类卡角标里的专辑数。同样是 0 留空。</summary>
    public static string AlbumTotal(int count) => count > 0 ? $"{count} 张" : "";

    /// <summary>
    /// 曲目列表工具栏左上的计数。0 时留空 —— 「共 0 首」在空列表上只是噪音，
    /// 那种情况该显示的是空列表说明（各页自己的 <c>StatusText</c>）。
    /// </summary>
    public static string TrackCount(int count) => count > 0 ? $"共 {count} 首" : "";

    /// <summary>
    /// 搜索结果页「歌单 / 专辑 / 歌手」工具栏左上的计数：「共 N 位歌手」这类。0 时留空，理由同
    /// <see cref="TrackCount"/>。
    /// </summary>
    /// <remarks>
    /// <b>单位由调用方给</b>：三个页签各报各的（个歌单 / 张专辑 / 位歌手），而工具栏只有一条 ——
    /// 换页签时换的是单位，不是再摆一条控件。
    /// </remarks>
    public static string ResultCount(int count, string unit) => count > 0 ? $"共 {count} {unit}" : "";

    /// <summary>
    /// 封面右下角那个角标要不要显示。
    /// </summary>
    /// <remarks>
    /// 数为 0 表示这个来源没给这个字段（不是「这张专辑是空的」），
    /// 那时连角标本身都不该出现 —— 只让文字留空的话，封面上会浮一个空的胶囊。
    /// 曲目数与专辑数共用这一条判据，两处角标长得一样、隐现也该一样。
    /// </remarks>
    public static Visibility HasTracks(int count) => Visible(count > 0);

    /// <summary>
    /// 付费标识文案。
    /// </summary>
    /// <remarks>
    /// <b>只是服务端标记的展示</b>，不代表当前账号一定播不了 —— 权限永远由 checkRight 裁决。
    /// </remarks>
    public static string PayLabel(bool requiresVip, bool requiresPurchase) =>
        requiresVip ? "VIP" : requiresPurchase ? "付费" : "";

    /// <summary>
    /// 付费标识该不该显示。
    /// </summary>
    /// <remarks>
    /// 直接返回 <see cref="Visibility"/> 而不是 <c>bool</c>：
    /// <b><c>x:Bind</c> 的函数绑定不接受 <c>Converter</c></b>（只有属性绑定接受），
    /// 返回 bool 会报 WMC1121「return type Boolean must match binding target type Visibility」。
    /// </remarks>
    public static Visibility PayLabelVisibility(bool requiresVip, bool requiresPurchase) =>
        requiresVip || requiresPurchase ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// <c>bool</c> 转 <see cref="Visibility"/>。
    /// </summary>
    /// <remarks>
    /// 有了它就不必为每个布尔可见性都在 XAML 里挂转换器资源 ——
    /// 而且函数绑定不接受 <c>Converter</c>，转换器写法在这里根本用不了。
    /// </remarks>
    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// 两个条件同时成立才可见。
    /// </summary>
    /// <remarks>
    /// <b>给「当前是哪个页签」与「列表还是网格」这两个开关叠加用。</b>
    /// <c>x:Bind</c> 的函数绑定**不支持函数套函数**（见 <see cref="IconPaths"/>），
    /// 所以两态叠加必须有一个单层入口，写不出 <c>Visible(IsArtistTab &amp;&amp; IsGrid)</c>。
    /// </remarks>
    public static Visibility VisibleBoth(bool first, bool second) => Visible(first && second);

    /// <summary>
    /// 播放条第二行：<c>歌手 · 专辑</c>。
    /// </summary>
    /// <remarks>
    /// <b>2026-10-05 起不再拼字符串</b>：那一行拆成了两段可点的内联链接，内容在
    /// <c>PlayerBar.UpdateArtistLine</c> 里按曲目重建。当年拼成一个字符串的理由仍然成立
    /// ——「横向 <c>StackPanel</c> 不约束子元素宽度，分了家的文本没法省略号截断」——
    /// 所以新写法依旧把三段放进**同一个 <c>TextBlock</c>**，只是由 code-behind 添进去。
    /// </remarks>

    /// <summary>
    /// 封面地址转图片源。
    /// </summary>
    /// <remarks>
    /// 同样是为了绕开 <c>x:Bind</c> 的限制：<c>Uri</c> 不能直接绑到 <see cref="ImageSource"/>（WMC1121）。
    /// 返回 <c>null</c> 时 Image 是空的，外层 Border 的底色会露出来。
    /// </remarks>
    public static ImageSource? CoverSource(Uri? uri) => CoverImageCache.Get(uri, 256);
    public static ImageSource? RowCoverSource(Uri? uri) => CoverImageCache.Get(uri, 128);

    public static string ArtistCoverKey(long id) => id > 0 ? $"artist:{id}" : "";
    public static string PlaylistCoverKey(long id) => id > 0 ? $"playlist:{id}" : "";
    public static string AlbumCoverKey(long id) => id > 0 ? $"album:{id}" : "";
    public static string TrackCoverKey(long? id) => id is > 0 ? $"track:{id}" : "";
    public static string HomePlaylistCoverKey(Playlist? playlist) => PlaylistCoverKey(playlist?.Id ?? 0);

    /// <summary>一个榜的封面身份，用于排行榜页到榜详情页的共享封面往返。</summary>
    public static string BangCoverKey(long id) => id > 0 ? $"bang:{id}" : "";

    /// <summary>
    /// 乐库一个大类的封面身份，用于乐库首页到分类页的共享封面往返。
    /// </summary>
    /// <remarks>
    /// 分类 id 是字符串（形如 <c>"2005"</c>），不是数字，所以不能沿用其他 Key 的
    /// <c>id &gt; 0</c> 判空。两处用的是同一个模型字段（<c>MusicCategoryGroup.CoverImage</c>），
    /// 因此首页卡片与分类页页头能对上同一张封面。
    /// </remarks>
    public static string CategoryCoverKey(string? id) => string.IsNullOrEmpty(id) ? "" : $"category:{id}";

    public static Visibility CommentImageVisibility(Uri? uri) => Visible(uri is not null);
    public static Visibility CommentRepliesVisibility(long count) => Visible(count > 0);
    public static string CommentCount(long count) => count.ToString("N0", CultureInfo.CurrentCulture);
    public static string CommentReplies(long count) => $"{CommentCount(count)} 条回复";
    public static string CommentMetadata(string time, string location) => string.IsNullOrWhiteSpace(location)
        ? time : string.IsNullOrWhiteSpace(time) ? $"IP 属地：{location}" : $"{time} · {location}";

    /// <summary>评论正文折叠时最多占的行数。</summary>
    /// <remarks>
    /// 折叠是为了省掉长评论的纵向占位，行数按面板常用宽度下的观感取：5 行足够看出这条在说什么，
    /// 又不至于两三条就撑满一屏。面板宽度改了要连这个一起看。
    /// </remarks>
    public const int CommentCollapsedLines = 5;

    /// <summary>评论正文的最大行数。展开时给 0，<c>MaxLines=0</c> 在 WinUI 里表示不限行数。</summary>
    public static int CommentContentMaxLines(bool expanded) => expanded ? 0 : CommentCollapsedLines;

    /// <summary>评论正文的截断方式。折叠时以省略号收尾，展开时关掉。</summary>
    /// <remarks>
    /// 与 <see cref="CommentContentMaxLines"/> 必须成对切换：只给 <c>MaxLines</c> 会把文字硬切，
    /// 连省略号都没有，看着像渲染出了问题。
    /// </remarks>
    public static TextTrimming CommentContentTrimming(bool expanded) =>
        expanded ? TextTrimming.None : TextTrimming.CharacterEllipsis;

    /// <summary>
    /// 「查看」按钮的可见性：只有主评论、确实有回复、且不是详情页顶部那一条时才给入口。
    /// </summary>
    /// <remarks>
    /// 回复自己不再挂「查看」；详情页顶部那一条下方就是回复列表，头部再来一个入口是重复的。
    /// </remarks>
    public static Visibility CommentDetailVisibility(bool reply, long replyCount, bool isThreadRoot) =>
        Visible(!reply && !isThreadRoot && replyCount > 0);

    /// <summary>
    /// 「N 条回复」那行报数要不要露出来。
    /// </summary>
    /// <remarks>
    /// 只是展示，不是入口 —— 回复本身在详情页里平铺，报了数也没地方可点。
    /// </remarks>
    public static Visibility CommentReplyCountVisibility(bool reply, long replyCount) =>
        Visible(!reply && replyCount > 0);

    /// <summary>
    /// 「回复」按钮要不要露出来。
    /// </summary>
    /// <remarks>
    /// 有回复的主评论把这一侧让给「查看」，其余情况都必须留着 —— <b>回复自己也要留</b>，
    /// 否则「回复某条回复」就没有入口了。
    /// </remarks>
    public static Visibility CommentReplyActionVisibility(bool reply, long replyCount) =>
        Visible(reply || replyCount == 0);
    public static string CommentReplyHeading(long count) => $"全部回复 · {count:N0}";
    public static Visibility VisibleWhenFalse(bool value) => Visible(!value);

    /// <summary>详情页封面边长：紧凑态 52，展开态 150。</summary>
    public static double DetailCoverSize(bool compact) => compact ? 52 : 150;

    /// <summary>详情页曲目工具栏上边距：紧凑态收紧，展开态保留原有呼吸间距。</summary>
    public static Thickness DetailToolbarMargin(bool compact) =>
        compact ? new Thickness(0, 8, 0, 6) : new Thickness(0, 16, 0, 8);

    /// <summary>紧凑态副标题拼接：创建者（可选）与曲目数用中点分隔。</summary>
    public static string CompactHeaderSummary(string creatorName, string countText)
    {
        var hasCreator = !string.IsNullOrWhiteSpace(creatorName);
        var hasCount = !string.IsNullOrWhiteSpace(countText);
        if (hasCreator && hasCount) return $"{creatorName} · {countText}";
        if (hasCreator) return creatorName;
        return countText ?? "";
    }

    /// <summary>
    /// 歌手页头部那一行：<c>484w8+ 粉丝 · 1708 首歌曲 · 47 张专辑</c>，缺的部分自动省掉。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 三个数都不是必然有的：从曲目行「查看歌手」进来时只知道名字，
    /// 详情还没回来之前一个计数都没有，那时整行不显示（<see cref="ArtistMetaVisibility"/>）。
    /// </para>
    /// <para>
    /// 粉丝数沿用评论角标那套截断（超过一万显示 <c>w</c> 后缀）——
    /// 4848318 直接写出来会把这一行撑得很长，而精确到个位的粉丝数没有意义。
    /// </para>
    /// </remarks>
    public static string ArtistMeta(Artist? artist)
    {
        if (artist is null)
        {
            return "";
        }

        var parts = new List<string>(3);

        if (artist.HasFans)
        {
            parts.Add($"{CommentCountLabel.Format(artist.FansCount)} 粉丝");
        }

        if (artist.SongCount > 0)
        {
            parts.Add($"{artist.SongCount} 首歌曲");
        }

        if (artist.AlbumCount > 0)
        {
            parts.Add($"{artist.AlbumCount} 张专辑");
        }

        return string.Join(" · ", parts);
    }

    /// <summary>一个计数都没有时整行不显示，而不是留一行空白。</summary>
    public static Visibility ArtistMetaVisibility(Artist? artist) =>
        Visible(!string.IsNullOrEmpty(ArtistMeta(artist)));

    /// <summary>歌手卡片副标题：单曲数（为 0 时不显示）。</summary>
    public static string ArtistSongCount(int songCount) => songCount > 0 ? $"{songCount} 首单曲" : "";

    // ── 收藏 / 关注按钮的两态（reverse/findings/13）─────────────────────────
    //
    // 状态是 bool?：null 代表「还没判定出来」（未登录或读取失败）。
    // 按未收藏/未关注显示 —— 那是更保守的一侧，此时点下去会走「收藏/关注」分支。

    /// <summary>歌单收藏按钮文案。</summary>
    public static string CollectLabel(bool? collected) => collected == true ? "已收藏" : "收藏";

    /// <summary>
    /// 歌单收藏按钮的图标路径：空心星（未收藏）/ 实心星（已收藏）。
    /// </summary>
    /// <remarks>
    /// 直接返回路径文本而不是「键」，因为 <c>x:Bind</c> 的函数绑定**不支持函数套函数**
    /// （<c>IconPaths(CollectIconKey(x))</c> 会生成缺参数的代码，编译期报 <c>p0 不存在</c>）。
    /// </remarks>
    public static string CollectIcon(bool? collected)
        => IconPaths(collected == true ? "IconStarFilled" : "IconStar");

    /// <summary>歌手关注按钮文案。</summary>
    public static string FollowLabel(bool? followed) => followed == true ? "已关注" : "关注";

    /// <summary>歌手关注按钮的图标路径：加人（未关注）/ 实心加人（已关注）。同上，不套函数。</summary>
    public static string FollowIcon(bool? followed)
        => IconPaths(followed == true ? "IconPersonAddFilled" : "IconPersonAdd");

    /// <summary>
    /// 搜索结果页的视图切换按钮图标：当前是网格时给「列表」，否则给「网格」。
    /// </summary>
    /// <remarks>
    /// <b>画的是「点了会变成什么」，不是当前态。</b> 单颗按钮没有选中态可看，
    /// 画当前态的话，用户在网格里看到的还是网格图标，会以为点它没反应。
    /// 文案同理，见 <see cref="ViewToggleLabel"/>。
    /// </remarks>
    public static string ViewToggleIcon(bool asGrid)
        => IconPaths(asGrid ? "IconViewList" : "IconViewGrid");

    /// <summary>视图切换按钮的说明文案。Tooltip 与无障碍名称共用一份，两处不许各写各的。</summary>
    public static string ViewToggleLabel(bool asGrid) => asGrid ? "切换为列表视图" : "切换为网格视图";

    /// <summary>
    /// 按资源键取图标的**路径文本**，给 <c>Controls/Icon</c> 的 <c>Data</c> 用。
    /// </summary>
    /// <remarks>
    /// 只有一个场景需要它：**XAML 里写不出静态资源** —— 图标由 ViewModel 按状态选
    /// （收藏两态、关注两态、主题三态、展开箭头、曲目菜单）。于是 ViewModel 只给出一个符号键，
    /// 这里再把键换成路径文本。
    /// <para>
    /// <b>ViewModel 只存键、不存路径</b>：路径是几 KB 的几何数据，塞进 ViewModel 会跟着数据流
    /// 到处走；键是一行字符串，还能被离线测试断言。
    /// </para>
    /// <para>
    /// 图标几何与主题无关、颜色一律走 Foreground 继承，所以这里查
    /// <see cref="Application.Current"/> 不触犯 ui-refresh.md §7（那条禁的是**跟随主题的颜色**）。
    /// </para>
    /// </remarks>
    public static string IconPaths(string key) => IconGeometry.Paths(key);

    /// <summary>
    /// 行内显示的艺人串。超过两位时压缩成「首位 等 N 人」。
    /// </summary>
    /// <remarks>
    /// 十来个名字挤在一行里只会变成一串省略号，看不出后面还有人。
    /// 完整名单由 <see cref="ArtistToolTip"/> 提供，点开仍有选人弹窗。
    /// </remarks>
    public static string ArtistDisplayText(string artistText, IReadOnlyList<TrackArtist> artists)
    {
        if (artists.Count > 2 && !string.IsNullOrWhiteSpace(artists[0].Name))
        {
            return $"{artists[0].Name} 等 {artists.Count} 人";
        }

        var names = SplitArtistNames(artistText);

        return names.Count > 2 ? $"{names[0]} 等 {names.Count} 人" : artistText;
    }

    /// <summary>压缩过才给完整名单做 ToolTip；没压缩时返回 <c>null</c>，不弹重复内容。</summary>
    public static string? ArtistToolTip(string artistText, IReadOnlyList<TrackArtist> artists)
        => ArtistDisplayText(artistText, artists) == artistText ? null : artistText;

    /// <remarks>
    /// 明细齐全时由 <c>BodianApi.JoinArtists</c> 用「、」拼接；缺失时才退回服务端的「&amp;」串。
    /// </remarks>
    private static IReadOnlyList<string> SplitArtistNames(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var separator = text.Contains('、') ? '、' : '&';

        return
        [
            .. text.Split(separator)
                .Select(part => part.Trim())
                .Where(part => part.Length > 0)
                .Distinct(StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// 应用显示名。给侧栏 Logo 与托盘提示用。
    /// </summary>
    /// <remarks>
    /// 转发 <c>AppIdentity.DisplayName</c> 而不是在 XAML 里直接写字符串：
    /// 名字要改的时候只有 <c>AppIdentity</c> 一处要动，不会漏掉界面上某一句。
    /// </remarks>
    public static string AppName => AppIdentity.DisplayName;

    /// <summary>标题栏的无障碍名。比 <see cref="AppName"/> 多一个后缀，读屏时才知道读的是哪一块。</summary>
    public static string AppTitleBarName => $"{AppIdentity.DisplayName}标题栏";

    /// <summary>托盘菜单那颗播放/暂停按钮的图标：两态各一颗。与 <see cref="CollectIcon"/> 同一手法，不套函数。</summary>
    public static string PlayPauseIcon(bool isPlaying) => IconPaths(isPlaying ? "IconPause" : "IconPlay");

    /// <summary>
    /// 同 <see cref="IconPaths"/>，但直接给 <see cref="Geometry"/>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>只给「目标必须是 <c>IconElement</c>」的场合用</b>，目前只有托盘菜单里
    /// <c>MenuFlyoutSubItem.Icon</c> 那一处：<c>MenuFlyoutSubItem</c> 是 <b>sealed</b>，
    /// 既派不出子类、也改不了模板，只能用它自带的 <c>Icon</c> 属性；而那条收的是
    /// <c>IconElement</c>，只能用 <c>PathIcon</c>，它的 <c>Data</c> 又要 <see cref="Geometry"/>。
    /// </para>
    /// <para>
    /// 托盘其余各项走的是自写模板，图标直接放内容里用 <c>Controls/Icon</c>，不经过这里。
    /// </para>
    /// <para>
    /// <b>不能省成 <c>{StaticResource IconListLoop}</c></b>（那是指向资源字典里的字符串）：
    /// 启动时会抛 <c>XamlParseException</c>、应用根本打不开，且编译期毫无征兆。见
    /// <see cref="IconGeometry"/>。
    /// </para>
    /// </remarks>
    public static Geometry? IconGeometryFor(string key) => IconGeometry.From(IconPaths(key));
}
