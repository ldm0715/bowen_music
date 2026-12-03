import type { ImageMetadata } from 'astro';

export type ScreenshotSlot =
  | 'main'
  | 'mv'
  | 'lyrics'
  | 'lyrics-cover'
  | 'lyrics-vinyl'
  | 'lyrics-mp3'
  | 'lyrics-tapes'
  | 'desktop-lyrics'
  | 'mini-player'
  | 'tray-panel'
  | 'customize'
  | 'customize-bg'
  | 'background-cover'
  | 'background-customization'
  | 'background-solidcolor'
  | 'index-color-selection-for-cover'
  | 'index-customization'
  | 'index-solidcolor-from-cover'
  | 'comments'
  | 'comment1'
  | 'comment2'
  | 'comment3'
  | 'smtc'
  | 'lyricify-fusion1'
  | 'lyricify-fusion2'
  | 'gudong'
  | 'effects'
  | 'memory'
  | 'poster'
  | 'lyrics-poster'
  | 'weekly'
  | 'month-card'
  | 'month-report-card-dark'
  | 'month-report-card-light'
  | 'month-songs-card-dark'
  | 'month-songs-card-light';

// 自动扫描 src/assets/screenshots 下的图片；放入同名文件后无需改代码即可自动生效。
const modules = import.meta.glob<{ default: ImageMetadata }>(
  '../assets/screenshots/*.{png,webp,jpg,jpeg}',
  { eager: true },
);

const byName = new Map<string, ImageMetadata>();

for (const [filePath, mod] of Object.entries(modules)) {
  const fileName = filePath.split('/').pop() ?? '';
  const baseName = fileName.replace(/\.[^.]+$/, '').toLowerCase();
  byName.set(baseName, mod.default);
}

const ALIASES: Partial<Record<ScreenshotSlot, string[]>> = {
  'lyrics-cover': ['lyrics-cover', 'lyrics'],
  'lyrics-tapes': ['lyrics-tapes', 'lycris-tapes', 'lyrics-cassette'],
  'lyrics-poster': ['lyrics-poster', 'lyrics_poster'],
};

export function getScreenshot(slot: ScreenshotSlot): ImageMetadata | undefined {
  const candidates = ALIASES[slot] ?? [slot];
  for (const key of candidates) {
    const found = byName.get(key);
    if (found) {
      return found;
    }
  }
  return undefined;
}
