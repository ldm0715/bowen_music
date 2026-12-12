using Bowen.Core.Models;
using Bowen.WinUI.ViewModels;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace Bowen.WinUI.Controls;

/// <summary>
/// 把结构化的 <see cref="ReleaseNoteDocument"/> 铺成 Fluent 分组卡片视图：
/// 开篇导语块 + 极简分区头 + 统一单列分组卡片（「新增」两行主次排版，其余紧凑行内排版）；
/// 跨多版本升级时，在最新版下方以默认折叠的 Expander 列出中间跳过的版本。
/// </summary>
public sealed partial class ReleaseNotesView : UserControl
{
    public ReleaseNotesView() => InitializeComponent();

    /// <summary>按结构化文档渲染内容。文档为空时整块收起，不占空白。</summary>
    public void SetDocument(
        ReleaseNoteDocument document,
        IReadOnlyList<UpdateReleaseEntry>? previousReleases = null,
        int omittedCount = 0)
    {
        ArgumentNullException.ThrowIfNull(document);

        Host.Children.Clear();
        var hasPrevious = previousReleases is { Count: > 0 };
        var hasAny = !document.IsEmpty || hasPrevious;
        Scroller.Visibility = hasAny ? Visibility.Visible : Visibility.Collapsed;

        if (!hasAny)
        {
            return;
        }

        AppendDocumentBody(Host, document);

        if (hasPrevious)
        {
            Host.Children.Add(BuildPreviousReleasesBlock(previousReleases!, omittedCount));
        }
    }

    private void AppendDocumentBody(StackPanel target, ReleaseNoteDocument document)
    {
        if (document.Summary.Count > 0)
        {
            target.Children.Add(BuildSummaryBlock(document.Summary));
        }

        foreach (var section in document.Sections)
        {
            target.Children.Add(BuildSection(section));
        }
    }

    /// <summary>跨版本升级时，在最新版下方展示中间跳过的版本（默认折叠，点击展开明细）。</summary>
    private FrameworkElement BuildPreviousReleasesBlock(
        IReadOnlyList<UpdateReleaseEntry> entries,
        int omittedCount)
    {
        var container = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(0, 4, 0, 0),
        };

        var headerGrid = new Grid { Margin = new Thickness(2, 0, 2, 0) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var heading = new TextBlock
        {
            Style = (Style)Resources["SectionTitleStyle"],
            Text = "同时包含以下版本",
        };
        var countText = new TextBlock
        {
            Style = (Style)Resources["SectionCountStyle"],
            Text = $"{entries.Count + omittedCount} 个版本",
        };

        Grid.SetColumn(heading, 0);
        Grid.SetColumn(countText, 1);
        headerGrid.Children.Add(heading);
        headerGrid.Children.Add(countText);
        container.Children.Add(headerGrid);

        foreach (var entry in entries)
        {
            container.Children.Add(BuildPreviousReleaseExpander(entry));
        }

        if (omittedCount > 0)
        {
            container.Children.Add(new TextBlock
            {
                Style = (Style)Resources["SectionCountStyle"],
                Margin = new Thickness(2, 2, 0, 0),
                Text = $"另有 {omittedCount} 个更早版本未展开，可在发布页面查看完整记录。",
            });
        }

        return container;
    }

    private Expander BuildPreviousReleaseExpander(UpdateReleaseEntry entry)
    {
        var header = new StackPanel { Spacing = 2, Padding = new Thickness(0, 2, 0, 2) };

        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
        };
        titleRow.Children.Add(new TextBlock
        {
            Style = (Style)Resources["ItemTitleStyle"],
            Text = entry.VersionLabel,
        });

        if (!string.IsNullOrEmpty(entry.Document.Date))
        {
            titleRow.Children.Add(new TextBlock
            {
                Style = (Style)Resources["SectionCountStyle"],
                Text = entry.Document.Date,
            });
        }

        header.Children.Add(titleRow);

        var preview = entry.Document.Summary.FirstOrDefault()?.Text;
        if (!string.IsNullOrEmpty(preview))
        {
            header.Children.Add(new TextBlock
            {
                Style = (Style)Resources["ItemBodyStyle"],
                Text = preview,
                MaxLines = 1,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }

        var body = new StackPanel { Spacing = 12 };
        AppendDocumentBody(body, entry.Document);

        return new Expander
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsExpanded = false,
            Header = header,
            Content = body,
        };
    }

    /// <summary>兼容旧接口：把平铺行转成结构化文档展示。</summary>
    public void SetLines(IReadOnlyList<ReleaseNoteLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (lines.Count == 0)
        {
            SetDocument(ReleaseNoteDocument.Empty);
            return;
        }

        var summary = new List<ReleaseNoteLine>();
        var sections = new List<ReleaseNoteSection>();
        string? title = null;
        List<ReleaseNoteItem>? items = null;
        List<ReleaseNoteLine>? extras = null;

        void Flush()
        {
            if (title is null) return;
            sections.Add(new ReleaseNoteSection(title, ReleaseNoteCategory.Other, items ?? [], extras ?? []));
        }

        foreach (var line in lines)
        {
            if (line.Kind == ReleaseNoteLineKind.Heading)
            {
                Flush();
                title = line.Text.Trim();
                items = [];
                extras = [];
                continue;
            }

            if (title is null)
            {
                summary.Add(line);
                continue;
            }

            if (line.Kind == ReleaseNoteLineKind.Bullet)
            {
                items!.Add(new ReleaseNoteItem(null, line.Spans));
            }
            else
            {
                extras!.Add(line);
            }
        }

        Flush();
        SetDocument(new ReleaseNoteDocument(null, summary, sections));
    }

