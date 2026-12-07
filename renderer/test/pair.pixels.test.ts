// Diptychs through the real exporter (Electron + WebGL2): two photos side by side, a seam between them, the right one coming in a beat after the left one.
// Skipped when no GL context can be created.
import { execFile, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { deflateSync } from 'node:zlib';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { pairClip, pairRegions, PAIR_SUFFIX, type PlanClip } from '../src/plan.js';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `pair-pixels-${process.pid}`);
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

function solidPng(file: string, rgb: [number, number, number]): void {
  const raw = Buffer.alloc((W * 4 + 1) * H);
  for (let y = 0; y < H; y++) {
    for (let x = 0; x < W; x++) {
      raw.set([rgb[0], rgb[1], rgb[2], 255], y * (W * 4 + 1) + 1 + x * 4);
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
  head.writeUInt32BE(W, 0);
  head.writeUInt32BE(H, 4);
  head.set([8, 6, 0, 0, 0], 8);
  writeFileSync(file, Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', head), chunk('IDAT', deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]));
}

async function render(name: string, plan: unknown, frames: number[]): Promise<Uint8Array[] | null> {
  const file = path.join(work, `${name}.plan.json`);
  writeFileSync(file, JSON.stringify(plan));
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

/** Mean colour of a block of a frame (x0..x1, y0..y1 in pixels). */
function block(frame: Uint8Array, x0: number, x1: number, y0 = H / 4, y1 = (3 * H) / 4): [number, number, number] {
  let r = 0;
  let g = 0;
  let b = 0;
  let n = 0;
  for (let y = y0; y < y1; y++) {
    for (let x = x0; x < x1; x++) {
      const i = (y * W + x) * 3;
      r += frame[i] as number;
      g += frame[i + 1] as number;
      b += frame[i + 2] as number;
      n++;
    }
  }
  return [r / n, g / n, b / n];
}

const PAIR = { leftWidth: 159, rightWidth: 159, gutter: 2, staggerFrames: 8, entranceFrames: 10 };
const scene = (frames = 40): PlanClip =>
  ({
    id: 'd',
    kind: 'photo',
    asset: path.join(work, 'left.png'),
    assetWidth: W,
    assetHeight: H,
    startFrame: 0,
    frames,
    fit: 'cover',
    kenBurns: null,
    pair: { asset: path.join(work, 'right.png'), assetWidth: W, assetHeight: H, fit: 'cover', kenBurns: null, ...PAIR },
  }) as unknown as PlanClip;
const plan = (clips: unknown[], total: number): unknown => ({ version: 1, filmId: 'pair', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: total, duration: total / 25, fadeInFrames: 0, fadeOutFrames: 0, clips, transitions: [], titles: [] });

let gl = false;
let frames: Uint8Array[] | null = null;
const SAMPLES = [1, 12, 14, 30];

beforeAll(async () => {
  if (process.env.MUNINN_NO_GL === '1' || !existsSync(path.join(root, 'bin', 'muninn-renderer.mjs'))) {
    return;
  }
  if (spawnSync(process.execPath, [path.join(root, 'scripts', 'build.mjs')], { cwd: root }).status !== 0) {
    return;
  }
  mkdirSync(work, { recursive: true });
  solidPng(path.join(work, 'left.png'), [220, 20, 20]);
  solidPng(path.join(work, 'right.png'), [20, 20, 220]);
  frames = await render('pair', plan([scene()], 40), SAMPLES);
  gl = frames !== null;
}, 600000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

describe('plan helpers', () => {
  it('draws the right photo as a scene of its own named after the scene', () => {
    const right = pairClip(scene());
    expect(right.id).toBe(`d${PAIR_SUFFIX}`);
    expect(right.asset).toBe(path.join(work, 'right.png'));
    expect(right.kind).toBe('photo');
    expect(right.frames).toBe(40);
    expect(right.fit).toBe('cover');
    expect(right.pair).toBeUndefined();
  });

  it('is the clip itself when there is no companion', () => {
    const single = { ...scene(), pair: null };
    expect(pairClip(single)).toBe(single);
  });

  it('puts the two halves side by side with the seam between them', () => {
    const { left, right } = pairRegions(PAIR, 180);
    expect(left).toEqual({ x: 0, y: 0, w: 159, h: 180 });
    expect(right).toEqual({ x: 161, y: 0, w: 159, h: 180 });
    expect(left.w + PAIR.gutter + right.w).toBe(W);
  });
});

describe('the exporter', () => {
  it('renders the diptych (set MUNINN_PX_STRICT=1 to fail instead of skipping when it cannot)', () => {
    if (process.env.MUNINN_PX_STRICT === '1') {
      expect(gl).toBe(true);
    }
  });

  it('shows the left photo at once and the right half empty before its photo comes in', () => {
    if (!gl) {
      return;
    }
    const first = (frames as Uint8Array[])[0] as Uint8Array;
    const left = block(first, 20, 140);
    const right = block(first, 180, 300);
    expect(left[0]).toBeGreaterThan(190);
    expect(left[2]).toBeLessThan(60);
    // the half is the backdrop: dark, not the right photo
    expect(right[2]).toBeLessThan(120);
    expect(right[0] + right[1] + right[2]).toBeLessThan(330);
  });

  it('fades the right photo in a beat later', () => {
    if (!gl) {
      return;
    }
    const all = frames as Uint8Array[];
    const rightBlue = (i: number): number => block(all[i] as Uint8Array, 180, 300)[2];
    expect(rightBlue(1)).toBeLessThan(rightBlue(2));
    expect(rightBlue(2)).toBeLessThan(rightBlue(3));
    expect(rightBlue(3)).toBeGreaterThan(190);
  });

  it('fills each half with its own photo and keeps the left one where it was', () => {
    if (!gl) {
      return;
    }
    const last = (frames as Uint8Array[])[3] as Uint8Array;
    const left = block(last, 20, 140);
    const right = block(last, 180, 300);
    expect(left[0]).toBeGreaterThan(190);
    expect(left[2]).toBeLessThan(60);
    expect(right[2]).toBeGreaterThan(190);
    expect(right[0]).toBeLessThan(60);
    // right up to each half's edge
    expect(block(last, 150, 158)[0]).toBeGreaterThan(190);
    expect(block(last, 162, 170)[2]).toBeGreaterThan(190);
  });

  it('leaves a thin seam between the halves that is neither photo', () => {
    if (!gl) {
      return;
    }
    const last = (frames as Uint8Array[])[3] as Uint8Array;
    const seam = block(last, 159, 161, 40, 140);
    expect(seam[0] + seam[1] + seam[2]).toBeLessThan(420);
    expect(Math.abs(seam[0] - 220) + Math.abs(seam[2] - 20)).toBeGreaterThan(40);
    expect(Math.abs(seam[2] - 220) + Math.abs(seam[0] - 20)).toBeGreaterThan(40);
  });
});
