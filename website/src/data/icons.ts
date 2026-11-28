import fs from 'node:fs';
import path from 'node:path';

const ICON_DIR = path.resolve(
  process.cwd(),
  'node_modules/@fluentui/svg-icons/icons',
);

const iconCache = new Map<string, string>();

// 从 @fluentui/svg-icons 读取原生 Fluent 图标，与 WinUI 3 客户端图标风格保持一致。
export function getFluentIcon(name: string, size: 20 | 24 = 20): string {
  const key = `${name}_${size}_regular`;
  const cached = iconCache.get(key);
  if (cached) {
    return cached;
  }

  const filePath = path.join(ICON_DIR, `${key}.svg`);
  const svg = fs
    .readFileSync(filePath, 'utf8')
    .replace(/\sfill="(?!none")[^"]*"/g, ' fill="currentColor"')
    .replace(/<svg\b/, '<svg aria-hidden="true" focusable="false" fill="currentColor"');

  iconCache.set(key, svg);
  return svg;
}
