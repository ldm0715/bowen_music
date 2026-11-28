import fs from 'node:fs';
import path from 'node:path';

export interface ReleaseInfo {
  version: string;
  tag: string;
  repoUrl: string;
  releasesUrl: string;
  latestReleaseUrl: string;
  changelogUrl: string;
  docsUrl: string;
  licenseUrl: string;
  setupUrl: string;
  portableUrl: string;
  noRuntimePortableUrl: string;
  setupFileName: string;
  portableFileName: string;
  noRuntimePortableFileName: string;
}

const REPO_URL = 'https://github.com/ldm0715/bowen_music';

function readAppVersion(): string {
  const propsPath = path.resolve(process.cwd(), '../src/Directory.Build.props');
  const raw = fs.readFileSync(propsPath, 'utf8');
  const match = raw.match(/<Version>([^<]+)<\/Version>/);
  if (!match) {
    throw new Error(`Unable to read <Version> from ${propsPath}`);
  }
  return match[1].trim();
}

export function getReleaseInfo(): ReleaseInfo {
  const version = readAppVersion();
  const tag = `v${version}`;
  const downloadBase = `${REPO_URL}/releases/download/${tag}`;

  const setupFileName = `BowenMusic_${version}_x64_setup.exe`;
  const portableFileName = `BowenMusic_${version}_x64_portable.zip`;
  const noRuntimePortableFileName = `BowenMusic_${version}_x64_noruntime_portable.zip`;

  return {
    version,
    tag,
    repoUrl: REPO_URL,
    releasesUrl: `${REPO_URL}/releases`,
    latestReleaseUrl: `${REPO_URL}/releases/tag/${tag}`,
    changelogUrl: `${REPO_URL}/blob/main/changes.md`,
    docsUrl: `${REPO_URL}/tree/main/docs`,
    licenseUrl: `${REPO_URL}/blob/main/LICENSE`,
    setupUrl: `${downloadBase}/${setupFileName}`,
    portableUrl: `${downloadBase}/${portableFileName}`,
    noRuntimePortableUrl: `${downloadBase}/${noRuntimePortableFileName}`,
    setupFileName,
    portableFileName,
    noRuntimePortableFileName,
  };
}
