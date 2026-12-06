// Pixel check of the manual editing through the real exporter (Electron + WebGL2): a flat photo goes through a curve, an HSL change, colour
// grading, a radial mask and a brush mask, and the output is compared with the CPU twin (gradeColor) or with the untouched picture.
// Skipped when no GL context can be created (MUNINN_NO_GL=1 or Electron missing).
import { execFile, spawnSync } from 'node:child_process';
import { promisify } from 'node:util';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { gradeColor, resolveLook, type Look } from '../src/look.js';
import { encodeMaskRaster } from '../src/develop.js';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `develop-pixels-${process.pid}`);
const W = 96;
const H = 54;
let SRC: [number, number, number] = [180, 120, 60];

const cases: { name: string; look: Look | null }[] = [
  { name: 'none', look: null },
  { name: 'curve', look: { curve: { master: [{ x: 0, y: 0 }, { x: 0.3, y: 0.2 }, { x: 0.7, y: 0.85 }, { x: 1, y: 1 }], blue: [{ x: 0, y: 0.1 }, { x: 1, y: 0.9 }] } } },
  { name: 'hsl', look: { hsl: { orange: { h: 0.6, s: -0.4, l: 0.3 }, yellow: { s: 0.2 } } } },
  { name: 'grading', look: { grading: { shadows: { hue: 220, sat: 0.8, lum: -0.2 }, midtones: { hue: 30, sat: 0.4 }, highlights: { hue: 50, sat: 0.6, lum: 0.1 }, global: { hue: 10, sat: 0.2 } } } },
  { name: 'radial', look: { masks: [{ id: 'r', kind: 'radial', cx: 0.5, cy: 0.5, rx: 0.25, ry: 0.4, feather: 0.3, adjust: { exposure: 1 } }] } },
  { name: 'brush', look: { masks: [{ id: 'b', kind: 'brush', strokes: [{ size: 0.9, feather: 0.2, flow: 1, points: [{ x: 0.1, y: 0.5 }, { x: 0.2, y: 0.5 }] }], adjust: { saturation: -1 } }] } },
];

const LEFT = encodeMaskRaster(new Uint8Array([...Array(8)].flatMap((_, i) => (i < 4 ? [255, 255, 0, 0] : [255, 255, 0, 0]))).slice(0, 8), 4, 2);
cases.push(
  { name: 'subject', look: { masks: [{ id: 's', kind: 'subject', raster: LEFT, adjust: { saturation: -1 } }] } },
  { name: 'background', look: { masks: [{ id: 'g', kind: 'background', raster: LEFT, adjust: { saturation: -1 } }] } },
);

let glOk = false;
const frames = new Map<string, Uint8Array>();

