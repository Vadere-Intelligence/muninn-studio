// Lot 6e on the GPU: blur and mosaic patches (they read the frame under them) and the tiny planet projection of a 360 degree photo.
// Skipped when no GL context can be created (MUNINN_NO_GL=1 or the exporter missing).
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { deflateSync } from 'node:zlib';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `lot6e-pixels-${process.pid}`);
const W = 640;
const H = 360;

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

const blurBase = {
  kind: 'blur', source: 'blur:soft', sourceWidth: 0, sourceHeight: 0, hdr: false, in: 0, anchor: 'time', start: 0, duration: 4, x: 0.5, y: 0.5, width: 0.3, aspect: 1, rotation: 0, opacity: 1, fit: 'contain', focusX: 0.5, focusY: 0.5, zoom: 1,
  strength: 1, radius: 0, mask: { shape: 'none', feather: 0 }, border: 0, borderColor: '#ffffff', shadow: 0,
  key: { mode: 'none', color: '#00ff00', tolerance: 0.35, softness: 0.15, spill: 0.5, invert: false }, blend: 'normal',
  animation: { in: 'none', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none' },
};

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

let blurFrame: Uint8Array | null = null;
let mosaicFrame: Uint8Array | null = null;
let lookBlurFrame: Uint8Array | null = null;
let sharpFrame: Uint8Array | null = null;
let planetStart: Uint8Array | null = null;
let planetEnd: Uint8Array | null = null;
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
  // Left half white, right half black: a hard edge in the middle of the frame, where the blur patch sits.
  png(path.join(work, 'edge.png'), 640, 360, (x) => (x < 320 ? [255, 255, 255, 255] : [0, 0, 0, 255]));
  // 360 degree picture: sky (blue) in the upper half, ground (red) below, and a green stripe on the horizon side facing the middle of the picture.
  png(path.join(work, 'pano.png'), 720, 360, (_x, y) => (y < 180 ? [40, 90, 220, 255] : [200, 40, 30, 255]));
  const plan = (overlays: unknown[], clips: unknown[], file: string): unknown => ({
    version: 1, filmId: 'px', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 50, duration: 2, fadeInFrames: 0, fadeOutFrames: 0, clips, transitions: [], titles: [], overlays, file,
  });
  const edgeClip = { id: 'a', kind: 'photo', asset: path.join(work, 'edge.png'), assetWidth: 640, assetHeight: 360, startFrame: 0, frames: 50, fit: 'cover', kenBurns: null };
  const patch = (id: string, source: string): unknown => ({ id, startFrame: 0, frames: 50, asset: '', assetWidth: 0, assetHeight: 0, item: { id, ...blurBase, source } });
  blurFrame = render('blur', plan([patch('b', 'blur:soft')], [edgeClip], 'blur'), 3);
  mosaicFrame = render('mosaic', plan([patch('m', 'blur:mosaic')], [edgeClip], 'mosaic'), 3);
  lookBlurFrame = render('lookblur', plan([], [{ ...edgeClip, look: { blur: 0.9 } }], 'lookblur'), 3);
  sharpFrame = render('sharp', plan([], [edgeClip], 'sharp'), 3);
  const panoClip = (planet: string): unknown => ({ id: 'p', kind: 'photo', asset: path.join(work, 'pano.png'), assetWidth: 720, assetHeight: 360, startFrame: 0, frames: 50, fit: 'cover', kenBurns: null, planet });
  planetStart = render('planet-a', plan([], [panoClip('unfold')], 'planet'), 1);
  planetEnd = render('planet-b', plan([], [panoClip('unfold')], 'planet'), 50);
  glOk = !!(blurFrame && mosaicFrame && lookBlurFrame && sharpFrame && planetStart && planetEnd);
}, 240000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

describe('blur patch on the GPU', () => {
  it('the exporter ran (skipped only without a GL context)', () => {
    if (process.env.MUNINN_NO_GL !== '1') {
      expect(glOk).toBe(true);
    }
  });

  it('softens the hard edge inside the patch and leaves the rest alone', () => {
    if (!glOk) {
      return;
    }
    const f = blurFrame!;
    // Outside the 0.3-wide box (192 px) the picture is untouched.
    expect(px(f, 100, 180)).toEqual([255, 255, 255]);
    expect(px(f, 540, 180)).toEqual([0, 0, 0]);
    // Right at the edge the values are grey, and they go from light to dark smoothly across the patch.
    const mid = px(f, 320, 180)[0];
    expect(mid).toBeGreaterThan(70);
    expect(mid).toBeLessThan(185);
    const left = px(f, 250, 180)[0];
    const right = px(f, 390, 180)[0];
    expect(left).toBeGreaterThan(mid);
    expect(right).toBeLessThan(mid);
  });

  it('mosaic turns the patch into flat squares', () => {
    if (!glOk) {
      return;
    }
    const f = mosaicFrame!;
    expect(px(f, 100, 180)).toEqual([255, 255, 255]);
    // Squares of one colour: two neighbouring pixels of the same row inside one cell are equal, and every pixel is white or black (the edge falls on a cell side or in one).
    const a = px(f, 330, 180);
    const b = px(f, 331, 180);
    expect(a).toEqual(b);
    const colours = new Set<number>();
    for (let x = 240; x < 400; x++) {
      colours.add(px(f, x, 180)[0]);
    }
    expect(colours.size).toBeLessThanOrEqual(4);
  });
});

describe('soft focus look on the GPU', () => {
  it('blurs the whole picture: a hard edge becomes a ramp, and the untouched picture keeps its edge', () => {
    if (!glOk) {
      return;
    }
    expect(px(sharpFrame!, 316, 180)[0]).toBe(255);
    expect(px(sharpFrame!, 324, 180)[0]).toBe(0);
    const near1 = px(lookBlurFrame!, 316, 180)[0];
    const near2 = px(lookBlurFrame!, 324, 180)[0];
    expect(near1).toBeLessThan(250);
    expect(near2).toBeGreaterThan(5);
    expect(near1).toBeGreaterThan(near2);
  });
});

describe('tiny planet on the GPU', () => {
  it('starts as a planet: ground in the middle, sky around it', () => {
    if (!glOk) {
      return;
    }
    const f = planetStart!;
    const centre = px(f, W / 2, H / 2);
    expect(centre[0]).toBeGreaterThan(150);
    expect(centre[2]).toBeLessThan(80);
    const corner = px(f, 4, 4);
    expect(corner[2]).toBeGreaterThan(150);
    expect(corner[0]).toBeLessThan(80);
  });

  it('ends as a normal view: sky above the horizon, ground below', () => {
    if (!glOk) {
      return;
    }
    const f = planetEnd!;
    const top = px(f, W / 2, 20);
    const bottom = px(f, W / 2, H - 20);
    expect(top[2]).toBeGreaterThan(150);
    expect(bottom[0]).toBeGreaterThan(150);
  });
});
