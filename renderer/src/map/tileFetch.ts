// Node side of the optional online map (export page and desktop app main process): fetches a tile politely and keeps it on disk.
// Usage policy of the tile service: a valid User-Agent that names the app, no bulk downloading, caching, and the attribution that mapDraw prints.
import { existsSync, mkdirSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import https from 'node:https';
import os from 'node:os';
import path from 'node:path';

/** Generic client name: no version, no user data. */
export const TILE_USER_AGENT = 'Muninn';
const DEFAULT_URL = 'https://tile.openstreetmap.org/{z}/{x}/{y}.png';
/** Tiles are reused for 30 days before they are asked for again. */
const MAX_AGE_MS = 30 * 24 * 3600 * 1000;
/** At most two requests at a time, at least this long between two requests. */
const SPACING_MS = 150;
/** A map tile is a few tens of KB: anything bigger is not a tile and is neither kept nor shown. */
export const MAX_TILE_BYTES = 1024 * 1024;

/** True for PNG or JPEG bytes (the tile services serve one or the other). */
export function looksLikeTile(bytes: Buffer): boolean {
  const png = bytes.length > 8 && bytes[0] === 0x89 && bytes[1] === 0x50 && bytes[2] === 0x4e && bytes[3] === 0x47;
  const jpeg = bytes.length > 3 && bytes[0] === 0xff && bytes[1] === 0xd8 && bytes[2] === 0xff;
  return png || jpeg;
}

/**
 * Where tiles are kept (`MUNINN_TILE_CACHE` wins): the platform's cache folder like every other cache (app/electron/platformPaths.ts):
 * Linux `$XDG_CACHE_HOME/muninn/tiles` (default `~/.cache`), Windows `%LOCALAPPDATA%\Muninn\tiles`, macOS `~/Library/Caches/Muninn/tiles`.
 */
export function defaultTileCache(platform: NodeJS.Platform = process.platform, env: Record<string, string | undefined> = process.env, home: string = os.homedir()): string {
  if (env.MUNINN_TILE_CACHE) {
    return env.MUNINN_TILE_CACHE;
  }
  if (platform === 'win32') {
    return path.win32.join(env.LOCALAPPDATA || path.win32.join(home, 'AppData', 'Local'), 'Muninn', 'tiles');
  }
  if (platform === 'darwin') {
    return path.posix.join(home, 'Library', 'Caches', 'Muninn', 'tiles');
  }
  return path.posix.join(env.XDG_CACHE_HOME || path.posix.join(home, '.cache'), 'muninn', 'tiles');
}

export function tileUrl(z: number, x: number, y: number): string {
  return (process.env.MUNINN_TILE_URL ?? DEFAULT_URL).replace('{z}', String(z)).replace('{x}', String(x)).replace('{y}', String(y));
}

export function validTile(z: number, x: number, y: number): boolean {
  return Number.isInteger(z) && Number.isInteger(x) && Number.isInteger(y) && z >= 1 && z <= 14 && x >= 0 && y >= 0 && x < 2 ** z && y < 2 ** z;
}

let chain: Promise<unknown> = Promise.resolve();
let active = 0;
let lastStart = 0;

function download(url: string): Promise<Buffer | null> {
  return new Promise((resolve) => {
    const req = https.get(url, { headers: { 'User-Agent': TILE_USER_AGENT }, timeout: 8000 }, (res) => {
      if (res.statusCode !== 200) {
        res.resume();
        resolve(null);
        return;
      }
      const declared = Number(res.headers['content-length'] ?? 0);
      if (declared > MAX_TILE_BYTES) {
        res.resume();
        req.destroy();
        resolve(null);
        return;
      }
      const parts: Buffer[] = [];
      let size = 0;
      res.on('data', (d: Buffer) => {
        size += d.length;
        if (size > MAX_TILE_BYTES) {
          req.destroy();
          resolve(null);
          return;
        }
        parts.push(d);
      });
      res.on('end', () => {
        const bytes = Buffer.concat(parts);
        resolve(size <= MAX_TILE_BYTES && looksLikeTile(bytes) ? bytes : null);
      });
      res.on('error', () => resolve(null));
    });
    req.on('error', () => resolve(null));
    req.on('timeout', () => {
      req.destroy();
      resolve(null);
    });
  });
}

/** Tile bytes from the disk cache or, when it is missing or older than 30 days, from the service (rate limited). Null when it cannot be had. */
export async function fetchTileBytes(z: number, x: number, y: number, cacheDir: string = defaultTileCache()): Promise<Buffer | null> {
  if (!validTile(z, x, y)) {
    return null;
  }
  const file = path.join(cacheDir, String(z), String(x), `${y}.png`);
  const cached = existsSync(file);
  if (cached && Date.now() - statSync(file).mtimeMs < MAX_AGE_MS) {
    return readFileSync(file);
  }
  if (process.env.MUNINN_OFFLINE) {
    // the agent server without `--online-maps` (Muninn.Server/Mcp/OnlineMaps): nothing is asked of the internet, whatever the film says
    return null;
  }
  const run = async (): Promise<Buffer | null> => {
    while (active >= 2) {
      await new Promise((r) => setTimeout(r, 40));
    }
    active++;
    try {
      const wait = lastStart + SPACING_MS - Date.now();
      if (wait > 0) {
        await new Promise((r) => setTimeout(r, wait));
      }
      lastStart = Date.now();
      const bytes = await download(tileUrl(z, x, y));
      if (bytes) {
        mkdirSync(path.dirname(file), { recursive: true });
        writeFileSync(file, bytes);
      }
      return bytes ?? (cached ? readFileSync(file) : null);
    } finally {
      active--;
    }
  };
  const result = chain.then(run, run);
  chain = result.catch(() => null);
  return result;
}
