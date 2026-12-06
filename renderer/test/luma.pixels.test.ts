// Luma transitions on the GPU, through the real exporter: the mask decides which pixels switch first; a missing mask file falls back to a fade.
// Skipped when no GL context can be created (MUNINN_NO_GL=1 or the exporter missing).
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { deflateSync } from 'node:zlib';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `luma-pixels-${process.pid}`);
const W = 320;
const H = 180;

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

function png(file: string, w: number, h: number, colour: (x: number, y: number) => [number, number, number, number]): void {
  const raw = Buffer.alloc((w * 4 + 1) * h);
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      raw.set(colour(x, y), y * (w * 4 + 1) + 1 + x * 4);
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

function render(name: string, plan: unknown, frame: number): Uint8Array | null {
  const file = path.join(work, `${name}.plan.json`);
  writeFileSync(file, JSON.stringify(plan));
  const dir = path.join(work, name);
  mkdirSync(dir, { recursive: true });
  const run = spawnSync(process.execPath, [path.join(root, 'bin', 'muninn-renderer.mjs'), '--plan', file, '--frames', String(frame), '--frames-dir', dir], { cwd: root, timeout: 90000 });
  if (run.status !== 0) {
    return null;
  }
  const raw = spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(dir, `f${String(frame).padStart(6, '0')}.png`), '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 1 << 25 });
  return raw.status === 0 && raw.stdout.length === W * H * 3 ? new Uint8Array(raw.stdout) : null;
}

const px = (frame: Uint8Array, x: number, y: number): [number, number, number] => {
  const i = (y * W + x) * 3;
  return [frame[i] as number, frame[i + 1] as number, frame[i + 2] as number];
};

let leftToRight: Uint8Array | null = null;
let missing: Uint8Array | null = null;
let glOk = false;

beforeAll(() => {
  if (process.env.MUNINN_NO_GL === '1' || !existsSync(path.join(root, 'bin', 'muninn-renderer.mjs'))) {
    return;
  }
  const build = spawnSync(process.execPath, [path.join(root, 'scripts', 'build.mjs')], { cwd: root });
  if (build.status !== 0) {
    return;
  }
  mkdirSync(work, { recursive: true });
  png(path.join(work, 'red.png'), 640, 360, () => [220, 30, 30, 255]);
  png(path.join(work, 'blue.png'), 640, 360, () => [30, 30, 220, 255]);
  // mask: black on the left, white on the right (gray ramp), so a luma wipe reveals the new picture from the left
  png(path.join(work, 'ramp.png'), 256, 144, (x) => [x, x, x, 255]);
  const clip = (id: string, file: string, start: number, frames: number): unknown => ({ id, kind: 'photo', asset: path.join(work, file), assetWidth: 640, assetHeight: 360, startFrame: start, frames, fit: 'cover', kenBurns: null });
  const plan = (mask: string): unknown => ({
    version: 1, filmId: 'px', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 50, duration: 2, fadeInFrames: 0, fadeOutFrames: 0,
    clips: [clip('a', 'red.png', 0, 30), clip('b', 'blue.png', 10, 40)],
    transitions: [{ fromClip: 'a', toClip: 'b', startFrame: 10, frames: 20, name: 'LumaSpiral', params: { softness: 0.02 } }],
    titles: [], transitionMasks: { LumaSpiral: path.join(work, mask) },
  });
  leftToRight = render('ramp', plan('ramp.png'), 20);
  missing = render('missing', plan('no-such-mask.png'), 20);
  glOk = !!(leftToRight && missing);
}, 240000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

describe('luma transitions on the GPU', () => {
  it('the exporter ran (skipped only without a GL context)', () => {
    if (process.env.MUNINN_NO_GL !== '1') {
      expect(glOk).toBe(true);
    }
  });

  it('halfway, the dark side of the mask already shows the new picture and the bright side still the old one', () => {
    if (!glOk) {
      return;
    }
    const left = px(leftToRight!, 20, 90);
    const right = px(leftToRight!, 300, 90);
    expect(left[2]).toBeGreaterThan(150);
    expect(left[0]).toBeLessThan(80);
    expect(right[0]).toBeGreaterThan(150);
    expect(right[2]).toBeLessThan(80);
  });

  it('a missing mask file falls back to a plain fade instead of failing', () => {
    if (!glOk) {
      return;
    }
    const a = px(missing!, 20, 90);
    const b = px(missing!, 300, 90);
    expect(a[0]).toBeGreaterThan(60);
    expect(a[2]).toBeGreaterThan(60);
    expect(Math.abs(a[0] - b[0])).toBeLessThanOrEqual(6);
  });
});