    /// <summary>开篇导语块：浅表面底 + 左侧强调色竖条。</summary>
    private Border BuildSummaryBlock(IReadOnlyList<ReleaseNoteLine> lines)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var bar = new Border { Style = (Style)Resources["QuoteBarStyle"], Margin = new Thickness(0, 2, 0, 2) };
        var content = new StackPanel { Spacing = 6 };

        foreach (var line in lines)
        {
            var block = new TextBlock
            {
                Style = (Style)Resources[line.Kind == ReleaseNoteLineKind.Quote ? "QuoteTextStyle" : "SummaryTextStyle"],
            };
            AddSpans(block, line.Spans);
            content.Children.Add(block);
        }

        Grid.SetColumn(bar, 0);
        Grid.SetColumn(content, 1);
        grid.Children.Add(bar);
        grid.Children.Add(content);

        return new Border
        {
            Style = (Style)Resources["SummarySurfaceStyle"],
            Child = grid,
        };
    }

    private FrameworkElement BuildSection(ReleaseNoteSection section)
    {
        var container = new StackPanel { Spacing = 6 };
        container.Children.Add(BuildSectionHeader(section));

        if (section.Items.Count > 0)
        {
            var twoLine = section.Category == ReleaseNoteCategory.Added
                          && section.Items.Any(item => !string.IsNullOrEmpty(item.Title));

            container.Children.Add(BuildSectionCard(section, twoLine));
        }

        foreach (var extra in section.ExtraLines)
        {
            var block = new TextBlock
            {
                Style = (Style)Resources[extra.Kind == ReleaseNoteLineKind.Quote ? "QuoteTextStyle" : "ItemBodyStyle"],
                Margin = new Thickness(2, 2, 0, 0),
            };
            AddSpans(block, extra.Spans);
            container.Children.Add(block);
        }

        return container;
    }

    private FrameworkElement BuildSectionHeader(ReleaseNoteSection section)
    {
        var grid = new Grid { Margin = new Thickness(2, 0, 2, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            VerticalAlignment = VerticalAlignment.Center,
        };
        left.Children.Add(new Border { Style = (Style)Resources[DotStyleFor(section.Category)] });
        left.Children.Add(new TextBlock
        {
            Style = (Style)Resources["SectionTitleStyle"],
            Text = section.Title,
        });

        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        if (section.Items.Count > 0)
        {
            var count = new TextBlock
            {
                Style = (Style)Resources["SectionCountStyle"],
                Text = $"{section.Items.Count} 项",
            };
            Grid.SetColumn(count, 1);
            grid.Children.Add(count);
        }

        return grid;
    }

    private Border BuildSectionCard(ReleaseNoteSection section, bool twoLine)
    {
        var stack = new StackPanel();
        var cardStyleKey = section.Category is ReleaseNoteCategory.Breaking or ReleaseNoteCategory.KnownIssues
            ? "WarningCardStyle"
            : "SectionCardStyle";

        for (var i = 0; i < section.Items.Count; i++)
        {
            if (i > 0)
            {
                stack.Children.Add(new Border { Style = (Style)Resources["RowDividerStyle"] });
            }

            stack.Children.Add(twoLine
                ? BuildTwoLineRow(section.Items[i])
                : BuildInlineRow(section.Items[i]));
        }

        return new Border
        {
            Style = (Style)Resources[cardStyleKey],
            Child = stack,
        };
    }

    /// <summary>「新增」条目：粗体标题在上、次级说明在下，层次清晰且无空白浪费。</summary>
    private FrameworkElement BuildTwoLineRow(ReleaseNoteItem item)
    {
        var stack = new StackPanel
        {
            Padding = new Thickness(14, 10, 14, 10),
            Spacing = 2,
        };

        if (!string.IsNullOrEmpty(item.Title))
        {
            stack.Children.Add(new TextBlock
            {
                Style = (Style)Resources["ItemTitleStyle"],
                Text = item.Title,
            });
        }

        var body = new TextBlock { Style = (Style)Resources["ItemBodyStyle"] };
        AddSpans(body, item.BodySpans);
        stack.Children.Add(body);
        return stack;
    }

    /// <summary>「变更 / 修复 / 已知问题」条目：粗体前置词与正文同行，紧凑利落。</summary>
    private FrameworkElement BuildInlineRow(ReleaseNoteItem item)
    {
        var text = new TextBlock
        {
            Style = (Style)Resources["ItemTitleStyle"],
            FontWeight = FontWeights.Normal,
            Margin = new Thickness(14, 9, 14, 9),
        };

        if (!string.IsNullOrEmpty(item.Title))
        {
            text.Inlines.Add(new Run
            {
                Text = item.Title + "  ",
                FontWeight = FontWeights.Bold,
            });
        }

        AddSpans(text, item.BodySpans);
        return text;
    }

    private static string DotStyleFor(ReleaseNoteCategory category) => category switch
    {
        ReleaseNoteCategory.Added => "DotAddedStyle",
        ReleaseNoteCategory.Performance => "DotAddedStyle",
        ReleaseNoteCategory.Fixed => "DotFixedStyle",
        ReleaseNoteCategory.Breaking => "DotWarningStyle",
        ReleaseNoteCategory.KnownIssues => "DotWarningStyle",
        _ => "DotNeutralStyle",
    };

    private static void AddSpans(TextBlock block, IReadOnlyList<ReleaseNoteSpan> spans)
    {
        foreach (var span in spans)
        {
            var run = new Run
            {
                Text = span.Text,
                FontWeight = span.IsBold ? FontWeights.Bold : FontWeights.Normal,
            };

            if (span.IsCode)
            {
                run.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                run.FontSize = 12.5;
            }

            block.Inlines.Add(run);
        }
    }
}
