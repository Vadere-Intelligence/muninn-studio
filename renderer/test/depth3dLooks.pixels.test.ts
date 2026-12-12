// «Foto en 3D» with looks that read the mip chain of the picture (soft focus, sharpen, clarity), through the real exporter (Electron + WebGL2). With the camera still
// (amount 0) a 3D scene must look like the same photo drawn flat with the same look: the picture the 3D pass makes used to have no mip levels, so soft focus gave
// shifted sharp copies and sharpen did nothing. Skipped when no GL context can be created.
import { mkdirSync, rmSync } from 'node:fs';
import path from 'node:path';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { exporterReady, renderFrames, workDir, writePng } from './exporterFrames.js';

const work = workDir('depth3d-looks-pixels');
const W = 320;
const H = 180;

// Fine detail everywhere (a 4-pixel checker in two colours), so any blur or sharpening shows.
const checker = (x: number, y: number): [number, number, number, number] => (((x >> 2) + (y >> 2)) % 2 ? [220, 200, 60, 255] : [40, 60, 160, 255]);

const LOOKS: Record<string, Record<string, number>> = {
  none: {},
  soft: { blur: 0.6 },
  sharp: { sharpen: 1, clarity: 1 },
};

/** Mean absolute difference per channel between two frames, inside a margin of 20 pixels. */
function meanDiff(a: Uint8Array, b: Uint8Array): number {
  let sum = 0;
  let n = 0;
  for (let y = 20; y < H - 20; y++) {
    for (let x = 20; x < W - 20; x++) {
      for (let c = 0; c < 3; c++) {
        const i = (y * W + x) * 3 + c;
        sum += Math.abs((a[i] as number) - (b[i] as number));
        n++;
      }
    }
  }
  return sum / n;
}

/** Standard deviation of the green channel inside a margin of 20 pixels (how much of the checker is left). */
function spread(a: Uint8Array): number {
  const values: number[] = [];
  for (let y = 20; y < H - 20; y++) {
    for (let x = 20; x < W - 20; x++) {
      values.push(a[(y * W + x) * 3 + 1] as number);
    }
  }
  const mean = values.reduce((s, v) => s + v, 0) / values.length;
  return Math.sqrt(values.reduce((s, v) => s + (v - mean) ** 2, 0) / values.length);
}

let gl = false;
const frames: Record<string, Uint8Array> = {};

beforeAll(async () => {
  if (!exporterReady()) {
    return;
  }
  mkdirSync(work, { recursive: true });
  writePng(path.join(work, 'photo.png'), W, H, checker);
  writePng(path.join(work, 'depth.png'), W, H, () => [255, 0, 0, 255]);
  writePng(path.join(work, 'bg.png'), W, H, (x, y) => {
    const c = checker(x, y);
    return [c[0], c[1], c[2], 0];
  });
  const depth3d = { depth: path.join(work, 'depth.png'), depthWidth: W, depthHeight: H, background: path.join(work, 'bg.png'), backgroundWidth: W, backgroundHeight: H, amount: 0, motion: 'slide' };
  // One film: each look flat, then in 3D, 20 frames each.
  const names = Object.keys(LOOKS).flatMap((k) => [`${k}-flat`, `${k}-3d`]);
  const clips = names.map((name, i) => ({
    id: `c${i}`, kind: 'photo', asset: path.join(work, 'photo.png'), assetWidth: W, assetHeight: H, startFrame: i * 20, frames: 20, fit: 'cover', kenBurns: null,
    look: LOOKS[name.split('-')[0] as string], ...(name.endsWith('3d') ? { depth3d } : {}),
  }));
  const plan = { version: 1, filmId: 'd3l', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: names.length * 20, duration: (names.length * 20) / 25, fadeInFrames: 0, fadeOutFrames: 0, clips, transitions: [], titles: [] };
  const out = await renderFrames(work, 'looks', plan, names.map((_, i) => i * 20 + 10));
  if (out) {
    names.forEach((name, i) => {
      frames[name] = out.frames[i] as Uint8Array;
    });
    gl = true;
  }
}, 300000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

describe('looks on a 3D photo', () => {
  it('renders (set MUNINN_PX_STRICT=1 to fail instead of skipping when it cannot)', () => {
    if (process.env.MUNINN_PX_STRICT === '1') {
      expect(gl).toBe(true);
    }
  });

  it('softens the 3D picture like the flat photo (a haze, not shifted sharp copies)', () => {
    if (!gl) {
      return;
    }
    const flat = frames['soft-flat'] as Uint8Array;
    const deep = frames['soft-3d'] as Uint8Array;
    expect(spread(flat)).toBeLessThan(12);
    expect(spread(deep)).toBeLessThan(12);
    expect(meanDiff(flat, deep)).toBeLessThan(6);
  });

  it('sharpens the 3D picture like the flat photo', () => {
    if (!gl) {
      return;
    }
    // The 3D pass resamples the picture a little (its margin), so compare what sharpening adds to each rather than the pixels.
    const flatGain = spread(frames['sharp-flat'] as Uint8Array) - spread(frames['none-flat'] as Uint8Array);
    const deepGain = spread(frames['sharp-3d'] as Uint8Array) - spread(frames['none-3d'] as Uint8Array);
    expect(flatGain).toBeGreaterThan(5);
    expect(deepGain).toBeGreaterThan(flatGain * 0.6);
  });
});
