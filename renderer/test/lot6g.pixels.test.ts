// Lot 6g on the GPU: image effects, particles (deterministic), imported effects and 3D transitions, through the real exporter.
// Skipped when no GL context can be created (MUNINN_NO_GL=1 or the exporter missing).
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { deflateSync } from 'node:zlib';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `lot6g-pixels-${process.pid}`);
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
const same = (a: Uint8Array, b: Uint8Array): boolean => a.length === b.length && a.every((v, i) => v === b[i]);
const near = (a: [number, number, number], b: [number, number, number], tol: number): boolean => a.every((v, i) => Math.abs(v - (b[i] as number)) <= tol);

const particleItem = (id: string, style: string, seed: number, density = 0.8): unknown => ({
  id, kind: 'particles', source: `particles:${style}`, sourceWidth: 0, sourceHeight: 0, hdr: false, in: 0, anchor: 'time', start: 0, duration: 4, x: 0.5, y: 0.5, width: 1, aspect: 0, rotation: 0, opacity: 1, fit: 'cover', focusX: 0.5, focusY: 0.5, zoom: 1,
  radius: 0, mask: { shape: 'none', feather: 0 }, border: 0, borderColor: '#ffffff', shadow: 0, key: { mode: 'none', color: '#00ff00', tolerance: 0.35, softness: 0.15, spill: 0.5, invert: false }, blend: 'normal',
  animation: { in: 'none', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none' }, particles: { style, density, speed: 1, size: 2, color: '#ffffff', seed },
});

let flat: Uint8Array | null = null;
let negative: Uint8Array | null = null;
let duo: Uint8Array | null = null;
let mirror: Uint8Array | null = null;
let custom: Uint8Array | null = null;
let snowA: Uint8Array | null = null;
let snowB: Uint8Array | null = null;
let snowSeed: Uint8Array | null = null;
let snowNone: Uint8Array | null = null;
let cubeStart: Uint8Array | null = null;
let cubeMid: Uint8Array | null = null;
let cubeEnd: Uint8Array | null = null;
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
  png(path.join(work, 'flat.png'), 640, 360, () => [200, 100, 50, 255]);
  png(path.join(work, 'halves.png'), 640, 360, (x) => (x < 320 ? [220, 40, 40, 255] : [40, 40, 220, 255]));
  png(path.join(work, 'green.png'), 640, 360, () => [30, 180, 60, 255]);
  const clip = (id: string, file: string, extra: object = {}, start = 0, frames = 50): unknown => ({ id, kind: 'photo', asset: path.join(work, file), assetWidth: 640, assetHeight: 360, startFrame: start, frames, fit: 'cover', kenBurns: null, ...extra });
  const plan = (clips: unknown[], extra: object = {}): unknown => ({ version: 1, filmId: 'px', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 50, duration: 2, fadeInFrames: 0, fadeOutFrames: 0, clips, transitions: [], titles: [], ...extra });
  const overlay = (item: unknown): unknown => ({ id: (item as { id: string }).id, startFrame: 0, frames: 50, asset: '', assetWidth: 0, assetHeight: 0, item });

  flat = render('flat', plan([clip('a', 'flat.png')]), 3);
  negative = render('neg', plan([clip('a', 'flat.png', { look: { fx: 'negative', fxAmount: 1 } })]), 3);
  duo = render('duo', plan([clip('a', 'flat.png', { look: { fx: 'duo-ocean', fxAmount: 1 } })]), 3);
  mirror = render('mirror', plan([clip('a', 'halves.png', { look: { fx: 'mirror-h', fxAmount: 1 } })]), 3);
  custom = render(
    'custom',
    plan([clip('a', 'flat.png', { look: { fx: 'user:invierte', fxAmount: 1 } })], { customShaders: [{ id: 'user:invierte', kind: 'effect', label: 'Invierte', glsl: 'vec4 effect(vec2 uv) { vec4 c = getColor(uv); return vec4(1.0 - c.rgb, 1.0); }' }] }),
    3,
  );
  snowA = render('snow-a', plan([clip('a', 'green.png')], { overlays: [overlay(particleItem('p1', 'snow', 7))] }), 30);
  snowB = render('snow-b', plan([clip('a', 'green.png')], { overlays: [overlay(particleItem('p1', 'snow', 7))] }), 30);
  snowSeed = render('snow-c', plan([clip('a', 'green.png')], { overlays: [overlay(particleItem('p1', 'snow', 8))] }), 30);
  snowNone = render('snow-d', plan([clip('a', 'green.png')], { overlays: [overlay(particleItem('p1', 'snow', 7, 0))] }), 30);
  const cubePlan = plan([clip('a', 'green.png', {}, 0, 30), clip('b', 'halves.png', {}, 10, 40)], { transitions: [{ fromClip: 'a', toClip: 'b', startFrame: 10, frames: 20, name: 'M3dCube', params: {} }] });
  cubeStart = render('cube-a', cubePlan, 10);
  cubeMid = render('cube-b', cubePlan, 20);
  cubeEnd = render('cube-c', cubePlan, 30);
  glOk = !!(flat && negative && duo && mirror && custom && snowA && snowB && snowSeed && snowNone && cubeStart && cubeMid && cubeEnd);
}, 360000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

