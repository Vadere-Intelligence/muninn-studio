// The Muninn "X*" transitions (xfade-style wipes, slices, covers, reveals, squeezes, soft fades) on the GPU, through the real exporter:
// every one of them must show exactly picture A at progress 0 and exactly picture B when it ends, and something in between in the middle.
// Skipped when no GL context can be created (MUNINN_NO_GL=1 or the exporter missing).
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { deflateSync } from 'node:zlib';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { listTransitions } from '../src/transitionLibrary.js';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `xfade-pixels-${process.pid}`);
const W = 320;
const H = 180;
const X_NAMES = listTransitions().filter((t) => /^X[A-Z]/.test(t.name)).map((t) => t.name);
const STEP = 20;
const LEN = 10;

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

function dump(name: string, plan: unknown, wanted: number[]): Map<number, Uint8Array> | null {
  const file = path.join(work, `${name}.plan.json`);
  writeFileSync(file, JSON.stringify(plan));
  const dir = path.join(work, name);
  mkdirSync(dir, { recursive: true });
  const run = spawnSync(process.execPath, [path.join(root, 'bin', 'muninn-renderer.mjs'), '--plan', file, '--frames', wanted.join(','), '--frames-dir', dir], { cwd: root, timeout: 240000 });
  if (run.status !== 0) {
    return null;
  }
  const out = new Map<number, Uint8Array>();
  for (const f of wanted) {
    const raw = spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(dir, `f${String(f).padStart(6, '0')}.png`), '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 1 << 25 });
    if (raw.status !== 0 || raw.stdout.length !== W * H * 3) {
      return null;
    }
    out.set(f, new Uint8Array(raw.stdout));
  }
  return out;
}

const maxDiff = (a: Uint8Array, b: Uint8Array): number => a.reduce((m, v, i) => Math.max(m, Math.abs(v - (b[i] as number))), 0);

/** Fraction of pixels that differ visibly (more than 12 levels in any channel). */
const changed = (a: Uint8Array, b: Uint8Array): number => {
  let n = 0;
  for (let i = 0; i < a.length; i += 3) {
    if (Math.abs((a[i] as number) - (b[i] as number)) > 12 || Math.abs((a[i + 1] as number) - (b[i + 1] as number)) > 12 || Math.abs((a[i + 2] as number) - (b[i + 2] as number)) > 12) {
      n++;
    }
  }
  return n / (a.length / 3);
};

let frames: Map<number, Uint8Array> | null = null;
let refA: Uint8Array | undefined;
let refB: Uint8Array | undefined;

beforeAll(() => {
  if (process.env.MUNINN_NO_GL === '1' || !existsSync(path.join(root, 'bin', 'muninn-renderer.mjs'))) {
    return;
  }
  if (spawnSync(process.execPath, [path.join(root, 'scripts', 'build.mjs')], { cwd: root }).status !== 0) {
    return;
  }
  mkdirSync(work, { recursive: true });
  png(path.join(work, 'a.png'), 640, 360, (x, y) => [60 + (x * 90) / 640, 190 - (y * 90) / 360, 40, 255]);
  png(path.join(work, 'b.png'), 640, 360, (x, y) => [30, 70 + (y * 90) / 360, 120 + (x * 90) / 640, 255]);
  const clip = (id: string, file: string, start: number): unknown => ({ id, kind: 'photo', asset: path.join(work, file), assetWidth: 640, assetHeight: 360, startFrame: start, frames: STEP + LEN, fit: 'cover', kenBurns: null });
  const clips = X_NAMES.map((_, i) => clip(`c${i}`, i % 2 === 0 ? 'a.png' : 'b.png', i * STEP)).concat([clip(`c${X_NAMES.length}`, X_NAMES.length % 2 === 0 ? 'a.png' : 'b.png', X_NAMES.length * STEP)]);
  const transitions = X_NAMES.map((name, i) => ({ fromClip: `c${i}`, toClip: `c${i + 1}`, startFrame: (i + 1) * STEP, frames: LEN, name, params: {} }));
  const total = (X_NAMES.length + 1) * STEP + LEN;
  const plan = (cs: unknown[], ts: unknown[], n: number): unknown => ({ version: 1, filmId: 'px', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: n, duration: n / 25, fadeInFrames: 0, fadeOutFrames: 0, clips: cs, transitions: ts, titles: [] });
  const wanted = X_NAMES.flatMap((_, i) => [(i + 1) * STEP - 1, (i + 1) * STEP, (i + 1) * STEP + LEN / 2, (i + 1) * STEP + LEN - 1, (i + 1) * STEP + LEN]);
  frames = dump('chain', plan(clips, transitions, total), wanted);
  refA = dump('ref-a', plan([clip('a', 'a.png', 0)], [], 30), [3])?.get(3);
  refB = dump('ref-b', plan([clip('b', 'b.png', 0)], [], 30), [3])?.get(3);
}, 600000);

afterAll(() => {
  if (!process.env.XF_KEEP) { rmSync(work, { recursive: true, force: true }); }
});

describe('X* transitions on the GPU', () => {
  it('the exporter ran (skipped only without a GL context)', () => {
    if (process.env.MUNINN_NO_GL !== '1') {
      expect(frames && refA && refB).toBeTruthy();
    }
  });

  it('every one stays on picture A at the start, settles on picture B at the end and mixes both in the middle', () => {
    if (!frames || !refA || !refB) {
      return;
    }
    X_NAMES.forEach((name, i) => {
      const from = i % 2 === 0 ? refA! : refB!;
      const to = i % 2 === 0 ? refB! : refA!;
      const before = frames!.get((i + 1) * STEP - 1)!;
      const first = frames!.get((i + 1) * STEP)!;
      const mid = frames!.get((i + 1) * STEP + LEN / 2)!;
      const last = frames!.get((i + 1) * STEP + LEN - 1)!;
      const after = frames!.get((i + 1) * STEP + LEN)!;
      expect(maxDiff(before, from), `${name} before`).toBeLessThanOrEqual(2);
      expect(maxDiff(after, to), `${name} after`).toBeLessThanOrEqual(2);
      // The first and last frames sit at progress 0.05 / 0.95: still (almost) all A, respectively all B.
      if (!name.startsWith('XFade')) {
        expect(changed(first, from), `${name} first frame vs A`).toBeLessThan(0.2);
        expect(changed(last, to), `${name} last frame vs B`).toBeLessThan(0.2);
      }
      expect(changed(mid, from), `${name} mid vs A`).toBeGreaterThan(0.05);
      expect(changed(mid, to), `${name} mid vs B`).toBeGreaterThan(0.05);
    });
  });
});
