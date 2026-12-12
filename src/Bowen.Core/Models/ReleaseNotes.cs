namespace Bowen.Core.Models;

/// <summary>发布说明里一行的形态。</summary>
public enum ReleaseNoteLineKind
{
    /// <summary><c>### 新增</c> 这类小标题。</summary>
    Heading,

    /// <summary><c>- …</c> 这类项目符号。</summary>
    Bullet,

    /// <summary>普通段落。</summary>
    Paragraph,

    /// <summary><c>&gt; …</c> 这类引用块。</summary>
    Quote,
}

/// <summary>行内的一段。正文里只用到了粗体与行内代码两种行内标记。</summary>
public sealed record ReleaseNoteSpan(string Text, bool IsBold, bool IsCode = false);

/// <summary>发布说明里的一行，已切成可直接渲染的片段。</summary>
public sealed record ReleaseNoteLine(ReleaseNoteLineKind Kind, IReadOnlyList<ReleaseNoteSpan> Spans)
{
    /// <summary>整行的纯文本。给无障碍名称与搜索用。</summary>
    public string Text => string.Concat(Spans.Select(span => span.Text));
}

/// <summary>发布说明小节的语义类别，决定胶囊配色与排版形态。</summary>
public enum ReleaseNoteCategory
{
    /// <summary>新增功能。</summary>
    Added,

    /// <summary>体验或行为变更。</summary>
    Changed,

    /// <summary>问题修复。</summary>
    Fixed,

    /// <summary>性能优化。</summary>
    Performance,

    /// <summary>破坏性变更或移除项。</summary>
    Breaking,

    /// <summary>已知问题或注意事项。</summary>
    KnownIssues,

    /// <summary>其它未归类小节。</summary>
    Other,
}

/// <summary>
/// 小节里的一条变更。命中「**标题** —— 正文」形态时拆成标题与正文片段，
/// 否则 <see cref="Title"/> 为空、整行留在 <see cref="BodySpans"/> 里。
/// </summary>
public sealed record ReleaseNoteItem(string? Title, IReadOnlyList<ReleaseNoteSpan> BodySpans)
{
    public string BodyText => string.Concat(BodySpans.Select(span => span.Text));
}

/// <summary>发布说明里的一个分类小节（对应一个 <c>### 标题</c>）。</summary>
public sealed record ReleaseNoteSection(
    string Title,
    ReleaseNoteCategory Category,
    IReadOnlyList<ReleaseNoteItem> Items,
    IReadOnlyList<ReleaseNoteLine> ExtraLines);

/// <summary>
/// 结构化的发布说明，供更新对话框做卡片与分类胶囊排版。
/// </summary>
public sealed record ReleaseNoteDocument(
    string? Date,
    IReadOnlyList<ReleaseNoteLine> Summary,
    IReadOnlyList<ReleaseNoteSection> Sections)
{
    public static readonly ReleaseNoteDocument Empty = new(null, [], []);

    public bool IsEmpty => Summary.Count == 0 && Sections.Count == 0;
}

/// <summary>
/// 把 Release 正文切成可渲染的行。
/// </summary>
/// <remarks>
/// <para>
/// <b>只支持五种语法</b>（<c>###</c> 小标题、<c>-</c> 项目符号、<c>**粗体**</c>、
/// <c>`行内代码`</c>、<c>&gt;</c> 引用），因为 <c>changes.md</c> 的正文就只用这些。
/// 为此引入一整套 markdown 解析与渲染不划算 ——
/// 本项目对体积是计较的（见 <c>docs/size-optimization.md</c>）。
/// </para>
/// <para>
/// <b>两处刻意的截断：</b>
/// <list type="bullet">
/// <item>开头的 <c>## &lt;版本号&gt; — &lt;日期&gt;</c> 不显示 —— 版本号对话框自己有一处，重复一遍是噪音；</item>
/// <item><c>### 校验</c> 及其后的 SHA-256 表格整段丢掉 —— 校验和是应用自己用的，不是给用户读的。</item>
/// </list>
/// </para>
/// <para>
/// <b>纯函数</b>：喂一段真实正文就能离线单测，不必联网、也不必真的发一个版本。
/// </para>
/// </remarks>
public static class ReleaseNotes
{
    /// <summary>正文里「校验」那一节的标题。它之后的内容一律不显示。</summary>
    private const string ChecksumSectionHeading = "### 校验";

