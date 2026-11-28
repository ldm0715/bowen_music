import fs from 'node:fs';
import path from 'node:path';

export interface ChangelogBullet {
  category: string;
  title?: string;
  text: string;
}

export interface ChangelogEntry {
  version: string;
  tag: string;
  date: string;
  summary: string;
  items: ChangelogBullet[];
  releaseUrl: string;
}

const REPO_URL = 'https://github.com/ldm0715/bowen_music';

// 清理常见的行内 Markdown 语法，保留干净的纯文本供页面安全渲染。
function stripInlineMarkdown(raw: string): string {
  return raw
    .replace(/\[([^\]]+)\]\([^)]+\)/g, '$1')
    .replace(/`([^`]+)`/g, '$1')
    .replace(/\*\*([^*]+)\*\*/g, '$1')
    .replace(/\s+/g, ' ')
    .trim();
}

export function parseReleaseBody(body: string): { summary: string; items: ChangelogBullet[] } {
  const withoutHeading = body.replace(/^\s*##\s+[^\n]*\n+/, '');
  const withoutChecksums = withoutHeading
    .replace(/^###\s+校验[\s\S]*$/m, '')
    .replace(/<!--CHECKSUMS-->/g, '')
    .trim();

  const sections = withoutChecksums.split(/^###\s+/m);
  const summaryLines = (sections[0] ?? '')
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line.length > 0 && !line.startsWith('>'));

  const summary = stripInlineMarkdown(summaryLines.join(' '));
  const items: ChangelogBullet[] = [];

  for (let i = 1; i < sections.length; i += 1) {
    const block = sections[i];
    const [rawCategory, ...rest] = block.split(/\r?\n/);
    const category = rawCategory.trim();
    if (!category || category === '校验' || category === '致谢') {
      continue;
    }

    for (const line of rest) {
      const trimmed = line.trim();
      if (!trimmed.startsWith('- ')) {
        continue;
      }

      const content = trimmed.slice(2).trim();
      const boldSplit = content.match(/^\*\*([^*]+)\*\*\s*(?:——|—|--|-|：|:)\s*(.+)$/);
      if (boldSplit) {
        items.push({
          category,
          title: stripInlineMarkdown(boldSplit[1]),
          text: stripInlineMarkdown(boldSplit[2]),
        });
      } else {
        items.push({
          category,
          text: stripInlineMarkdown(content),
        });
      }
    }
  }

  return { summary, items };
}

export function readRecentChangelog(limit = 3): ChangelogEntry[] {
  const changelogPath = path.resolve(process.cwd(), '../changes.md');
  const raw = fs.readFileSync(changelogPath, 'utf8');
  const headingRegex = /^##\s+([0-9]+\.[0-9]+\.[0-9]+)\s*(?:—|--|-)\s*([0-9]{4}-[0-9]{2}-[0-9]{2})\s*$/gm;

  const matches: Array<{ version: string; date: string; start: number; bodyStart: number }> = [];
  let match: RegExpExecArray | null;
  while ((match = headingRegex.exec(raw)) !== null) {
    matches.push({
      version: match[1],
      date: match[2],
      start: match.index,
      bodyStart: match.index + match[0].length,
    });
  }

  return matches.slice(0, limit).map((item, idx) => {
    const nextStart = matches[idx + 1]?.start ?? raw.length;
    const body = raw.slice(item.bodyStart, nextStart);
    const parsed = parseReleaseBody(body);
    const tag = `v${item.version}`;

    return {
      version: item.version,
      tag,
      date: item.date,
      summary: parsed.summary,
      items: parsed.items,
      releaseUrl: `${REPO_URL}/releases/tag/${tag}`,
    };
  });
}
