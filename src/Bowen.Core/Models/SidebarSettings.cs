using System.Globalization;
using System.Text.Json.Serialization;
using Bowen.Core.Services;

namespace Bowen.Core.Models;

/// <summary>侧栏顶部自定义快捷入口的类别。</summary>
[JsonConverter(typeof(TolerantEnumConverter<SidebarShortcutKind>))]
public enum SidebarShortcutKind
{
    Feature = 0,
    Artist = 1,
}

/// <summary>可固定到侧栏顶部的功能入口元数据。</summary>
public sealed record SidebarFeatureDefinition(
    string Key,
    string FullLabel,
    string ShortLabel,
    bool RequiresSignIn);

/// <summary>侧栏顶部可选功能入口的固定键与元数据表。</summary>
public static class SidebarFeatures
{
    public const string Discover = "discover";
    public const string Bangs = "bangs";
    public const string Library = "library";
    public const string CollectedAlbums = "collected-albums";
    public const string FollowedArtists = "followed-artists";
    public const string AudioMemory = "audio-memory";

    /// <summary>全部可固定功能（按管理面板展示顺序排列）。</summary>
    public static IReadOnlyList<SidebarFeatureDefinition> All { get; } =
    [
        new(Discover, "发现", "发现", RequiresSignIn: false),
        new(Bangs, "排行榜", "排行", RequiresSignIn: false),
        new(Library, "乐库与歌手", "乐库", RequiresSignIn: false),
        new(CollectedAlbums, "收藏的专辑", "专辑", RequiresSignIn: true),
        new(FollowedArtists, "关注的歌手", "歌手", RequiresSignIn: true),
        new(AudioMemory, "音波回忆", "回忆", RequiresSignIn: true),
    ];

    /// <summary>首次升级或恢复默认时预置的功能键。</summary>
    public static IReadOnlyList<string> DefaultKeys { get; } = [Discover, Bangs, Library];

    public static SidebarFeatureDefinition? Find(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        foreach (var item in All)
        {
            if (string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }

        return null;
    }

    public static bool IsKnown(string? key) => Find(key) is not null;

    public static bool RequiresSignIn(string? key) => Find(key)?.RequiresSignIn ?? false;
}

/// <summary>
/// 侧栏顶部的一条快捷入口配置。
/// 属性保持可写以满足 config.json 源生成序列化约定。
/// </summary>
public sealed record SidebarShortcut
{
    public SidebarShortcutKind Kind { get; set; } = SidebarShortcutKind.Feature;

    /// <summary>功能键（如 discover）或歌手 ID 字符串。</summary>
    public string Key { get; set; } = "";

    /// <summary>歌手展示名快照，用于启动首帧渲染。</summary>
    public string Name { get; set; } = "";

    /// <summary>歌手头像地址快照。</summary>
    public string AvatarUrl { get; set; } = "";

    public static SidebarShortcut Feature(string key) => new()
    {
        Kind = SidebarShortcutKind.Feature,
        Key = key,
    };

    public static SidebarShortcut Artist(long artistId, string name, Uri? avatar = null) => new()
    {
        Kind = SidebarShortcutKind.Artist,
        Key = artistId.ToString(CultureInfo.InvariantCulture),
        Name = name.Trim(),
        AvatarUrl = avatar?.AbsoluteUri ?? "",
    };

    public bool TryGetArtistId(out long artistId)
    {
        if (Kind == SidebarShortcutKind.Artist
            && long.TryParse(Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out artistId)
            && artistId > 0)
        {
            return true;
        }

        artistId = 0;
        return false;
    }

    public Uri? TryGetAvatarUri() =>
        !string.IsNullOrWhiteSpace(AvatarUrl) && Uri.TryCreate(AvatarUrl, UriKind.Absolute, out var uri)
            ? uri
            : null;
}

/// <summary>
/// 侧栏自定义配置，存入 config.json 的 sidebar 段。
/// 属性保持可写以满足源生成缺字段默认值约定。
/// </summary>
public sealed record SidebarSettings
{
    public const int MaxShortcuts = 6;
    public const double DefaultWidth = 228;
    public const double MinWidth = 200;
    public const double MaxWidth = 320;

    /// <summary>
    /// 顶部快捷入口列表。
    /// null 表示从未保存过，规范化时填入默认 3 项；空数组表示用户主动清空，保留为空。
    /// </summary>
    public SidebarShortcut[]? Shortcuts { get; set; }

    /// <summary>
    /// 侧栏展开宽度（逻辑像素）。null 表示使用默认宽度。
    /// </summary>
    public double? Width { get; set; }

    public static SidebarSettings Default => new()
    {
        Shortcuts = CreateDefaultShortcuts(),
        Width = null,
    };

    public static SidebarShortcut[] CreateDefaultShortcuts() =>
        SidebarFeatures.DefaultKeys.Select(SidebarShortcut.Feature).ToArray();

    /// <summary>
    /// 规范化侧栏展开宽度：无效值回落默认宽度，有效值夹紧到 [MinWidth, MaxWidth] 并取整。
    /// </summary>
    public static double NormalizeWidth(double? raw)
    {
        if (raw is not { } value || double.IsNaN(value) || double.IsInfinity(value))
        {
            return DefaultWidth;
        }

        return Math.Round(Math.Clamp(value, MinWidth, MaxWidth));
    }

    /// <summary>
    /// 规范化配置：未设置时回落默认 3 项，过滤非法项，按类型与键去重，并限制上限 6 项；
    /// 宽度夹紧到合法范围。
    /// </summary>
    public SidebarSettings Normalized()
    {
        double? normalizedWidth = Width is { } rawWidth && !double.IsNaN(rawWidth) && !double.IsInfinity(rawWidth)
            ? Math.Round(Math.Clamp(rawWidth, MinWidth, MaxWidth))
            : null;

        if (Shortcuts is null)
        {
            return new SidebarSettings
            {
                Shortcuts = CreateDefaultShortcuts(),
                Width = normalizedWidth,
            };
        }

        var result = new List<SidebarShortcut>(Math.Min(Shortcuts.Length, MaxShortcuts));
        var seen = new HashSet<(SidebarShortcutKind Kind, string Key)>();

        foreach (var raw in Shortcuts)
        {
            if (result.Count >= MaxShortcuts)
            {
                break;
            }

            if (raw is null || !Enum.IsDefined(raw.Kind))
            {
                continue;
            }

            if (raw.Kind == SidebarShortcutKind.Feature)
            {
                var def = SidebarFeatures.Find(raw.Key);
                if (def is null)
                {
                    continue;
                }

                if (seen.Add((SidebarShortcutKind.Feature, def.Key)))
                {
                    result.Add(SidebarShortcut.Feature(def.Key));
                }
            }
            else if (raw.Kind == SidebarShortcutKind.Artist)
            {
                if (!raw.TryGetArtistId(out var artistId))
                {
                    continue;
                }

                var canonicalKey = artistId.ToString(CultureInfo.InvariantCulture);
                if (!seen.Add((SidebarShortcutKind.Artist, canonicalKey)))
                {
                    continue;
                }

                var name = string.IsNullOrWhiteSpace(raw.Name) ? $"歌手 {canonicalKey}" : raw.Name.Trim();
                var avatar = raw.TryGetAvatarUri()?.AbsoluteUri ?? "";

                result.Add(new SidebarShortcut
                {
                    Kind = SidebarShortcutKind.Artist,
                    Key = canonicalKey,
                    Name = name,
                    AvatarUrl = avatar,
                });
            }
        }

        return this with
        {
            Shortcuts = result.ToArray(),
            Width = normalizedWidth,
        };
    }
}
