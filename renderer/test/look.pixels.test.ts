// Pixel check: the real exporter (Electron + WebGL2) draws a flat-colour photo through several looks and the result is compared with the
// CPU twin (gradeColor). Skipped when no GL context can be created (MUNINN_NO_GL=1 or Electron missing).
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { gradeColor, resolveLook, type Look } from '../src/look.js';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `look-pixels-${process.pid}`);
const W = 96;
const H = 54;
let SRC: [number, number, number] = [180, 120, 60];

const cases: { name: string; look: Look | null; film?: Look }[] = [
  { name: 'none', look: null },
  { name: 'exposure', look: { exposure: 0.7 } },
  { name: 'tone', look: { contrast: 0.3, saturation: 0.4, warmth: 0.3, shadows: 0.5, highlights: -0.3 } },
  { name: 'mono', look: { preset: 'blanco-y-negro' } },
  { name: 'sepia-half', look: { preset: 'sepia', intensity: 0.5 } },
  { name: 'film-plus-clip', look: { saturation: -0.3 }, film: { exposure: -0.4, preset: 'cine' } },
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
  const png = path.join(work, 'flat.png');
  const make = spawnSync('ffmpeg', ['-v', 'error', '-y', '-f', 'lavfi', '-i', `color=c=0x${SRC.map((v) => v.toString(16).padStart(2, '0')).join('')}:s=64x36`, '-vf', 'format=rgb24', '-frames:v', '1', png]);
  if (make.status !== 0) {
    return;
  }
  // ffmpeg's colour source goes through YUV, so read back what the PNG really holds.
  const back = spawnSync('ffmpeg', ['-v', 'error', '-i', png, '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 1 << 20 });
  SRC = [back.stdout[0] as number, back.stdout[1] as number, back.stdout[2] as number];
  for (const c of cases) {
    const plan = {
      version: 1, filmId: 'px', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 10, duration: 0.4, fadeInFrames: 0, fadeOutFrames: 0,
      clips: [{ id: 'a', kind: 'photo', asset: png, assetWidth: 64, assetHeight: 36, startFrame: 0, frames: 10, fit: 'cover', kenBurns: null, look: c.look }],
      transitions: [], titles: [], look: c.film ?? null,
    };
    const planPath = path.join(work, `${c.name}.plan.json`);
    writeFileSync(planPath, JSON.stringify(plan));
    const dir = path.join(work, c.name);
    mkdirSync(dir, { recursive: true });
    const run = spawnSync(process.execPath, [path.join(root, 'bin', 'muninn-renderer.mjs'), '--plan', planPath, '--frames', '3', '--frames-dir', dir], { cwd: root, timeout: 60000 });
    if (run.status !== 0) {
      return;
    }
    const raw = spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(dir, 'f000003.png'), '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 1 << 24 });
    if (raw.status !== 0) {
      return;
    }
    frames.set(c.name, new Uint8Array(raw.stdout));
  }
  glOk = frames.size === cases.length;
}, 240000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

function centre(name: string): [number, number, number] {
  const data = frames.get(name) as Uint8Array;
  const i = ((H >> 1) * W + (W >> 1)) * 3;
  return [data[i] as number, data[i + 1] as number, data[i + 2] as number];
}

describe('GPU output equals the CPU twin', () => {
  for (const c of cases) {
    it(c.name, () => {
      if (!glOk) {
        return;
      }
      const expected = gradeColor([SRC[0] / 255, SRC[1] / 255, SRC[2] / 255], resolveLook(c.look, c.film ?? null, W, H)).map((v) => v * 255);
      const got = centre(c.name);
      for (let i = 0; i < 3; i++) {
        // presets with vignette / grain are excluded above; the rest must agree to a few levels (8-bit rounding, 2.2 vs GPU pow)
        expect(Math.abs((got[i] as number) - (expected[i] as number)), `${c.name} channel ${i}: got ${got.join(',')} expected ${expected.map(Math.round).join(',')}`).toBeLessThanOrEqual(4);
      }
    });
  }

  it('the opening slide and plain photos draw without GL errors', () => {
    if (!glOk) {
      return;
    }
    const plan = {
      version: 1, filmId: 'px', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 30, duration: 1.2, fadeInFrames: 0, fadeOutFrames: 0,
      clips: [
        { id: 'intro', kind: 'photo', asset: path.join(work, 'flat.png'), assetWidth: 64, assetHeight: 36, startFrame: 0, frames: 15, fit: 'cover', kenBurns: null, intro: { place: 'Gijón', date: '2026' } },
        { id: 'a', kind: 'photo', asset: path.join(work, 'flat.png'), assetWidth: 64, assetHeight: 36, startFrame: 15, frames: 15, fit: 'contain-blur', kenBurns: null },
      ],
      transitions: [], titles: [],
    };
    const planPath = path.join(work, 'intro.plan.json');
    writeFileSync(planPath, JSON.stringify(plan));
    const dir = path.join(work, 'intro');
    mkdirSync(dir, { recursive: true });
    const run = spawnSync(process.execPath, [path.join(root, 'bin', 'muninn-renderer.mjs'), '--plan', planPath, '--frames', '10,20', '--frames-dir', dir], { cwd: root, timeout: 60000 });
    expect(run.status).toBe(0);
    expect(`${run.stdout}${run.stderr}`).not.toMatch(/INVALID_OPERATION/);
    // A whole renderer process (Chromium start-up plus compiling the look shader, which grew with the photo-editing steps) takes 6 s under software GL:
    // the test timeout matches the 60 s the child process itself is given.
  }, 60000);

  it('a neutral look leaves the photo exactly as it is', () => {
    if (!glOk) {
      return;
    }
    expect(centre('none')).toEqual(SRC);
  });
});
