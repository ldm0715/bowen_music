import type { ImageMetadata } from 'astro';

export type ScreenshotSlot =
  | 'main'
  | 'lyrics'
  | 'lyrics-styles'
  | 'desktop-lyrics'
  | 'mini-player'
  | 'tray-panel'
  | 'customize'
  | 'customize-bg'
  | 'comments'
  | 'effects'
  | 'memory'
  | 'poster';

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

export function getScreenshot(slot: ScreenshotSlot): ImageMetadata | undefined {
  return byName.get(slot);
}