describe('lot 6g on the GPU', () => {
  it('the exporter ran (skipped only without a GL context)', () => {
    if (process.env.MUNINN_NO_GL !== '1') {
      expect(glOk).toBe(true);
    }
  });

  it('negative inverts the colour and a duotone maps a flat colour to one tone of its gradient', () => {
    if (!glOk) {
      return;
    }
    const base = px(flat!, 160, 90);
    expect(near(px(negative!, 160, 90), [255 - base[0], 255 - base[1], 255 - base[2]], 4)).toBe(true);
    const d = px(duo!, 160, 90);
    expect(d[2]).toBeGreaterThan(d[0] - 40);
    expect(same(duo!, flat!)).toBe(false);
  });

  it('mirror-h makes the right half a copy of the left', () => {
    if (!glOk) {
      return;
    }
    expect(near(px(mirror!, 60, 90), [220, 40, 40], 6)).toBe(true);
    expect(near(px(mirror!, 260, 90), [220, 40, 40], 6)).toBe(true);
  });

  it('an imported effect runs in the layer shader', () => {
    if (!glOk) {
      return;
    }
    const base = px(flat!, 160, 90);
    expect(near(px(custom!, 160, 90), [255 - base[0], 255 - base[1], 255 - base[2]], 5)).toBe(true);
  });

  it('says what the compiler of the film says about an imported shader', () => {
    if (!glOk) {
      return;
    }
    const check = (shader: object): string | undefined => {
      const file = path.join(work, 'check.json');
      writeFileSync(file, JSON.stringify({ id: 'user:check', label: 'x', ...shader }));
      const run = spawnSync(process.execPath, [path.join(root, 'bin', 'muninn-renderer.mjs'), '--check-shader', file], { cwd: root, timeout: 90000, encoding: 'utf8' });
      return /^SHADER_PROBLEM (.*)$/m.exec(run.stdout)?.[1];
    };
    expect(check({ kind: 'effect', glsl: 'uniform float x; // = 0.5\nvec4 effect(vec2 uv) { return getColor(uv) * x * amount; }' })).toBe('null');
    expect(check({ kind: 'transition', glsl: 'vec4 transition(vec2 uv) { return mix(getFromColor(uv), getToColor(uv), progress); }' })).toBe('null');
    expect(check({ kind: 'effect', glsl: 'vec4 effect(vec2 uv) { return missing_name; }' })).toContain('missing_name');
    expect(check({ kind: 'transition', glsl: 'float f(float x); vec4 transition(vec2 uv) { return vec4(f(uv.x)); }' })).toMatch(/^".+"$/);
  }, 120_000);

  it('particles: same seed gives the same frame, another seed another frame, density 0 draws nothing', () => {
    if (!glOk) {
      return;
    }
    expect(same(snowA!, snowB!)).toBe(true);
    expect(same(snowA!, snowSeed!)).toBe(false);
    expect(same(snowA!, snowNone!)).toBe(false);
    let bright = 0;
    for (let i = 0; i < snowA!.length; i += 3) {
      if ((snowA![i] as number) > 150) {
        bright++;
      }
    }
    expect(bright).toBeGreaterThan(40);
    expect(near(px(snowNone!, 5, 5), [30, 180, 60], 3)).toBe(true);
  });

  it('the 3D cube starts on the first picture, shows the dark backdrop around the turning cube and ends on the second', () => {
    if (!glOk) {
      return;
    }
    expect(near(px(cubeStart!, 160, 90), [30, 180, 60], 8)).toBe(true);
    const corner = px(cubeMid!, 3, 3);
    expect(corner[0] + corner[1] + corner[2]).toBeLessThan(60);
    expect(near(px(cubeEnd!, 60, 90), [220, 40, 40], 12) || near(px(cubeEnd!, 260, 90), [40, 40, 220], 12)).toBe(true);
  });
});
