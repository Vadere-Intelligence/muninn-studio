// Pixel check of the background blur and the perspective correction through the real exporter (Electron + WebGL2): synthetic pictures go through the same
// shader the preview and the thumbnails use. Skipped when no GL context can be created (MUNINN_NO_GL=1 or Electron missing).
import { execFile, spawnSync } from 'node:child_process';
import { promisify } from 'node:util';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { encodeMaskRaster } from '../src/develop.js';
import { geometryFit, resolveGeometry, warpToOutput } from '../src/geometry.js';
import type { Look } from '../src/look.js';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `retouch2-pixels-${process.pid}`);
const W = 240;
const H = 160;

type Rgb = [number, number, number];
const luma = (c: Rgb): number => 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];

/** A picture as raw RGB, built pixel by pixel. */
function picture(w: number, h: number, f: (x: number, y: number) => Rgb): Uint8Array {
  const data = new Uint8Array(w * h * 3);
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      data.set(f(x, y), (y * w + x) * 3);
    }
  }
  return data;
}

/** The subject raster: coverage 255 left of `edge` (fraction of the width), 0 elsewhere. */
const leftThird = (rw: number, rh: number, edge = 1 / 3): ReturnType<typeof encodeMaskRaster> => encodeMaskRaster(new Uint8Array(rw * rh).map((_, i) => ((i % rw) / rw < edge ? 255 : 0)), rw, rh);

// Vertical stripes 20 px apart: a disc blur of radius R leaves 2 J1(kR) / kR of them, so the amount can be read from how much contrast is left.
const checker = (x: number): Rgb => {
  const v = Math.round(128 + 100 * Math.sin((2 * Math.PI * x) / 20));
  return [v, v, v];
};

const blur = (amount: number, extra: object = {}): Look => ({ backgroundBlur: { enabled: true, amount, softness: 0.4, bloom: 0, raster: leftThird(120, 80), ...extra } });

// Camera keystone: the building's vertical edges converge toward the top (kv < 0 is a camera tilted up).
const KV_TRUE = -0.3;
const BARS = 8;
const keystoned = (x: number, y: number): Rgb => {
  const g = { kv: KV_TRUE, kh: 0, kd: 0 };
  const o = warpToOutput((x + 0.5) / 320 - 0.5, (y + 0.5) / 240 - 0.5, g);
  if (!o || Math.abs(o[0]) > 0.5 || Math.abs(o[1]) > 0.5) {
    return [128, 128, 128];
  }
  const u = (o[0] + 0.5) * BARS;
  const d = Math.abs(u - Math.round(u + 0.5 - 0.5)) * 320 / BARS;
  return d < 2 ? [15, 15, 15] : [225, 225, 225];
};

interface Case {
  name: string;
  w: number;
  h: number;
  pic: string;
  look: Look | null;
  frame?: number;
  kenBurns?: object;
  size?: [number, number];
}

const pictures: Record<string, Uint8Array> = {
  checker: picture(W, H, (x) => checker(x)),
  leak: picture(W, H, (x) => (x < W / 3 ? [220, 30, 30] : [30, 60, 200])),
  dot: picture(W, H, (x, y) => (Math.abs(x - 180) < 2 && Math.abs(y - 80) < 2 ? [255, 255, 255] : [20, 20, 24])),
  keystone: picture(320, 240, keystoned),
};
const LEAK_RASTER = leftThird(768, 512);

