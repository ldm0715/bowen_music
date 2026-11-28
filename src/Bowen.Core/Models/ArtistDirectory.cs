namespace Bowen.Core.Models;

/// <summary>歌手分类维度下的单个筛选项（如地区里的「华语」）。</summary>
public sealed record ArtistCategoryOption(int Value, string Name);

/// <summary>歌手分类维度（<c>region</c> / <c>gender</c> / <c>genre</c>）。</summary>
public sealed record ArtistCategoryDimension(string IdName, IReadOnlyList<ArtistCategoryOption> Options);

/// <summary>
/// 歌手分类筛选条件：地区、性别、曲风三个维度，均为 <see cref="ArtistCategoryOption.Value"/>。
/// </summary>
public sealed record ArtistCategoryFilter(int Region = 0, int Gender = 0, int Genre = 0);
