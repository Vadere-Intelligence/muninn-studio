import { existsSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));

export const appDir = path.resolve(here, '..', '..');
export const repoDir = path.resolve(appDir, '..');
export const home = os.homedir();
/** Sample library (photos, videos, songs) shared by every review. */
export const libraryDir = process.env.E2E_LIBRARY ?? path.join(home, 'projects', 'photostory-media');
export const e2eRoot = process.env.E2E_OUT ?? path.join(home, 'projects', 'photostory', 'out', 'e2e');

/** One folder per run; set once by the Playwright config so every worker agrees on it. */
export function runName(): string {
  if (!process.env.E2E_RUN) {
    const d = new Date();
    const p = (n: number): string => String(n).padStart(2, '0');
    process.env.E2E_RUN = `${d.getFullYear()}${p(d.getMonth() + 1)}${p(d.getDate())}-${p(d.getHours())}${p(d.getMinutes())}${p(d.getSeconds())}`;
  }
  return process.env.E2E_RUN;
}

export const runDir = (): string => path.join(e2eRoot, runName());
/** Generated test media; kept between runs so the analysis cache (keyed by file hash) stays valid. */
export const mediaDir = path.join(e2eRoot, '_media');
/** Cache shared by every spec of a run (thumbnails, proxies). */
export const cacheDir = (): string => path.join(runDir(), '_cache');
/** Project written by the "create" spec; the other specs open a copy of it. */
export const baseProject = (): string => path.join(runDir(), '_base', 'base.muninn.json');

/**
 * Developer convenience, never shipped: without MUNINN_TOOLS the e2e runs use the developer's own tools folder (models, piper, whisper...) when it exists.
 * Set MUNINN_TOOLS yourself to use another one.
 */
export function devToolsEnv(): Record<string, string> {
  const own = process.env.MUNINN_TOOLS;
  if (own && own.trim()) {
    return {};
  }
  const folder = path.join(home, 'projects', 'photostory-tools');
  return existsSync(folder) ? { MUNINN_TOOLS: folder } : {};
}
