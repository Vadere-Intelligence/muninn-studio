// Shared by scripts/dist.mjs, scripts/win-deps.mjs and scripts/dist-mac.mjs: pinned downloads (SHA-256 checked), the disc-menu fonts,
// the licence texts every installer carries, and the one-line OpenBDAuth patch. Nothing downloaded here is ever committed.
import { createHash } from 'node:crypto';
import { copyFileSync, existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';

export function sha256(file) {
  return createHash('sha256').update(readFileSync(file)).digest('hex');
}

const RETRY_WAITS_MS = [5_000, 15_000, 45_000];
const LONGEST_WAIT_MS = 120_000;

/** How long to wait before trying again: what the server asks for in Retry-After (seconds or a date), up to two minutes, or the usual wait. */
function retryWait(header, usual) {
  if (!header) {
    return usual;
  }
  const asked = /^\d+$/.test(header) ? Number(header) * 1000 : Date.parse(header) - Date.now();
  return Number.isFinite(asked) ? Math.min(Math.max(asked, usual), LONGEST_WAIT_MS) : usual;
}

/**
 * The bytes of url. A busy server (429, 408, 5xx) or a cut connection is tried again after each of `waits`; any other answer, such as a 404,
 * fails at once, because asking again would not change it.
 * @param {string} url
 * @param {number[]} waits
 */
export async function fetchWithRetries(url, waits = RETRY_WAITS_MS) {
  for (let attempt = 0; ; attempt++) {
    let problem;
    let retryAfter = null;
    try {
      const res = await fetch(url, { redirect: 'follow' });
      if (res.ok) {
        return Buffer.from(await res.arrayBuffer());
      }
      problem = new Error(`${url}: HTTP ${res.status}`);
      if (res.status !== 429 && res.status !== 408 && res.status < 500) {
        attempt = waits.length;
      }
      retryAfter = res.headers.get('retry-after');
    } catch (error) {
      problem = new Error(`${url}: ${error.cause?.message ?? error.message}`, { cause: error });
    }
    if (attempt >= waits.length) {
      throw problem;
    }
    const wait = retryWait(retryAfter, waits[attempt]);
    console.log(`${problem.message}; trying again in ${Math.round(wait / 1000)} s`);
    await new Promise((resolve) => setTimeout(resolve, wait));
  }
}

/**
 * Downloads entry.url into the cache (named by its hash, so two pins never collide) and checks entry.sha256. A cached file is reused when its hash
 * still matches. A mismatch deletes the file and throws.
 * @param {{ url: string, sha256: string }} entry
 * @param {string} cacheDir
 */
export async function download(entry, cacheDir) {
  mkdirSync(cacheDir, { recursive: true });
  const file = path.join(cacheDir, entry.sha256.slice(0, 16) + '-' + decodeURIComponent(path.basename(new URL(entry.url).pathname)));
  if (existsSync(file) && sha256(file) === entry.sha256) {
    return file;
  }
  console.log(`download ${entry.url}`);
  writeFileSync(file, await fetchWithRetries(entry.url));
  const actual = sha256(file);
  if (actual !== entry.sha256) {
    rmSync(file, { force: true });
    throw new Error(`${entry.url}: SHA-256 is ${actual}, the manifest pins ${entry.sha256}`);
  }
  return file;
}

function sharedManifest(root) {
  return JSON.parse(readFileSync(path.join(root, 'scripts', 'shared-deps.json'), 'utf8'));
}

/** The two Noto Sans files of the disc menus and their OFL text, into <stage>/fonts. The same pinned files on every OS. */
export async function fetchFonts(root, stage, cacheDir) {
  const fonts = path.join(stage, 'fonts');
  mkdirSync(fonts, { recursive: true });
  for (const [name, entry] of Object.entries(sharedManifest(root).fonts.files)) {
    copyFileSync(await download(entry, cacheDir), path.join(fonts, name));
  }
}

/** Copies the named licence texts of scripts/shared-deps.json (and the committed ones in scripts/licenses/) into dir. */
export async function fetchLicenses(root, names, dir, cacheDir) {
  const manifest = sharedManifest(root).licenses;
  mkdirSync(dir, { recursive: true });
  for (const name of names) {
    const committed = path.join(root, 'scripts', 'licenses', name);
    if (existsSync(committed)) {
      copyFileSync(committed, path.join(dir, name));
    } else if (manifest[name]) {
      copyFileSync(await download(manifest[name], cacheDir), path.join(dir, name));
    } else {
      throw new Error(`No licence text called ${name} in scripts/shared-deps.json or scripts/licenses/`);
    }
  }
}

/** Fails the build when a file that must ship with a program is missing (a missing licence is never only a warning). */
export function requireFiles(dir, names, what) {
  for (const f of names) {
    if (!existsSync(path.join(dir, f))) {
      throw new Error(`${what}: ${f} is missing from ${dir}; it must ship with the program.`);
    }
  }
}

const DEMUX_OLD = '--no-pcr-on-video-pid --new-audio-pes --demux --vbr';
const DEMUX_NEW = '--no-pcr-on-video-pid --new-audio-pes --vbr';

/**
 * The one-word patch Muninn applies to OpenBDAuth so the tsMuxeR fork accepts its menu clips: `--demux` is removed from one tsMuxer meta line
 * of modules/menu_author.py. Applied at build time on Windows and macOS (the server repeats it at run time only when the file is still unpatched,
 * which is the case on Linux, where OpenBDAuth is installed separately). Apache-2.0 section 4(b): the changed file says so in a comment, and
 * MUNINN-CHANGES.txt next to OpenBDAuth's LICENSE says what was changed. Idempotent.
 */
export function applyDemuxPatch(obdaDir) {
  const file = path.join(obdaDir, 'modules', 'menu_author.py');
  const text = readFileSync(file, 'utf8');
  if (!text.includes(DEMUX_OLD)) {
    return false;
  }
  const note = '# Modified by Muninn: "--demux" removed from the tsMuxer meta line below (see MUNINN-CHANGES.txt).\n';
  writeFileSync(file, note + text.replace(DEMUX_OLD, DEMUX_NEW));
  writeFileSync(
    path.join(obdaDir, 'MUNINN-CHANGES.txt'),
    [
      'Changes made by Muninn to this copy of OpenBDAuth',
      '',
      'This folder is OpenBDAuth as published by its author (https://github.com/ZClassified/OpenBDAuth), with one change:',
      '',
      '  modules/menu_author.py: in the tsMuxer meta line of the menu clips, the option "--demux" was removed,',
      `  so "${DEMUX_OLD}" reads "${DEMUX_NEW}".`,
      '  A comment on the first line of that file says the file was modified.',
      '',
      'Reason: the tsMuxeR build bundled with Muninn rejects "--demux" together with "--blu-ray" for those clips.',
      'Nothing else was changed. OpenBDAuth is distributed under its own licence (LICENSE in this folder):',
      'Apache License 2.0 with the Commons Clause and an additional condition of its licensor. It may be redistributed',
      'free of charge; it may not be sold, alone or bundled.',
      '',
    ].join('\n'),
  );
  return true;
}
