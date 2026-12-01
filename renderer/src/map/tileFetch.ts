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

export function defaultTileCache(): string {
  return process.env.MUNINN_TILE_CACHE ?? path.join(os.homedir(), '.cache', 'muninn', 'tiles');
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
      const parts: Buffer[] = [];
      res.on('data', (d: Buffer) => parts.push(d));
      res.on('end', () => resolve(Buffer.concat(parts)));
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