    public static IReadOnlyList<ReleaseNoteLine> Parse(string? body)
    {
        var result = new List<ReleaseNoteLine>();

        if (string.IsNullOrWhiteSpace(body))
        {
            return result;
        }

        var lines = body.Replace("\r\n", "\n").Split('\n');

        // 从版本标题之后开始。找不到标题（正文是手写的、或格式变了）就从头开始，
        // 宁可多显示一行，也不要给用户一个空白面板。
        var start = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("## ", StringComparison.Ordinal))
            {
                start = i + 1;
                break;
            }
        }

        for (var i = start; i < lines.Length; i++)
        {
            var line = lines[i].Trim();

            if (line.Length == 0 || line.StartsWith('|') || IsHorizontalRule(line))
            {
                continue;
            }

            if (line.StartsWith(ChecksumSectionHeading, StringComparison.Ordinal))
            {
                break;
            }

            if (TryReadQuote(line, out var quote))
            {
                // 连续多行引用属于同一段，合并成一行，否则每行都会单独占一段间距。
                while (i + 1 < lines.Length && TryReadQuote(lines[i + 1].Trim(), out var next))
                {
                    i++;
                    quote = quote.Length == 0 ? next : $"{quote} {next}";
                }

                result.Add(new ReleaseNoteLine(ReleaseNoteLineKind.Quote, ParseSpans(quote)));
                continue;
            }

            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                result.Add(new ReleaseNoteLine(ReleaseNoteLineKind.Heading, ParseSpans(line[4..].Trim())));
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                result.Add(new ReleaseNoteLine(ReleaseNoteLineKind.Bullet, ParseSpans(line[2..].Trim())));
                continue;
            }

            result.Add(new ReleaseNoteLine(ReleaseNoteLineKind.Paragraph, ParseSpans(line)));
        }

        return result;
    }

    /// <summary>
    /// 把 Release 正文解析为结构化文档（日期、开篇概要、按分类分组的小节）。
    /// </summary>
    public static ReleaseNoteDocument ParseDocument(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return ReleaseNoteDocument.Empty;
        }

        var date = ExtractDate(body);
        var lines = Parse(body);
        if (lines.Count == 0)
        {
            return date is null ? ReleaseNoteDocument.Empty : new ReleaseNoteDocument(date, [], []);
        }

        var summary = new List<ReleaseNoteLine>();
        var sections = new List<ReleaseNoteSection>();

        string? currentTitle = null;
        List<ReleaseNoteItem>? currentItems = null;
        List<ReleaseNoteLine>? currentExtras = null;

        void FlushSection()
        {
            if (currentTitle is null)
            {
                return;
            }

            sections.Add(new ReleaseNoteSection(
                currentTitle,
                ClassifySection(currentTitle),
                currentItems ?? [],
                currentExtras ?? []));
        }

        foreach (var line in lines)
        {
            if (line.Kind == ReleaseNoteLineKind.Heading)
            {
                FlushSection();
                currentTitle = line.Text.Trim();
                currentItems = [];
                currentExtras = [];
                continue;
            }

            if (currentTitle is null)
            {
                summary.Add(line);
                continue;
            }

            if (line.Kind == ReleaseNoteLineKind.Bullet)
            {
                currentItems!.Add(SplitBullet(line.Spans));
            }
            else
            {
                currentExtras!.Add(line);
            }
        }

        FlushSection();
        return new ReleaseNoteDocument(date, summary, sections);
    }

    /// <summary>
    /// 从首条 <c>## 版本号 — YYYY-MM-DD</c> 提取发布日期；找不到返回 <c>null</c>。
    /// </summary>
    private static string? ExtractDate(string body)
    {
        var lines = body.Replace("\r\n", "\n").Split('\n');
        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();
            if (!trimmed.StartsWith("## ", StringComparison.Ordinal))
            {
                continue;
            }

            var heading = trimmed[3..].Trim();
            foreach (var separator in new[] { "——", "—", "--", " - " })
            {
                var idx = heading.IndexOf(separator, StringComparison.Ordinal);
                if (idx >= 0)
                {
                    var candidate = heading[(idx + separator.Length)..].Trim();
                    return candidate.Length > 0 ? candidate : null;
                }
            }

            return null;
        }

        return null;
    }

    /// <summary>按小节标题归类，兼容中英文与常见别名。</summary>
    private static ReleaseNoteCategory ClassifySection(string title)
    {
        if (title.Contains("破坏", StringComparison.Ordinal)
            || title.Contains("移除", StringComparison.Ordinal)
            || title.Contains("Breaking", StringComparison.OrdinalIgnoreCase)
            || title.Contains("Removed", StringComparison.OrdinalIgnoreCase))
        {
            return ReleaseNoteCategory.Breaking;
        }

        if (title.Contains("已知", StringComparison.Ordinal)
            || title.Contains("注意", StringComparison.Ordinal)
            || title.Contains("Known", StringComparison.OrdinalIgnoreCase))
        {
            return ReleaseNoteCategory.KnownIssues;
        }

        if (title.Contains("性能", StringComparison.Ordinal)
            || title.Contains("优化", StringComparison.Ordinal)
            || title.Contains("Performance", StringComparison.OrdinalIgnoreCase))
        {
            return ReleaseNoteCategory.Performance;
        }

        if (title.Contains("新增", StringComparison.Ordinal)
            || title.Contains("新功能", StringComparison.Ordinal)
            || title.Contains("Added", StringComparison.OrdinalIgnoreCase)
            || title.Contains("Feature", StringComparison.OrdinalIgnoreCase))
        {
            return ReleaseNoteCategory.Added;
        }

        if (title.Contains("修复", StringComparison.Ordinal)
            || title.Contains("Fix", StringComparison.OrdinalIgnoreCase))
        {
            return ReleaseNoteCategory.Fixed;
        }

        if (title.Contains("变更", StringComparison.Ordinal)
            || title.Contains("改进", StringComparison.Ordinal)
            || title.Contains("调整", StringComparison.Ordinal)
            || title.Contains("Changed", StringComparison.OrdinalIgnoreCase))
        {
            return ReleaseNoteCategory.Changed;
        }

        return ReleaseNoteCategory.Other;
    }

    /// <summary>
    /// 若项目符号以粗体短语开头并紧跟分隔符（—— / — / ： / : / -），拆出独立标题与正文。
    /// </summary>
    private static ReleaseNoteItem SplitBullet(IReadOnlyList<ReleaseNoteSpan> spans)
    {
        if (spans.Count < 2 || !spans[0].IsBold || spans[0].IsCode)
        {
            return new ReleaseNoteItem(null, spans);
        }

        var title = spans[0].Text.Trim();
        if (title.Length == 0)
        {
            return new ReleaseNoteItem(null, spans);
        }

        var second = spans[1];
        if (second.IsBold || second.IsCode)
        {
            return new ReleaseNoteItem(null, spans);
        }

        var trimmedSecond = second.Text.TrimStart();
        string? remainder = null;
        foreach (var sep in new[] { "——", "—", "：", ":", "--", "- " })
        {
            if (trimmedSecond.StartsWith(sep, StringComparison.Ordinal))
            {
                remainder = trimmedSecond[sep.Length..].TrimStart();
                break;
            }
        }

        if (remainder is null)
        {
            return new ReleaseNoteItem(null, spans);
        }

        var body = new List<ReleaseNoteSpan>(spans.Count - 1);
        if (remainder.Length > 0)
        {
            body.Add(new ReleaseNoteSpan(remainder, IsBold: false));
        }

        for (var i = 2; i < spans.Count; i++)
        {
            body.Add(spans[i]);
        }

        return body.Count == 0
            ? new ReleaseNoteItem(null, spans)
            : new ReleaseNoteItem(title, body);
    }

    /// <summary>把 <c>**x**</c> 与 <c>`x`</c> 切成片段，其余按普通文本处理。</summary>
    /// <remarks>
    /// <b>不成对的标记按普通字符处理</b>：后面的内容翻不回原状，就停在标记处，
    /// 不会因为正文里少写一个星号或反引号就丢掉半行字。
    /// 行内代码优先于粗体，代码里的 <c>**</c> 不再当作粗体标记。
    /// </remarks>
    private static List<ReleaseNoteSpan> ParseSpans(string text)
    {
        var spans = new List<ReleaseNoteSpan>();
        var bold = false;
        var start = 0;

        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '`')
            {
                var close = text.IndexOf('`', i + 1);
                if (close < 0)
                {
                    continue;   // 未闭合，按普通字符处理
                }

                if (i > start)
                {
                    spans.Add(new ReleaseNoteSpan(text[start..i], bold));
                }

                spans.Add(new ReleaseNoteSpan(text[(i + 1)..close], IsBold: false, IsCode: true));
                i = close;
                start = i + 1;
                continue;
            }

            if (text[i] != '*' || i + 1 >= text.Length || text[i + 1] != '*')
            {
                continue;
            }

            if (i > start)
            {
                spans.Add(new ReleaseNoteSpan(text[start..i], bold));
            }

            bold = !bold;
            i++;                // 吃掉第二个星号，循环那次自增再跨过它
            start = i + 1;
        }

        if (start < text.Length)
        {
            spans.Add(new ReleaseNoteSpan(text[start..], bold));
        }

        return spans;
    }

    /// <summary>认出 <c>&gt;</c> 引用行，返回去掉标记后的内容。</summary>
    private static bool TryReadQuote(string line, out string content)
    {
        if (line.Length > 0 && line[0] == '>')
        {
            content = line[1..].Trim();
            return true;
        }

        content = "";
        return false;
    }

    private static bool IsHorizontalRule(string line) =>
        line is "---" or "***" or "___";
}
