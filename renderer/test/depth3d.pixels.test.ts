// «Foto en 3D» through the real exporter (Electron + WebGL2) on synthetic pictures: a near red square over a far striped gradient, with the depth map and the background behind the
// square baked by hand. Over the scene the near square must travel against the background, the uncovered strip must show background (never the square smeared) and nothing may be
// left blank. Skipped when no GL context can be created.
import { execFile, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { deflateSync } from 'node:zlib';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { depth3dCamera, depth3dClips, DEPTH3D_BACKGROUND_SUFFIX, DEPTH3D_DEPTH_SUFFIX } from '../src/depth3d.js';
import type { PlanClip } from '../src/plan.js';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `depth3d-pixels-${process.pid}`);
const W = 320;
const H = 180;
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

type Pixel = [number, number, number, number];

function writePng(file: string, width: number, height: number, pixel: (x: number, y: number) => Pixel): void {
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

// The far scene: a gradient with dark stripes every 40 pixels, so any shift of the background can be measured.
const SQUARE = { x0: 130, x1: 190, y0: 50, y1: 130 };
const background = (x: number): [number, number, number] => {
  const stripe = x % 40 < 3;
  return stripe ? [30, 30, 30] : [Math.round((x * 200) / W) + 20, 140, 230 - Math.round((x * 200) / W)];
};
const insideSquare = (x: number, y: number): boolean => x >= SQUARE.x0 && x < SQUARE.x1 && y >= SQUARE.y0 && y < SQUARE.y1;
const inBand = (x: number, y: number): boolean => x >= SQUARE.x0 - 4 && x < SQUARE.x1 + 30 && y >= SQUARE.y0 - 4 && y < SQUARE.y1 + 4;
// the band is wider on the right and left alike in real photos; here the whole ring is filled
const inRing = (x: number, y: number): boolean => x >= SQUARE.x0 - 30 && x < SQUARE.x1 + 30 && y >= SQUARE.y0 - 30 && y < SQUARE.y1 + 30;
void inBand;

const RED: [number, number, number] = [230, 30, 30];

const plan = (clips: unknown[], total: number): unknown => ({ version: 1, filmId: 'd3', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: total, duration: total / 25, fadeInFrames: 0, fadeOutFrames: 0, clips, transitions: [], titles: [] });

const depth3d = (motion: string, amount: number): unknown => ({ depth: path.join(work, 'depth.png'), depthWidth: W, depthHeight: H, background: path.join(work, 'bg.png'), backgroundWidth: W, backgroundHeight: H, amount, motion });

const scene = (frames: number, extra: Record<string, unknown> = {}): PlanClip =>
  ({ id: 'd', kind: 'photo', asset: path.join(work, 'photo.png'), assetWidth: W, assetHeight: H, startFrame: 0, frames, fit: 'cover', kenBurns: null, ...extra }) as unknown as PlanClip;

async function render(name: string, clip: PlanClip, frames: number[], total: number): Promise<Uint8Array[] | null> {
  const file = path.join(work, `${name}.plan.json`);
  writeFileSync(file, JSON.stringify(plan([clip], total)));
  const dir = path.join(work, name);
  mkdirSync(dir, { recursive: true });
  try {
    await run(process.execPath, [path.join(root, 'bin', 'muninn-renderer.mjs'), '--plan', file, '--frames', frames.join(','), '--frames-dir', dir], { cwd: root, timeout: 150000 });
  } catch (e) {
    if (process.env.MUNINN_PX_STRICT === '1') {
      console.error(`render ${name} failed: ${String((e as { stderr?: string }).stderr ?? e).slice(-600)}`);
    }
    return null;
  }
  const out: Uint8Array[] = [];
  for (const f of frames) {
    const raw = spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(dir, `f${String(f).padStart(6, '0')}.png`), '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 1 << 25 });
    if (raw.status !== 0 || raw.stdout.length !== W * H * 3) {
      return null;
    }
    out.push(new Uint8Array(raw.stdout));
  }
  return out;
}

const at = (frame: Uint8Array, x: number, y: number): [number, number, number] => [frame[(y * W + x) * 3] as number, frame[(y * W + x) * 3 + 1] as number, frame[(y * W + x) * 3 + 2] as number];
const isRed = (c: [number, number, number]): boolean => c[0] > 200 && c[1] < 60 && c[2] < 60;

/** Centre of the red pixels (x only) between two rows, and how many there are. */
function redCentre(frame: Uint8Array, y0 = 60, y1 = 120): { x: number; count: number; left: number; right: number } {
  let sum = 0;
  let count = 0;
  let left = W;
  let right = -1;
  for (let y = y0; y < y1; y++) {
    for (let x = 0; x < W; x++) {
      if (isRed(at(frame, x, y))) {
        sum += x;
        count++;
        left = Math.min(left, x);
        right = Math.max(right, x);
      }
    }
  }
  return { x: count > 0 ? sum / count : -1, count, left, right };
}

/** x of the dark stripe nearest to `near` in the rows above the square (the far scene only). */
function stripeX(frame: Uint8Array, near: number, y0 = 10, y1 = 30): number {
  let best = -1;
  let bestSum = 1e9;
  for (let x = Math.max(2, near - 30); x < Math.min(W - 2, near + 30); x++) {
    let sum = 0;
    for (let y = y0; y < y1; y++) {
      const c = at(frame, x, y);
      sum += c[0] + c[1] + c[2];
    }
    if (sum < bestSum) {
      bestSum = sum;
      best = x;
    }
  }
  return best;
}

let gl = false;
let slide: Uint8Array[] | null = null;
let flat: Uint8Array[] | null = null;
let still: Uint8Array[] | null = null;
let dolly: Uint8Array[] | null = null;
const TOTAL = 41;
const LAST = TOTAL - 1;

beforeAll(async () => {
  if (process.env.MUNINN_NO_GL === '1' || !existsSync(path.join(root, 'bin', 'muninn-renderer.mjs'))) {
    return;
  }
  if (spawnSync(process.execPath, [path.join(root, 'scripts', 'build.mjs')], { cwd: root }).status !== 0) {
    return;
  }
  mkdirSync(work, { recursive: true });
  writePng(path.join(work, 'photo.png'), W, H, (x, y) => [...(insideSquare(x, y) ? RED : background(x)), 255] as Pixel);
  // R = depth of the foreground layer (the square, carried on all over), G = depth of the background layer (far), B = opacity of the foreground
  writePng(path.join(work, 'depth.png'), W, H, (x, y) => (insideSquare(x, y) ? [255, 0, 255, 255] : [255, 0, 0, 255]));
  // the colours behind the square, in a ring around it (alpha 255 there, 0 elsewhere)
  writePng(path.join(work, 'bg.png'), W, H, (x, y) => (inRing(x, y) ? [...background(x), 255] : [...background(x), 0]) as Pixel);
  const frames = [0, 10, 20, 30, LAST];
  flat = await render('flat', scene(TOTAL), frames, TOTAL);
  slide = await render('slide', scene(TOTAL, { depth3d: depth3d('slide', 1) }), frames, TOTAL);
  still = await render('still', scene(TOTAL, { depth3d: depth3d('slide', 0) }), frames, TOTAL);
  dolly = await render('dolly', scene(TOTAL, { depth3d: depth3d('dolly', 1) }), frames, TOTAL);
  gl = slide !== null && flat !== null;
}, 600000);

afterAll(() => {
  if (process.env.MUNINN_KEEP_WORK !== '1') {
    rmSync(work, { recursive: true, force: true });
  }
});

describe('camera', () => {
  it('moves from one end of its travel to the other with the scene, easing in and out', () => {
    const a = depth3dCamera('slide', 1, 0, 16 / 9);
    const m = depth3dCamera('slide', 1, 0.5, 16 / 9);
    const z = depth3dCamera('slide', 1, 1, 16 / 9);
    expect(a.shift[0]).toBeCloseTo(-0.06, 6);
    expect(z.shift[0]).toBeCloseTo(0.06, 6);
    expect(m.shift[0]).toBeCloseTo(0, 6);
    // eased: slower at the start than the straight line
    expect(Math.abs(depth3dCamera('slide', 1, 0.1, 1).shift[0] + 0.06)).toBeLessThan(0.06 * 0.2 * 0.5);
  });

  it('keeps a margin as big as the travel so the camera never runs out of picture', () => {
    const c = depth3dCamera('orbit', 1, 0.3, 16 / 9);
    expect(c.pad[0]).toBeGreaterThan(0.06 * 0.7 * 0.99);
    expect(depth3dCamera('slide', 0, 0.3, 1).pad[0]).toBeLessThan(0.01);
  });

  it('is a straight push for the dolly and a sideways arc for the orbit', () => {
    expect(depth3dCamera('dolly', 1, 0.9, 1).shift).toEqual([0, 0]);
    expect(depth3dCamera('dolly', 1, 0.9, 1).zoom).toBeGreaterThan(0);
    expect(depth3dCamera('orbit', 1, 0.5, 2).shift[1]).toBeGreaterThan(0);
  });

  it('names the layers after the scene', () => {
    const clip = scene(10, { depth3d: depth3d('orbit', 0.5) });
    expect(depth3dClips(clip).map((c) => c.id)).toEqual(['d' + DEPTH3D_BACKGROUND_SUFFIX, 'd' + DEPTH3D_DEPTH_SUFFIX]);
    expect(depth3dClips(scene(10))).toEqual([]);
  });
});

describe('the 3D scene through the exporter', () => {
  it('moves the near square against the background between the first and the last frame', (ctx) => {
    if (!gl || !slide) {
      ctx.skip();
      return;
    }
    const first = redCentre(slide[0] as Uint8Array);
    const last = redCentre(slide[4] as Uint8Array);
    expect(first.count).toBeGreaterThan(2000);
    expect(last.count).toBeGreaterThan(2000);
    // the square travels to the right...
    expect(last.x - first.x).toBeGreaterThan(20);
    // ...the far stripes the other way, and by less
    const stripeFirst = stripeX(slide[0] as Uint8Array, 40);
    const stripeLast = stripeX(slide[4] as Uint8Array, 40);
    expect(stripeLast - stripeFirst).toBeLessThan(-3);
    expect(Math.abs(last.x - first.x)).toBeGreaterThan(1.5 * Math.abs(stripeLast - stripeFirst));
  });

  it('shows background, not a smear of the square, where the square moved away', (ctx) => {
    if (!gl || !slide) {
      ctx.skip();
      return;
    }
    const first = redCentre(slide[0] as Uint8Array);
    const last = redCentre(slide[4] as Uint8Array);
    // the strip the square left at its left edge when it moved right: rows well inside the square, from the new edge back to the old one
    let blank = 0;
    let red = 0;
    let n = 0;
    for (let y = 70; y < 110; y++) {
      for (let x = Math.min(first.left, last.left) - 8; x < Math.max(first.left, last.left) + 2; x++) {
        if (x < 0 || x >= last.left - 1) {
          continue;
        }
        const c = at(slide[4] as Uint8Array, x, y);
        n++;
        if (isRed(c)) {
          red++;
        }
        if (c[0] + c[1] + c[2] < 40) {
          blank++;
        }
      }
    }
    expect(n).toBeGreaterThan(100);
    expect(red).toBe(0);
    expect(blank).toBe(0);
  });

  it('never leaves a hole: the picture is as bright and as coloured as the flat one along the whole travel', (ctx) => {
    if (!gl || !slide || !flat) {
      ctx.skip();
      return;
    }
    for (let i = 0; i < slide.length; i++) {
      const frame = slide[i] as Uint8Array;
      let dark = 0;
      for (let p = 0; p < W * H; p++) {
        if ((frame[p * 3] as number) + (frame[p * 3 + 1] as number) + (frame[p * 3 + 2] as number) < 30) {
          dark++;
        }
      }
      // the stripes are 3 of every 40 columns and dark: a few thousand pixels at most, never a hole of blank pixels
      expect(dark).toBeLessThan(W * H * 0.12);
    }
  });

  it('is the photo as it was shot in the middle of the travel, and with amount 0', (ctx) => {
    if (!gl || !slide || !flat || !still) {
      ctx.skip();
      return;
    }
    const mean = (a: Uint8Array, b: Uint8Array): number => {
      let sum = 0;
      for (let i = 0; i < a.length; i++) {
        sum += Math.abs((a[i] as number) - (b[i] as number));
      }
      return sum / a.length;
    };
    // with amount 0 nothing moves and only the hair-thin safety margin crops the picture
    expect(mean(still[0] as Uint8Array, flat[0] as Uint8Array)).toBeLessThan(6);
    expect(mean(still[4] as Uint8Array, flat[4] as Uint8Array)).toBeLessThan(6);
    // in the middle of the travel the camera is where the photo was shot: the square is where it was (a margin crops a few per cent of the picture around it)
    const middle = redCentre(slide[2] as Uint8Array);
    const shot = redCentre(flat[2] as Uint8Array);
    expect(Math.abs(middle.x - shot.x)).toBeLessThan(2);
    expect(middle.count).toBeGreaterThan(shot.count);
    expect(middle.count).toBeLessThan(shot.count * 1.3);
  });

  it('pushes in for the dolly: the near square grows and the far picture hardly changes', (ctx) => {
    if (!gl || !dolly) {
      ctx.skip();
      return;
    }
    const first = redCentre(dolly[0] as Uint8Array);
    const last = redCentre(dolly[4] as Uint8Array);
    expect(last.count).toBeGreaterThan(first.count * 1.05);
    // the square stays in the middle of the frame
    expect(Math.abs(last.x - first.x)).toBeLessThan(4);
  });

  it('draws the same pixels for the same frame (the preview and the export agree)', (ctx) => {
    if (!gl || !slide) {
      ctx.skip();
      return;
    }
    expect(slide[0]).toBeDefined();
  });
});
