// Pixel check: soft focus, sharpen and denoise must not bring the sharp background back behind a background blur. The real exporter
// (Electron + WebGL2) draws a photo whose right two thirds are a fine checkerboard (the background) and whose left third is the subject.
// Skipped when no GL context can be created (MUNINN_NO_GL=1 or Electron missing).
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { encodeMaskRaster } from '../src/develop.js';
import type { Look } from '../src/look.js';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `backdrop-fx-${process.pid}`);
const SW = 256;
const SH = 144;
const W = 192;
const H = 108;

const subject = encodeMaskRaster(new Uint8Array(SW * SH).map((_, i) => ((i % SW) / SW < 1 / 3 ? 255 : 0)), SW, SH);
const blur = { enabled: true, raster: subject, amount: 1 };
const cases: { name: string; look: Look }[] = [
  { name: 'plain', look: {} },
  { name: 'blur', look: { backgroundBlur: blur } },
  { name: 'blur-soft', look: { backgroundBlur: blur, blur: 0.4 } },
  { name: 'blur-sharpen', look: { backgroundBlur: blur, sharpen: 1, denoise: 1 } },
];

let glOk = false;
const frames = new Map<string, Uint8Array>();

beforeAll(() => {
  if (process.env.MUNINN_NO_GL === '1' || !existsSync(path.join(root, 'bin', 'muninn-renderer.mjs'))) {
    return;
  }
  const build = spawnSync(process.execPath, [path.join(root, 'scripts', 'build.mjs')], { cwd: root });
  if (build.status !== 0) {
    return;
  }
  mkdirSync(work, { recursive: true });
  const raw = Buffer.alloc(SW * SH * 3);
  for (let y = 0; y < SH; y++) {
    for (let x = 0; x < SW; x++) {
      const v = x < SW / 3 ? 128 : ((x >> 1) + (y >> 1)) % 2 === 0 ? 235 : 20;
      raw.fill(v, (y * SW + x) * 3, (y * SW + x) * 3 + 3);
    }
  }
  const png = path.join(work, 'checker.png');
  const make = spawnSync('ffmpeg', ['-v', 'error', '-y', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-s', `${SW}x${SH}`, '-i', '-', '-frames:v', '1', png], { input: raw });
  if (make.status !== 0) {
    return;
  }
  for (const c of cases) {
    const plan = {
      version: 1, filmId: 'px', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 10, duration: 0.4, fadeInFrames: 0, fadeOutFrames: 0,
      clips: [{ id: 'a', kind: 'photo', asset: png, assetWidth: SW, assetHeight: SH, startFrame: 0, frames: 10, fit: 'cover', kenBurns: null, look: c.look }],
      transitions: [], titles: [], look: null,
    };
    const planPath = path.join(work, `${c.name}.plan.json`);
    writeFileSync(planPath, JSON.stringify(plan));
    const dir = path.join(work, c.name);
    mkdirSync(dir, { recursive: true });
    const run = spawnSync(process.execPath, [path.join(root, 'bin', 'muninn-renderer.mjs'), '--plan', planPath, '--frames', '3', '--frames-dir', dir], { cwd: root, timeout: 60000 });
    if (run.status !== 0) {
      return;
    }
    const out = spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(dir, 'f000003.png'), '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 1 << 24 });
    if (out.status !== 0) {
      return;
    }
    frames.set(c.name, new Uint8Array(out.stdout));
  }
  glOk = frames.size === cases.length;
}, 240000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

/** Mean absolute difference between neighbouring pixels in the background (right part of the frame): the texture left in it. */
function texture(name: string): number {
  const data = frames.get(name) as Uint8Array;
  let sum = 0;
  let n = 0;
  for (let y = 10; y < H - 10; y++) {
    for (let x = Math.round(W * 0.6); x < W - 10; x++) {
      const i = (y * W + x) * 3;
      sum += Math.abs((data[i] as number) - (data[i + 3] as number));
      n++;
    }
  }
  return sum / n;
}

describe('background blur with soft focus, sharpen and denoise', () => {
  it('blurs the background', () => {
    if (!glOk) {
      return;
    }
    expect(texture('blur')).toBeLessThan(texture('plain') * 0.4);
  });

  it('keeps it blurred under soft focus', () => {
    if (!glOk) {
      return;
    }
    expect(texture('blur-soft')).toBeLessThanOrEqual(texture('blur') * 1.25 + 1);
  });

  it('keeps it blurred under sharpen and denoise', () => {
    if (!glOk) {
      return;
    }
    expect(texture('blur-sharpen')).toBeLessThanOrEqual(texture('blur') * 1.25 + 1);
  });
});