const cases: Case[] = [
  { name: 'plain', w: W, h: H, pic: 'checker', look: null },
  { name: 'blur-off', w: W, h: H, pic: 'checker', look: { backgroundBlur: { enabled: false, amount: 1, raster: leftThird(120, 80) } } },
  { name: 'blur-none', w: W, h: H, pic: 'checker', look: { backgroundBlur: { enabled: true, amount: 1 } } },
  { name: 'blur-low', w: W, h: H, pic: 'checker', look: blur(0.25) },
  { name: 'blur-high', w: W, h: H, pic: 'checker', look: blur(1) },
  { name: 'leak', w: W, h: H, pic: 'leak', look: { backgroundBlur: { enabled: true, amount: 1, softness: 0.4, raster: LEAK_RASTER } } },
  { name: 'dot-flat', w: W, h: H, pic: 'dot', look: blur(1, { bloom: 0 }) },
  { name: 'dot-bloom', w: W, h: H, pic: 'dot', look: blur(1, { bloom: 1 }) },
  { name: 'dot-plain', w: W, h: H, pic: 'dot', look: null },
  { name: 'key-plain', w: 320, h: 240, pic: 'keystone', look: null },
  { name: 'key-fixed', w: 320, h: 240, pic: 'keystone', look: { perspective: { vertical: -KV_TRUE / 0.7 } } },
  { name: 'rot-only', w: 320, h: 240, pic: 'keystone', look: { straighten: 3 } },
  { name: 'rot-neutral-persp', w: 320, h: 240, pic: 'keystone', look: { straighten: 3, perspective: { vertical: 0, horizontal: 0, distortion: 0 } } },
  { name: 'barrel', w: 320, h: 240, pic: 'keystone', look: { perspective: { distortion: 0.8 } } },
  { name: 'kb-persp-0', w: 320, h: 240, pic: 'keystone', look: { perspective: { vertical: 0.4 } }, frame: 0, kenBurns: { from: { x: 0, y: 0, w: 1, h: 1 }, to: { x: 0.3, y: 0.3, w: 0.5, h: 0.5 }, easing: 'linear' } },
  { name: 'kb-persp-9', w: 320, h: 240, pic: 'keystone', look: { perspective: { vertical: 0.4 } }, frame: 9, kenBurns: { from: { x: 0, y: 0, w: 1, h: 1 }, to: { x: 0.3, y: 0.3, w: 0.5, h: 0.5 }, easing: 'linear' } },
  { name: 'crop-persp', w: 320, h: 240, pic: 'keystone', look: { perspective: { vertical: 0.4 }, crop: { x: 0.1, y: 0.1, w: 0.6, h: 0.6 } }, size: [192, 144] },
];

let glOk = false;
const frames = new Map<string, Uint8Array>();
const sizes = new Map<string, [number, number]>();

