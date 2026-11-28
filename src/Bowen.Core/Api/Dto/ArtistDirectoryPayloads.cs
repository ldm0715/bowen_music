using System.Text.Json.Serialization;

namespace Bowen.Core.Api.Dto;

/// <summary>歌手分类响应（<c>service/artist/categories</c>）：<c>{ categories: [...] }</c>。</summary>
internal sealed class ArtistCategoriesPayload
{
    [JsonPropertyName("categories")] public ArtistCategoryDimensionDto[]? Categories { get; init; }
}

/// <summary>单个歌手分类维度（<c>region</c> / <c>gender</c> / <c>genre</c>）。</summary>
internal sealed class ArtistCategoryDimensionDto
{
    [JsonPropertyName("idname")] public string? IdName { get; init; }

    [JsonPropertyName("cats")] public ArtistCategoryOptionDto[]? Cats { get; init; }
}

/// <summary>歌手分类维度下的单个选项。</summary>
internal sealed class ArtistCategoryOptionDto
{
    [JsonPropertyName("value")] public int Value { get; init; }

    [JsonPropertyName("name")] public string? Name { get; init; }
}

/// <summary>
/// 按分类分页查询歌手（<c>service/artist/listByCategories</c>）的响应信封。
/// </summary>
internal sealed class ArtistCategoryListPayload
{
    [JsonPropertyName("pageNum")] public int PageNum { get; init; }

    [JsonPropertyName("pageSize")] public int PageSize { get; init; }

    [JsonPropertyName("total")] public int Total { get; init; }

    [JsonPropertyName("pages")] public int Pages { get; init; }

    [JsonPropertyName("rows")] public FollowedArtistDto[]? Rows { get; init; }
}
