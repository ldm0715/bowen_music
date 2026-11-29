import { defineConfig } from 'astro/config';

// 优先使用显式 SITE_URL，其次使用 Vercel 自动注入的生产域名或预览域名。
const rawSite =
  process.env.SITE_URL ||
  (process.env.VERCEL_PROJECT_PRODUCTION_URL
    ? `https://${process.env.VERCEL_PROJECT_PRODUCTION_URL}`
    : process.env.VERCEL_URL
      ? `https://${process.env.VERCEL_URL}`
      : 'http://localhost:4321');

export default defineConfig({
  site: rawSite,
  base: '/',
  output: 'static',
  trailingSlash: 'ignore',
  build: {
    format: 'file',
  },
});