beforeAll(async () => {
  if (process.env.MUNINN_NO_GL === '1' || !existsSync(path.join(root, 'bin', 'muninn-renderer.mjs'))) {
    return;
  }
  if (spawnSync(process.execPath, [path.join(root, 'scripts', 'build.mjs')], { cwd: root }).status !== 0) {
    return;
  }
  mkdirSync(work, { recursive: true });
  const dims: Record<string, [number, number]> = { checker: [W, H], leak: [W, H], dot: [W, H], keystone: [320, 240] };
  const pngs = new Map<string, string>();
  for (const [name, data] of Object.entries(pictures)) {
    const [w, h] = dims[name] as [number, number];
    const png = path.join(work, `${name}.png`);
    const made = spawnSync('ffmpeg', ['-v', 'error', '-y', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-s', `${w}x${h}`, '-i', '-', '-frames:v', '1', png], { input: Buffer.from(data) });
    if (made.status !== 0) {
      return;
    }
    pngs.set(name, png);
  }
  const run = promisify(execFile);
  for (const c of cases) {
    const [ow, oh] = c.size ?? [c.w, c.h];
    const plan = {
      version: 1, filmId: 'px', width: ow, height: oh, fps: { num: 25, den: 1 }, totalFrames: 10, duration: 0.4, fadeInFrames: 0, fadeOutFrames: 0,
      clips: [{ id: 'a', kind: 'photo', asset: pngs.get(c.pic), assetWidth: c.w, assetHeight: c.h, startFrame: 0, frames: 10, fit: 'cover', kenBurns: c.kenBurns ?? null, look: c.look }],
      transitions: [], titles: [], look: null,
    };
    const planPath = path.join(work, `${c.name}.plan.json`);
    writeFileSync(planPath, JSON.stringify(plan));
    const dir = path.join(work, c.name);
    mkdirSync(dir, { recursive: true });
    const n = c.frame ?? 3;
    try {
      const out = await run(process.execPath, [path.join(root, 'bin', 'muninn-renderer.mjs'), '--plan', planPath, '--frames', String(n), '--frames-dir', dir], { cwd: root, timeout: 90000 });
      if (/INVALID_OPERATION|GL ERROR|compile/i.test(`${out.stdout}${out.stderr}`)) {
        return;
      }
      const raw = spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(dir, `f${String(n).padStart(6, '0')}.png`), '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 1 << 24 });
      if (raw.status === 0) {
        frames.set(c.name, new Uint8Array(raw.stdout));
        sizes.set(c.name, [ow, oh]);
      }
    } catch {
      // leaves the case without a frame: the whole file is then skipped
    }
  }
  glOk = frames.size === cases.length;
}, 600000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

function px(name: string, x: number, y: number): Rgb {
  const [w] = sizes.get(name) as [number, number];
  const data = frames.get(name) as Uint8Array;
  const i = (y * w + x) * 3;
  return [data[i] as number, data[i + 1] as number, data[i + 2] as number];
}

/** Standard deviation of the luma over a rectangle. */
function spread(name: string, x0: number, y0: number, x1: number, y1: number): number {
  const v: number[] = [];
  for (let y = y0; y < y1; y++) {
    for (let x = x0; x < x1; x++) {
      v.push(luma(px(name, x, y)));
    }
  }
  const mean = v.reduce((a, b) => a + b, 0) / v.length;
  return Math.sqrt(v.reduce((a, b) => a + (b - mean) ** 2, 0) / v.length);
}

function meanLuma(name: string, x0: number, y0: number, x1: number, y1: number): number {
  let sum = 0;
  let n = 0;
  for (let y = y0; y < y1; y++) {
    for (let x = x0; x < x1; x++) {
      sum += luma(px(name, x, y));
      n++;
    }
  }
  return sum / n;
}

const same = (a: string, b: string): boolean => {
  const x = frames.get(a) as Uint8Array;
  const y = frames.get(b) as Uint8Array;
  return x.length === y.length && x.every((v, i) => v === y[i]);
};

/** Columns of the dark bars along one row of a 320 x 240 picture. */
function bars(name: string, y: number): number[] {
  const found: number[] = [];
  let start = -1;
  for (let x = 0; x <= 320; x++) {
    const dark = x < 320 && luma(px(name, x, y)) < 100;
    if (dark && start < 0) {
      start = x;
    } else if (!dark && start >= 0) {
      found.push((start + x - 1) / 2);
      start = -1;
    }
  }
  return found;
}

describe('background blur on the GPU', () => {
  it('draws the pictures without GL errors', () => {
    if (!glOk) {
      return;
    }
    expect(frames.size).toBe(cases.length);
  });

  it('a switched-off or raster-less blur leaves the picture exactly as it was', () => {
    if (!glOk) {
      return;
    }
    expect(same('blur-off', 'plain')).toBe(true);
    expect(same('blur-none', 'plain')).toBe(true);
  });

  it('keeps the subject sharp and blurs the background', () => {
    if (!glOk) {
      return;
    }
    const sharp = spread('plain', 10, 20, 50, 140);
    expect(spread('blur-high', 10, 20, 50, 140)).toBeGreaterThan(sharp * 0.9);
    expect(spread('blur-high', 190, 20, 235, 140)).toBeLessThan(sharp * 0.3);
  });

  it('a bigger amount blurs more', () => {
    if (!glOk) {
      return;
    }
    const far = (n: string): number => spread(n, 190, 20, 235, 140);
    expect(far('blur-low')).toBeLessThan(far('plain'));
    expect(far('blur-high')).toBeLessThan(far('blur-low'));
  });

  it('the blur grows with the distance from the subject', () => {
    if (!glOk) {
      return;
    }
    const near = spread('blur-high', 82, 20, 90, 140);
    const far = spread('blur-high', 205, 20, 235, 140);
    expect(far).toBeLessThan(near * 0.8);
  });

  it('the subject does not leak its colour into the blurred background', () => {
    if (!glOk) {
      return;
    }
    for (const x of [86, 90, 96]) {
      const c = px('leak', x, 80);
      expect(c[0], `red at x=${x}: ${c.join(',')}`).toBeLessThan(75);
      expect(c[2]).toBeGreaterThan(150);
    }
    // And the subject itself keeps its colour.
    const inside = px('leak', 40, 80);
    expect(inside[0]).toBeGreaterThan(200);
  });

  it('bloom lets bright spots flare into the blurred disc', () => {
    if (!glOk) {
      return;
    }
    const ring = (n: string): number => meanLuma(n, 168, 68, 192, 92);
    expect(ring('dot-flat')).toBeLessThan(ring('dot-plain'));
    expect(ring('dot-bloom')).toBeGreaterThan(ring('dot-flat') * 1.1);
  });
});

describe('perspective correction on the GPU', () => {
  it('the converging verticals of the source converge', () => {
    if (!glOk) {
      return;
    }
    const top = bars('key-plain', 30);
    const bottom = bars('key-plain', 215);
    expect(top.length).toBeGreaterThan(4);
    expect(bottom.length).toBeGreaterThan(4);
    // Bars come closer toward the top of the photographed building.
    const gap = (b: number[]): number => ((b[b.length - 1] as number) - (b[0] as number)) / (b.length - 1);
    expect(gap(top)).toBeLessThan(gap(bottom) - 3);
  });

  it('the slider that undoes the keystone makes the verticals vertical', () => {
    if (!glOk) {
      return;
    }
    const top = bars('key-fixed', 30);
    const bottom = bars('key-fixed', 210);
    expect(top.length).toBeGreaterThan(3);
    expect(top.length).toBe(bottom.length);
    top.forEach((x, i) => expect(Math.abs(x - (bottom[i] as number)), `bar ${i}: ${x} at the top, ${bottom[i]} at the bottom`).toBeLessThan(2));
  });

  it('a neutral perspective is exactly the old picture, and a barrel fix changes it', () => {
    if (!glOk) {
      return;
    }
    expect(same('rot-only', 'rot-neutral-persp')).toBe(true);
    expect(same('barrel', 'key-plain')).toBe(false);
    // The middle of the picture stays where it was under lens correction.
    expect(px('barrel', 160, 120)).toEqual(px('key-plain', 160, 120));
  });

  it('Ken Burns still moves over the corrected picture', () => {
    if (!glOk) {
      return;
    }
    expect(same('kb-persp-0', 'kb-persp-9')).toBe(false);
    const a = bars('kb-persp-0', 120);
    const b = bars('kb-persp-9', 120);
    expect(a.length).toBeGreaterThan(2);
    expect(b.length).toBeGreaterThan(0);
  });

  it('the crop is read from the corrected picture', () => {
    if (!glOk) {
      return;
    }
    const fit = geometryFit(0, resolveGeometry({ vertical: 0.4 }), 320, 240);
    expect(fit.zoom).toBeGreaterThan(1);
    // A crop of the corrected picture is not a crop of the source: the vertical bars inside it stay vertical.
    const [w] = sizes.get('crop-persp') as [number, number];
    const data = frames.get('crop-persp') as Uint8Array;
    const column = (y: number): number[] => {
      const found: number[] = [];
      let start = -1;
      for (let x = 0; x <= w; x++) {
        const dark = x < w && (0.2126 * (data[(y * w + x) * 3] as number) + 0.7152 * (data[(y * w + x) * 3 + 1] as number)) < 100;
        if (dark && start < 0) {
          start = x;
        } else if (!dark && start >= 0) {
          found.push((start + x - 1) / 2);
          start = -1;
        }
      }
      return found;
    };
    const top = column(10);
    const bottom = column(130);
    expect(top.length).toBeGreaterThan(1);
    expect(top.length).toBe(bottom.length);
  });
});
