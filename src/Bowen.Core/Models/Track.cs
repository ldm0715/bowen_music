namespace Bowen.Core.Models;

/// <summary>
/// 界面上的一首歌。搜索列表与曲目详情共用。
/// </summary>
/// <remarks>
/// <para>
/// <b>只映射真正有消费方的字段。</b> 底层 <c>TrackDto</c> 有六十多个字段，其中搜索角标、
/// 社交计数、付费位等一律不进来 —— 没有消费方的字段搬上来只是噪音，
/// 而且会诱导后来的人「先填上，以后可能要用」。（歌词轨原本也在这条线外，
/// P4 要按它决定请求哪一版歌词，所以 <see cref="Lyrics"/> 是带着消费方进来的；
/// MV 标记同理，<see cref="HasMv"/> 要驱动角标与入口。）
/// </para>
/// <para>
/// <see cref="AvailableQualities"/> 在映射阶段就完成了「曲目级」的档位过滤：只保留本项目
/// 能播的三档、已去重、由高到低。代价是 UI 无法告诉用户「这首歌有母带但本客户端播不了」，
/// 记为已知限制。
/// </para>
/// </remarks>
public sealed record Track
{
    /// <summary>musicId。真实值会超出 int32，所以是 <see cref="long"/>。</summary>
    public required long Id { get; init; }

    /// <summary>曲名。</summary>
    public required string Title { get; init; }

    /// <summary>
    /// 展示用的艺人串。取自响应的 <c>artist</c> 拼接串；它缺失时由 <see cref="Artists"/> 拼。
    /// </summary>
    public string ArtistText { get; init; } = "";

    /// <summary>艺人明细。可能为空数组。</summary>
    public IReadOnlyList<TrackArtist> Artists { get; init; } = [];

    /// <summary>专辑名。</summary>
    public string? AlbumName { get; init; }

    /// <summary>
    /// 专辑 id，供「查看专辑」跳详情用。
    /// </summary>
    /// <remarks>
    /// <b>0 表示服务端没给这个字段</b> —— 从本地历史重建出来的曲目就是这种。
    /// 调用方不得拿它去请求 <c>service/album/{id}</c>：<c>GetAlbumAsync</c> 对小于等于 0 的 id
    /// 直接抛异常。它与 <see cref="AlbumName"/> 互相独立，名字可能为空而 id 有效，反之亦然。
    /// </remarks>
    public long AlbumId { get; init; }

    /// <summary>封面地址。优先取 120px 那张，缺了才用大图。</summary>
    public Uri? CoverImage { get; init; }

    /// <summary>时长。底层响应的单位是**秒**。</summary>
    public TimeSpan Duration { get; init; }

    /// <summary>这首歌在本项目可播的档位，已去重、由高到低。</summary>
    public IReadOnlyList<AudioQuality> AvailableQualities { get; init; } = [];

    /// <summary>歌曲声明的真实音源明细，按它构造 br。</summary>
    public IReadOnlyList<AudioVariant> AudioVariants { get; init; } = [];

    /// <summary>
    /// 服务端标记这首歌需要 VIP。
    /// </summary>
    /// <remarks>
    /// <b>只用于界面展示，不得用于任何权限判断</b> —— 能不能播永远由 <c>checkRight</c> 裁决，
    /// 客户端的离线推断一律不算数。
    /// <para>
    /// <b>判据尚未闭环验证</b>：现有样本（5 条）全是 <c>feeType.vip == "1"</c> 的付费曲，
    /// 没有免费曲作对照，所以「<c>vip=0</c> 就是免费」这一步还是推断。
    /// 采到免费曲样本后要回来核对。
    /// </para>
    /// </remarks>
    public bool RequiresVip { get; init; }

    /// <summary>服务端标记这首歌需要单曲或专辑购买。同样只用于展示。</summary>
    public bool RequiresPurchase { get; init; }

    /// <summary>
    /// 服务端标记这首歌当前没有可播音源（下架、版权失效）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 判据是响应里的 <c>offline=true</c> 或 <c>online=0</c>，<b>两个键都缺时一律当作可播</b> ——
    /// 搜索等接口不给这两个字段，按「缺省即不可播」会把整页都灰掉。
    /// </para>
    /// <para>
    /// <b>不要拿 <see cref="Audios"/> 是否为空来判断。</b> 实测这 9 首无音源曲目仍然带着
    /// 4–14 档音源声明，只是服务端不认为它们现在能播。
    /// </para>
    /// </remarks>
    public bool IsUnavailable { get; init; }

    /// <summary>是否有本项目可播的档位。为 <c>false</c> 时只能试听或不可播。</summary>
    public bool HasPlayableQuality => AvailableQualities.Any(q => Enum.IsDefined(q))
        || AudioVariants.Any(AudioQualityTable.IsSupportedVariant);

    /// <summary>
    /// 这首歌有哪些歌词轨。**只有曲目详情接口会填**，搜索结果的曲目为 <c>null</c>。
    /// </summary>
    /// <remarks>
    /// 拉歌词时用它避免「请求逐字版拿到空串」这一趟。为 <c>null</c> 时按
    /// <c>GetLyricsAsync</c> 的兜底策略走（先逐字、空了再逐行）。
    /// </remarks>
    public TrackLyricInfo? Lyrics { get; init; }

    /// <summary>全站收藏总数，不代表当前用户的喜欢状态；缺失时为 null。</summary>
    public long? FavoriteCount { get; init; }

    /// <summary>全站分享总数；缺失时为 null。</summary>
    public long? ShareCount { get; init; }

    /// <summary>评论总数。部分曲目列表未提供时为 null，不能当成零评论。</summary>
    public long? CommentCount { get; init; }

    /// <summary>
    /// 这首歌有没有 MV。驱动行内角标、「更多」菜单项与播放条按钮。
    /// </summary>
    /// <remarks>
    /// <b>判据是「或」，不能只看 <c>isMv</c>。</b> 列表接口的 <c>isMv</c> 恒为 0，
    /// 但 <c>vid</c> 是真的：《晴天》在搜索里 <c>isMv=0</c>、在详情里 <c>isMv=1</c>，
    /// 两处的 <c>vid</c> 都是 8132306。只认 <c>isMv</c> 会把列表里的 MV 全漏掉。
    /// <para>
    /// 这是**离线推断的展示判据**，只用来决定入口显不显示。真正能不能播仍由
    /// <c>GetMvInfoAsync</c> 的返回说了算。实测见 <c>reverse/findings/15-mv.md</c> §4。
    /// </para>
    /// </remarks>
    public bool HasMv { get; init; }

}