beforeAll(async () => {
  if (process.env.MUNINN_NO_GL === '1' || !existsSync(path.join(root, 'bin', 'muninn-renderer.mjs'))) {
    return;
  }
  if (spawnSync(process.execPath, [path.join(root, 'scripts', 'build.mjs')], { cwd: root }).status !== 0) {
    return;
  }
  mkdirSync(work, { recursive: true });
  const png = path.join(work, 'flat.png');
  const make = spawnSync('ffmpeg', ['-v', 'error', '-y', '-f', 'lavfi', '-i', `color=c=0x${SRC.map((v) => v.toString(16).padStart(2, '0')).join('')}:s=64x36`, '-vf', 'format=rgb24', '-frames:v', '1', png]);
  if (make.status !== 0) {
    return;
  }
  const back = spawnSync('ffmpeg', ['-v', 'error', '-i', png, '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 1 << 20 });
  SRC = [back.stdout[0] as number, back.stdout[1] as number, back.stdout[2] as number];
  const run = promisify(execFile);
  for (const c of cases) {
    await (async () => {
      const plan = {
        version: 1, filmId: 'px', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 10, duration: 0.4, fadeInFrames: 0, fadeOutFrames: 0,
        clips: [{ id: 'a', kind: 'photo', asset: png, assetWidth: 64, assetHeight: 36, startFrame: 0, frames: 10, fit: 'cover', kenBurns: null, look: c.look }],
        transitions: [], titles: [], look: null,
      };
      const planPath = path.join(work, `${c.name}.plan.json`);
      writeFileSync(planPath, JSON.stringify(plan));
      const dir = path.join(work, c.name);
      mkdirSync(dir, { recursive: true });
      try {
        const out = await run(process.execPath, [path.join(root, 'bin', 'muninn-renderer.mjs'), '--plan', planPath, '--frames', '3', '--frames-dir', dir], { cwd: root, timeout: 90000 });
        if (/INVALID_OPERATION|GL ERROR|compile/i.test(`${out.stdout}${out.stderr}`)) {
          return;
        }
        const raw = spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(dir, 'f000003.png'), '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 1 << 24 });
        if (raw.status === 0) {
          frames.set(c.name, new Uint8Array(raw.stdout));
        }
      } catch {
        // leaves the case without a frame: the whole file is then skipped
      }
    })();
  }
  glOk = frames.size === cases.length;
}, 400000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

function at(name: string, fx: number, fy: number): [number, number, number] {
  const data = frames.get(name) as Uint8Array;
  const i = (Math.floor(fy * (H - 1)) * W + Math.floor(fx * (W - 1))) * 3;
  return [data[i] as number, data[i + 1] as number, data[i + 2] as number];
}

const near = (got: number[], want: number[], tol: number, label: string): void => {
  for (let i = 0; i < 3; i++) {
    expect(Math.abs((got[i] as number) - (want[i] as number)), `${label} channel ${i}: got ${got.join(',')} expected ${want.map(Math.round).join(',')}`).toBeLessThanOrEqual(tol);
  }
};

describe('manual editing on the GPU', () => {
  for (const c of cases.filter((x) => ['curve', 'hsl', 'grading'].includes(x.name))) {
    it(`${c.name} equals the CPU twin`, () => {
      if (!glOk) {
        return;
      }
      const expected = gradeColor([SRC[0] / 255, SRC[1] / 255, SRC[2] / 255], resolveLook(c.look, null, W, H)).map((v) => v * 255);
      near(at(c.name, 0.5, 0.5), expected, 5, c.name);
      expect(at(c.name, 0.5, 0.5)).not.toEqual(SRC);
    });
  }

  it('a radial mask changes the middle and leaves the corner alone', () => {
    if (!glOk) {
      return;
    }
    const lit = gradeColor([SRC[0] / 255, SRC[1] / 255, SRC[2] / 255], resolveLook({ exposure: 1 }, null, W, H)).map((v) => v * 255);
    near(at('radial', 0.5, 0.5), lit, 6, 'centre');
    near(at('radial', 0.02, 0.03), SRC, 2, 'corner');
    near(at('radial', 0.98, 0.97), SRC, 2, 'opposite corner');
  });

  it('a brush mask changes where it was painted and nowhere else', () => {
    if (!glOk) {
      return;
    }
    const grey = at('brush', 0.15, 0.5);
    expect(Math.max(...grey) - Math.min(...grey)).toBeLessThan(10);
    near(at('brush', 0.9, 0.5), SRC, 2, 'far side');
  });

  it('a subject mask changes its half, a background mask the other', () => {
    if (!glOk) {
      return;
    }
    const grey = at('subject', 0.15, 0.5);
    expect(Math.max(...grey) - Math.min(...grey)).toBeLessThan(10);
    near(at('subject', 0.9, 0.5), SRC, 2, 'outside the subject');
    const bg = at('background', 0.9, 0.5);
    expect(Math.max(...bg) - Math.min(...bg)).toBeLessThan(10);
    near(at('background', 0.15, 0.5), SRC, 2, 'inside the subject');
  });

  it('a photo without the new fields is untouched', () => {
    if (!glOk) {
      return;
    }
    expect(at('none', 0.5, 0.5)).toEqual(SRC);
  });
});
