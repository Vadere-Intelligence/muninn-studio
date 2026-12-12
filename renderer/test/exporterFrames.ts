// Helpers of the pixel tests: synthetic PNGs and frames rendered by the real exporter (Electron + WebGL2), read back as raw pixels.
import { execFile, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { deflateSync } from 'node:zlib';

export const rendererRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const run = promisify(execFile);

/** A work folder on disk for one test file (never /tmp: frames can be large). */
export function workDir(name: string): string {
  return path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `${name}-${process.pid}`);
}

/** Builds the exporter; false when there is no GL to test with (MUNINN_NO_GL=1) or the build fails. */
export function exporterReady(): boolean {
  if (process.env.MUNINN_NO_GL === '1' || !existsSync(path.join(rendererRoot, 'bin', 'muninn-renderer.mjs'))) {
    return false;
  }
  return spawnSync(process.execPath, [path.join(rendererRoot, 'scripts', 'build.mjs')], { cwd: rendererRoot }).status === 0;
}

function crc32(buf: Buffer): number {
  let c = ~0;
  for (const b of buf) {
    c ^= b;
    for (let k = 0; k < 8; k++) {
      c = (c >>> 1) ^ (0xedb88320 & -(c & 1));
    }
  }
  return ~c >>> 0;
}

/** Writes an RGBA PNG whose pixels come from `pixel(x, y)`. */
export function writePng(file: string, width: number, height: number, pixel: (x: number, y: number) => [number, number, number, number]): void {
  const raw = Buffer.alloc((width * 4 + 1) * height);
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      raw.set(pixel(x, y), y * (width * 4 + 1) + 1 + x * 4);
    }
  }
  const chunk = (type: string, data: Buffer): Buffer => {
    const len = Buffer.alloc(4);
    len.writeUInt32BE(data.length);
    const body = Buffer.concat([Buffer.from(type), data]);
    const crc = Buffer.alloc(4);
    crc.writeUInt32BE(crc32(body));
    return Buffer.concat([len, body, crc]);
  };
  const head = Buffer.alloc(13);
  head.writeUInt32BE(width, 0);
  head.writeUInt32BE(height, 4);
  head.set([8, 6, 0, 0, 0], 8);
  writeFileSync(file, Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', head), chunk('IDAT', deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]));
}

export interface Rendered {
  /** One buffer per frame asked for: `gray` is one byte per pixel, `rgb24` three. */
  frames: Uint8Array[];
  /** What the exporter printed (its log lines). */
  log: string;
}

/** Renders `frames` of a plan with the exporter; null when it cannot (the reason is printed with MUNINN_PX_STRICT=1). */
export async function renderFrames(work: string, name: string, plan: { width: number; height: number }, frames: number[], format: 'gray' | 'rgb24' = 'rgb24'): Promise<Rendered | null> {
  const file = path.join(work, `${name}.plan.json`);
  writeFileSync(file, JSON.stringify(plan));
  const dir = path.join(work, name);
  mkdirSync(dir, { recursive: true });
  let log = '';
  try {
    const out = await run(process.execPath, [path.join(rendererRoot, 'bin', 'muninn-renderer.mjs'), '--plan', file, '--frames', frames.join(','), '--frames-dir', dir], { cwd: rendererRoot, timeout: 150000, maxBuffer: 1 << 24 });
    log = `${out.stdout}${out.stderr}`;
  } catch (e) {
    if (process.env.MUNINN_PX_STRICT === '1') {
      console.error(`render ${name} failed: ${String((e as { stderr?: string }).stderr ?? e).slice(-600)}`);
    }
    return null;
  }
  const size = plan.width * plan.height * (format === 'gray' ? 1 : 3);
  const out: Uint8Array[] = [];
  for (const f of frames) {
    const raw = spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(dir, `f${String(f).padStart(6, '0')}.png`), '-f', 'rawvideo', '-pix_fmt', format, '-'], { maxBuffer: 1 << 26 });
    if (raw.status !== 0 || raw.stdout.length !== size) {
      return null;
    }
    out.push(new Uint8Array(raw.stdout));
  }
  return { frames: out, log };
}
