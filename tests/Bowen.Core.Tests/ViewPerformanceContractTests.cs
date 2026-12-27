using System.Xml.Linq;
using Bowen.Core.Tests.Support;
using Xunit;

namespace Bowen.Core.Tests;

/// <summary>防止页面重设计重新引入让全部离屏条目实现的无界嵌套滚动。</summary>
public sealed class ViewPerformanceContractTests
{
    private static string UiRoot => Path.GetFullPath(Path.Combine(Fixtures.Root, "..", "src", "Bowen.WinUI"));

    private static bool IsScrollingList(XElement element)
        => element.Name.LocalName is "ListView" or "VirtualizedListView" or "GridView" or "TrackListView" or "AlbumListView";

    [Fact]
    public void CommentThread_UsesTheSameInterfaceFontForRootAndReplies()
    {
        var document = XDocument.Load(Path.Combine(UiRoot, "Controls", "SongCommentsPanel.xaml"));
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var template = document.Descendants().Single(e => (string?)e.Attribute(xaml + "Key") == "CommentRowTemplate");
        var body = template.Descendants().Single(e => e.Name.LocalName == "TextBlock"
            && (string?)e.Attribute("Text") == "{x:Bind Content, Mode=OneWay}");
        var replies = document.Descendants().Single(e => (string?)e.Attribute(xaml + "Name") == "RepliesList");
        var root = replies.Descendants().Single(e => e.Name.LocalName == "ContentControl");

        Assert.Equal("{StaticResource CommentRowTemplate}", (string?)replies.Attribute("ItemTemplate"));
        Assert.Equal((string?)replies.Attribute("ItemTemplate"), (string?)root.Attribute("ContentTemplate"));
        Assert.Equal("{ThemeResource ContentControlThemeFontFamily}", (string?)body.Attribute("FontFamily"));
        Assert.Equal("Normal", (string?)body.Attribute("FontWeight"));
    }

    [Fact]
    public void CommentRows_UseDeferredAvatarsAndOneReplyAction()
    {
        var document = XDocument.Load(Path.Combine(UiRoot, "Controls", "SongCommentsPanel.xaml"));
        XNamespace controls = "using:Bowen.WinUI.Controls";
        var template = document.Descendants().Single(element => element.Name.LocalName == "DataTemplate");
        var avatar = template.Descendants().Single(element => element.Name.LocalName == "PersonPicture");
        Assert.Contains("AvatarUri", (string?)avatar.Attribute(controls + "CachedAvatar.CommentUri"));
        Assert.Null(avatar.Attribute(controls + "CachedAvatar.Source"));
        var actions = template.Descendants().Where(element => element.Name.LocalName == "HyperlinkButton")
            .Select(element => (string?)element.Attribute("Command")).ToArray();
        Assert.Single(actions, action => action?.Contains("ReplyActionCommand") == true);
        Assert.DoesNotContain(actions, action => action?.Contains("DetailCommand") == true);
    }

    [Fact]
    public void CachedAvatars_WaitForBitmapBeforeAssigningProfilePicture()
    {
        XNamespace controls = "using:Bowen.WinUI.Controls";
        var library = XDocument.Load(Path.Combine(UiRoot, "Views", "LibraryPage.xaml"));
        Assert.Contains(library.Descendants(), element => element.Name.LocalName == "PersonPicture"
            && element.Attribute(controls + "CachedAvatar.Source") is not null);

        foreach (var directory in new[] { "Views", "Controls" })
        foreach (var file in Directory.EnumerateFiles(Path.Combine(UiRoot, directory), "*.xaml"))
        {
            var document = XDocument.Load(file);
            foreach (var avatar in document.Descendants().Where(element => element.Name.LocalName == "PersonPicture"))
            {
                var binding = (string?)avatar.Attribute("ProfilePicture");
                Assert.False(binding?.Contains("Formats.CoverSource(", StringComparison.Ordinal) == true,
                    $"{Path.GetFileName(file)} binds an unfinished cache bitmap directly to PersonPicture.");
            }
        }
    }

    [Fact]
    public void TrackRows_DeferModeControlsAndShareReorderMenu()
    {
        var document = XDocument.Load(Path.Combine(UiRoot, "Controls", "TrackListView.xaml"));
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var template = document.Descendants().Single(element => element.Name.LocalName == "DataTemplate");
        Assert.DoesNotContain(template.Descendants(), element => element.Name.LocalName == "MenuFlyout");
        foreach (var name in new[] { "CurrentTrackBars", "SelectionCheck", "ReorderHandle", "ReorderButton" })
        {
            var control = template.Descendants().Single(element => (string?)element.Attribute(xaml + "Name") == name);
            Assert.Contains("Mode=OneWay", (string?)control.Attribute(xaml + "Load"));
        }
    }

    [Fact]
    public void SongRows_DoNotConstructHiddenActionMenus()
    {
        var document = XDocument.Load(Path.Combine(UiRoot, "Controls", "TrackMoreButton.xaml"));
        Assert.DoesNotContain(document.Descendants(), element => element.Name.LocalName == "TrackActionsMenu");
    }

    [Theory]
    [InlineData("BangListPage.xaml")]
    [InlineData("SearchPage.xaml")]
    [InlineData("DiscoverPage.xaml")]
    public void DenseFeeds_DoNotPutTheirListsInsideAnOuterScrollViewer(string file)
    {
        var document = XDocument.Load(Path.Combine(UiRoot, "Views", file));
        foreach (var list in document.Descendants().Where(IsScrollingList))
            Assert.DoesNotContain(list.Ancestors(), ancestor => ancestor.Name.LocalName == "ScrollViewer");
    }

    [Fact]
    public void DenseFeeds_DoNotRenderAnEntireGroupThroughItemsControl()
    {
        foreach (var file in new[] { "BangListPage.xaml", "SearchPage.xaml", "DiscoverPage.xaml" })
        {
            var document = XDocument.Load(Path.Combine(UiRoot, "Views", file));
            Assert.DoesNotContain(document.Descendants(), element => element.Name.LocalName == "ItemsControl");
        }
    }

    [Fact]
    public void VerticalLists_HaveAFiniteLayoutBeforeReachingAStackPanel()
    {
        foreach (var directory in new[] { "Views", "Controls" })
        foreach (var file in Directory.EnumerateFiles(Path.Combine(UiRoot, directory), "*.xaml"))
        {
            var document = XDocument.Load(file);
            foreach (var list in document.Descendants().Where(IsScrollingList))
            {
                if (list.Descendants().Any(element => element.Name.LocalName == "ItemsStackPanel"
                    && (string?)element.Attribute("Orientation") == "Horizontal")) continue;
                if (list.Attribute("Height") is not null || list.Attribute("MaxHeight") is not null) continue;
                foreach (var ancestor in list.Ancestors())
                {
                    if (ancestor.Attribute("Height") is not null || ancestor.Attribute("MaxHeight") is not null) break;
                    Assert.False(ancestor.Name.LocalName == "StackPanel"
                        && (string?)ancestor.Attribute("Orientation") != "Horizontal",
                        $"{Path.GetFileName(file)} puts a vertical list inside an unbounded StackPanel.");
                }
            }
        }
    }
}
