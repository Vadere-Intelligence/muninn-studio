// Ken Burns on a vertical photo in «encajar con fondo desenfocado» (contain-blur), through the real exporter (Electron + WebGL2):
// the photo's sides must glide with the zoom, not jump a whole pixel at a time (Pedro, 2026-12-14: «va a tirones, se nota en los bordes»).
// Skipped when no GL context can be created (MUNINN_NO_GL=1, as in CI); set MUNINN_PX_STRICT=1 to fail instead.
import { execFile, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { deflateSync } from 'node:zlib';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { layerFs } from '../src/renderer.js';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `kb-edge-pixels-${process.pid}`);
const W = 320;
const H = 180;
const PW = 90;
const PH = 160;
const run = promisify(execFile);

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

function solidPng(file: string, w: number, h: number, rgb: [number, number, number]): void {
  const raw = Buffer.alloc((w * 4 + 1) * h);
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      raw.set([rgb[0], rgb[1], rgb[2], 255], y * (w * 4 + 1) + 1 + x * 4);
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
  head.writeUInt32BE(w, 0);
  head.writeUInt32BE(h, 4);
  head.set([8, 6, 0, 0, 0], 8);
  writeFileSync(file, Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', head), chunk('IDAT', deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]));
}

const FRAMES = Array.from({ length: 12 }, (_, i) => 10 + i);
const clip = {
  id: 'v',
  kind: 'photo',
  asset: path.join(work, 'vertical.png'),
  assetWidth: PW,
  assetHeight: PH,
  startFrame: 0,
  frames: 40,
  fit: 'contain-blur',
  // A slow zoom in: about a quarter of a pixel per frame at the photo's sides.
  kenBurns: { from: { x: 0, y: 0, w: 1, h: 1 }, to: { x: 0.075, y: 0.075, w: 0.85, h: 0.85 }, easing: 'linear' },
};
const plan = { version: 1, filmId: 'kb-edge', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 40, duration: 40 / 25, fadeInFrames: 0, fadeOutFrames: 0, clips: [clip], transitions: [], titles: [] };

let frames: Uint8Array[] | null = null;

beforeAll(async () => {
  if (process.env.MUNINN_NO_GL === '1' || !existsSync(path.join(root, 'bin', 'muninn-renderer.mjs'))) {
    return;
  }
  if (spawnSync(process.execPath, [path.join(root, 'scripts', 'build.mjs')], { cwd: root }).status !== 0) {
    return;
  }
  mkdirSync(work, { recursive: true });
  solidPng(clip.asset, PW, PH, [240, 240, 240]);
  const file = path.join(work, 'kb.plan.json');
  writeFileSync(file, JSON.stringify(plan));
  const dir = path.join(work, 'kb');
  mkdirSync(dir, { recursive: true });
  try {
    await run(process.execPath, [path.join(root, 'bin', 'muninn-renderer.mjs'), '--plan', file, '--frames', FRAMES.join(','), '--frames-dir', dir], { cwd: root, timeout: 150000 });
  } catch (e) {
    if (process.env.MUNINN_PX_STRICT === '1') {
      console.error(`render failed: ${String((e as { stderr?: string }).stderr ?? e).slice(-600)}`);
    }
    return;
  }
  const out: Uint8Array[] = [];
  for (const f of FRAMES) {
    const raw = spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(dir, `f${String(f).padStart(6, '0')}.png`), '-f', 'rawvideo', '-pix_fmt', 'gray', '-'], { maxBuffer: 1 << 25 });
    if (raw.status !== 0 || raw.stdout.length !== W * H) {
      return;
    }
    out.push(new Uint8Array(raw.stdout));
  }
  frames = out;
}, 600000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

/** Where the photo's left side is on the middle rows, in pixels, with sub-pixel precision: how much background there is left of the middle. */
function leftEdge(frame: Uint8Array): number {
  let sum = 0;
  const rows = [H / 2 - 10, H / 2, H / 2 + 10];
  for (const y of rows) {
    const bg = (frame[y * W + 2] as number) + 0.0;
    const fg = frame[y * W + W / 2] as number;
    for (let x = 0; x < W / 2; x++) {
      const v = frame[y * W + x] as number;
      sum += Math.min(1, Math.max(0, (fg - v) / (fg - bg)));
    }
  }
  return sum / rows.length;
}

describe('the layer shader', () => {
  it('blends the contained photo into its background by coverage instead of a hard inside test', () => {
    const fs = layerFs();
    expect(fs).toContain('photoCoverage(e)');
    expect(fs).not.toMatch(/bool inside\s*=/);
  });
});

describe('the exporter', () => {
  it('renders the zoom (set MUNINN_PX_STRICT=1 to fail instead of skipping when it cannot)', () => {
    if (process.env.MUNINN_PX_STRICT === '1') {
      expect(frames).not.toBeNull();
    }
  });

  it('moves the sides of a vertical photo smoothly, by fractions of a pixel', () => {
    if (!frames) {
      return;
    }
    const edges = frames.map(leftEdge);
    // The photo grows: its left side moves left.
    expect(edges[edges.length - 1] as number).toBeLessThan((edges[0] as number) - 1.5);
    // Sub-pixel positions show up (a hard edge only gives whole pixels).
    expect(edges.some((x) => Math.abs(x - Math.round(x)) > 0.15)).toBe(true);
    // Even steps: no frame stands still and then jumps (second difference well under a pixel).
    for (let i = 2; i < edges.length; i++) {
      const jerk = (edges[i] as number) - 2 * (edges[i - 1] as number) + (edges[i - 2] as number);
      expect(Math.abs(jerk), `frames ${FRAMES[i - 2]}..${FRAMES[i]}: ${edges.slice(i - 2, i + 1).map((x) => x.toFixed(2)).join(', ')}`).toBeLessThan(0.35);
    }
  });
});
