using System.Xml.Linq;
using Bowen.Core.Tests.Support;
using Bowen.WinUI.Controls;
using Xunit;

namespace Bowen.Core.Tests;

public sealed class PanelLayoutTests
{
    [Theory]
    [InlineData(957, 560, 2, 2)]
    [InlineData(1280, 720, 2, 3)]
    [InlineData(1920, 1080, 3, 3)]
    [InlineData(3440, 1440, 3, 3)]
    public void DesktopSidebar_FitsColumnsToTheCandidateArea(int width, int height, int features, int artists)
    {
        var layout = PanelLayout.Sidebar(width, height, signedIn: true);
        Assert.InRange(layout.PinnedWidth, 184, 260);
        Assert.Equal(features, layout.FeatureColumns);
        Assert.Equal(artists, layout.ArtistColumns);
        Assert.True(layout.Width + 100 <= width);
        Assert.True(layout.Height + 128 <= height);
        var available = layout.Width - layout.PinnedWidth - layout.Gap;
        Assert.InRange((available - (artists - 1) * 8) / artists, 156, 260);
        Assert.InRange(layout.AvatarSize, 28, 44);
    }

    [Fact]
    public void Sidebar_ResizesSmoothlyAcrossDesktopWindowWidths()
    {
        var previous = PanelLayout.Sidebar(957, 720, signedIn: true);
        for (var width = 958; width <= 1920; width++)
        {
            var next = PanelLayout.Sidebar(width, 720, signedIn: true);
            Assert.InRange(next.Width - previous.Width, 0, 1);
            Assert.InRange(next.PinnedWidth - previous.PinnedWidth, 0, 1);
            Assert.True(next.ArtistColumns >= previous.ArtistColumns);
            Assert.True(next.FeatureColumns >= previous.FeatureColumns);
            previous = next;
        }
    }

    [Fact]
    public void Sidebar_StacksOnNarrowScreensAndLimitsHeightWithoutFollowedArtists()
    {
        var small = PanelLayout.Sidebar(560, 560, signedIn: true);
        Assert.Equal(0, small.PinnedWidth);
        Assert.Equal(2, small.ArtistColumns);
        var signedOut = PanelLayout.Sidebar(1920, 1080, signedIn: false);
        Assert.True(signedOut.Height < PanelLayout.Sidebar(1920, 1080, signedIn: true).Height);
    }

    [Fact]
    public void Effects_UseMediumWindowAsReferenceAndGrowWithAvailableSpace()
    {
        var small = PanelLayout.Effects(957, 560);
        var medium = PanelLayout.Effects(1280, 720);
        var large = PanelLayout.Effects(1920, 1080);
        var extraLarge = PanelLayout.Effects(2560, 1440);
        Assert.Equal(340, medium.Width + PanelLayout.EffectsInset);
        Assert.Equal(458, medium.Height + PanelLayout.EffectsInset);
        Assert.True(small.Width + PanelLayout.EffectsInset <= 312);
        Assert.True(large.Width + PanelLayout.EffectsInset <= 390);
        Assert.Equal(522, extraLarge.Height + PanelLayout.EffectsInset);
        Assert.True(small.Width < medium.Width && medium.Width < large.Width && large.Width < extraLarge.Width);
        Assert.True(small.Height < medium.Height && medium.Height < large.Height && large.Height < extraLarge.Height);
        Assert.Equal(PanelLayout.EffectsMaxWidth, extraLarge.Width + PanelLayout.EffectsInset);
    }

    [Theory]
    [InlineData(360, 560)]
    [InlineData(957, 560)]
    [InlineData(1280, 720)]
    [InlineData(3440, 560)]
    [InlineData(3840, 2160)]
    public void Effects_StayPortraitAndInsideTheViewport(int width, int height)
    {
        var panel = PanelLayout.Effects(width, height);
        Assert.True(panel.Height > panel.Width);
        Assert.True(panel.Width + PanelLayout.EffectsInset <= width - 32);
        Assert.True(panel.Height + PanelLayout.EffectsInset <= height - 94);
        Assert.True(panel.Height + PanelLayout.EffectsInset <= height * 0.68);
    }

    [Fact]
    public void Presets_DistributeSpareHeightAcrossFourRowsAndScrollWhenShort()
    {
        Assert.Equal(70, PanelLayout.PresetHeight(220));
        Assert.Equal(84, PanelLayout.PresetHeight(336));
        Assert.Equal(88, PanelLayout.PresetHeight(440));
    }

    [Fact]
    public void Sidebar_AdaptsBothColumnsAndCardSizesAcrossWindowSizes()
    {
        var small = PanelLayout.Sidebar(957, 560, signedIn: true);
        var medium = PanelLayout.Sidebar(1280, 720, signedIn: true);
        var large = PanelLayout.Sidebar(1920, 1080, signedIn: true);
        Assert.True(small.Width < medium.Width && medium.Width < large.Width);
        Assert.True(small.Height < medium.Height && medium.Height < large.Height);
        Assert.True(small.PinnedWidth < medium.PinnedWidth && medium.PinnedWidth < large.PinnedWidth);
        Assert.True(small.AvatarSize < medium.AvatarSize && medium.AvatarSize < large.AvatarSize);
        Assert.True(small.PinnedHeight < medium.PinnedHeight);
    }

    [Theory]
    [InlineData("Controls", "PlayerBar.xaml", "EffectsFlyout")]
    [InlineData("Views", "LyricsPage.xaml", "EffectsFlyout")]
    [InlineData("Controls", "AudioEffectsPanel.xaml", "AmbientFlyout")]
    public void FlyoutPresenters_AllowTheFullWidth(string directory, string file, string name)
    {
        var document = XDocument.Load(Path.Combine(Fixtures.Root, "..", "src", "Bowen.WinUI", directory, file));
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var flyout = document.Descendants().Single(e => (string?)e.Attribute(xaml + "Name") == name);
        var style = flyout.Elements().Single(e => e.Name.LocalName == "Flyout.FlyoutPresenterStyle");
        var limit = style.Descendants().Single(e => (string?)e.Attribute("Property") == "MaxWidth");
        Assert.Equal(PanelLayout.EffectsMaxWidth, (double)limit.Attribute("Value")!);
        var padding = style.Descendants().Single(e => (string?)e.Attribute("Property") == "Padding");
        var border = style.Descendants().Single(e => (string?)e.Attribute("Property") == "BorderThickness");
        Assert.Equal(PanelLayout.EffectsInset, 2 * ((double)padding.Attribute("Value")! + (double)border.Attribute("Value")!));
    }

    [Fact]
    public void Effects_BothPresetGridsUseTwoColumnsAndTheFooterHasItsOwnRow()
    {
        var document = XDocument.Load(Path.Combine(Fixtures.Root, "..", "src", "Bowen.WinUI",
            "Controls", "AudioEffectsPanel.xaml"));
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        foreach (var gridName in new[] { "PresetGridView", "CustomGridView" })
        {
            var grid = document.Descendants().Single(e => (string?)e.Attribute(xaml + "Name") == gridName);
            var wrap = grid.Descendants().Single(e => e.Name.LocalName == "ItemsWrapGrid");
            Assert.Equal("2", (string?)wrap.Attribute("MaximumRowsOrColumns"));
        }
        var footer = document.Descendants().Single(e => (string?)e.Attribute(xaml + "Name") == "AmbientToggleButton");
        Assert.Contains(footer.Ancestors(), e => (string?)e.Attribute("Grid.Row") == "3");
    }
}
