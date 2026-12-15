using System.Text.Json.Serialization;
using Bowen.Core.Media;
using Bowen.Core.Services;

namespace Bowen.Core.Models;

/// <summary>流动渐变背景的配色来源。</summary>
[JsonConverter(typeof(TolerantEnumConverter<FlowGradientPalette>))]
public enum FlowGradientPalette
{
    /// <summary>跟随当前封面自动取色。</summary>
    Cover = 0,

    /// <summary>靛蓝极光。</summary>
    Indigo = 1,

    /// <summary>玫瑰晚霞。</summary>
    Rose = 2,

    /// <summary>青岚薄雾。</summary>
    Teal = 3,

    /// <summary>暮紫星云。</summary>
    Violet = 4,

    /// <summary>琥珀暖阳。</summary>
    Amber = 5,

    /// <summary>森野翠影。</summary>
    Forest = 6,

    /// <summary>深海幽蓝。</summary>
    Ocean = 7,

    /// <summary>绯樱初雪。</summary>
    Sakura = 8,
}

/// <summary>流动渐变固定配色的 3 色种子表。</summary>
public static class FlowGradientPalettes
{
    private static readonly IReadOnlyList<RgbColor> IndigoSeeds =
    [
        new(74, 92, 212),
        new(142, 86, 206),
        new(56, 178, 210),
    ];

    private static readonly IReadOnlyList<RgbColor> RoseSeeds =
    [
        new(208, 72, 108),
        new(224, 118, 76),
        new(226, 166, 78),
    ];

    private static readonly IReadOnlyList<RgbColor> TealSeeds =
    [
        new(46, 164, 176),
        new(68, 128, 204),
        new(62, 178, 140),
    ];

    private static readonly IReadOnlyList<RgbColor> VioletSeeds =
    [
        new(138, 92, 216),
        new(98, 78, 198),
        new(204, 104, 186),
    ];

    private static readonly IReadOnlyList<RgbColor> AmberSeeds =
    [
        new(218, 152, 62),
        new(210, 106, 68),
        new(196, 116, 134),
    ];

    private static readonly IReadOnlyList<RgbColor> ForestSeeds =
    [
        new(68, 154, 98),
        new(44, 128, 108),
        new(112, 176, 122),
    ];

    private static readonly IReadOnlyList<RgbColor> OceanSeeds =
    [
        new(42, 92, 176),
        new(52, 134, 210),
        new(84, 176, 224),
    ];

    private static readonly IReadOnlyList<RgbColor> SakuraSeeds =
    [
        new(222, 124, 158),
        new(226, 152, 142),
        new(172, 132, 212),
    ];

    /// <summary>所有固定配色预设（不含跟随封面），供设置页与歌词页色卡共用。</summary>
    public static readonly IReadOnlyList<(FlowGradientPalette Palette, string Name, IReadOnlyList<RgbColor> Seeds)> Presets =
    [
        (FlowGradientPalette.Indigo, "靛蓝极光", IndigoSeeds),
        (FlowGradientPalette.Rose, "玫瑰晚霞", RoseSeeds),
        (FlowGradientPalette.Teal, "青岚薄雾", TealSeeds),
        (FlowGradientPalette.Violet, "暮紫星云", VioletSeeds),
        (FlowGradientPalette.Amber, "琥珀暖阳", AmberSeeds),
        (FlowGradientPalette.Forest, "森野翠影", ForestSeeds),
        (FlowGradientPalette.Ocean, "深海幽蓝", OceanSeeds),
        (FlowGradientPalette.Sakura, "绯樱初雪", SakuraSeeds),
    ];

    /// <summary>返回固定配色对应的 3 色种子；<see cref="FlowGradientPalette.Cover"/> 返回 null。</summary>
    public static IReadOnlyList<RgbColor>? TryGetSeeds(FlowGradientPalette palette) => palette switch
    {
        FlowGradientPalette.Indigo => IndigoSeeds,
        FlowGradientPalette.Rose => RoseSeeds,
        FlowGradientPalette.Teal => TealSeeds,
        FlowGradientPalette.Violet => VioletSeeds,
        FlowGradientPalette.Amber => AmberSeeds,
        FlowGradientPalette.Forest => ForestSeeds,
        FlowGradientPalette.Ocean => OceanSeeds,
        FlowGradientPalette.Sakura => SakuraSeeds,
        _ => null,
    };
}
