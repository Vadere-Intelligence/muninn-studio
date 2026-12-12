// The corner mini-map through the real exporter (Electron + WebGL2): drawn in its corner with its shadow, the rest of the picture untouched, the marker moving along
// the track, and also over a diptych (whose halves skipped it). Skipped when no GL context can be created.
import { mkdirSync, rmSync } from 'node:fs';
import path from 'node:path';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { miniMapRect } from '../src/map/miniMap.js';
import { exporterReady, renderFrames, workDir, writePng } from './exporterFrames.js';

const work = workDir('mini-map-pixels');
const W = 640;
const H = 360;
const GREY: [number, number, number, number] = [128, 128, 128, 255];

const track: [number, number][] = Array.from({ length: 40 }, (_, i) => [43.36 + i * 0.006, -5.85 + i * 0.008 + Math.sin(i / 4) * 0.01]);
const mini = { corner: 'br', style: 'classic', transport: 'car', track, from: track[0], to: track[track.length - 1] };

/** Mean absolute difference from plain grey over a rectangle (x, y from the top left). */
function offGrey(frame: Uint8Array, x0: number, y0: number, w: number, h: number): number {
  let sum = 0;
  let n = 0;
  for (let y = Math.max(0, y0); y < Math.min(H, y0 + h); y++) {
    for (let x = Math.max(0, x0); x < Math.min(W, x0 + w); x++) {
      for (let c = 0; c < 3; c++) {
        sum += Math.abs((frame[(y * W + x) * 3 + c] as number) - 128);
        n++;
      }
    }
  }
  return n === 0 ? 0 : sum / n;
}

/** Mean absolute difference between two frames over a rectangle. */
function diff(a: Uint8Array, b: Uint8Array, x0: number, y0: number, w: number, h: number): number {
  let sum = 0;
  let n = 0;
  for (let y = y0; y < y0 + h; y++) {
    for (let x = x0; x < x0 + w; x++) {
      for (let c = 0; c < 3; c++) {
        sum += Math.abs((a[(y * W + x) * 3 + c] as number) - (b[(y * W + x) * 3 + c] as number));
        n++;
      }
    }
  }
  return sum / n;
}

let gl = false;
let frames: Uint8Array[] = [];

beforeAll(async () => {
  if (!exporterReady()) {
    return;
  }
  mkdirSync(work, { recursive: true });
  writePng(path.join(work, 'grey.png'), W, H, () => GREY);
  writePng(path.join(work, 'half.png'), 318, H, () => GREY);
  const plan = {
    version: 1, filmId: 'mini', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 100, duration: 4, fadeInFrames: 0, fadeOutFrames: 0, transitions: [], titles: [],
    clips: [
      { id: 'a', kind: 'photo', asset: path.join(work, 'grey.png'), assetWidth: W, assetHeight: H, startFrame: 0, frames: 50, fit: 'cover', kenBurns: null, miniMap: mini },
      {
        id: 'd', kind: 'photo', asset: path.join(work, 'half.png'), assetWidth: 318, assetHeight: H, startFrame: 50, frames: 50, fit: 'cover', kenBurns: null, miniMap: mini,
        pair: { asset: path.join(work, 'half.png'), assetWidth: 318, assetHeight: H, fit: 'cover', kenBurns: null, leftWidth: 319, rightWidth: 319, gutter: 2 },
      },
    ],
  };
  const out = await renderFrames(work, 'mini', plan, [0, 49, 75]);
  if (out) {
    frames = out.frames;
    gl = true;
  }
}, 300000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

describe('the corner mini-map', () => {
  const r = miniMapRect(W, H, 'br');

  it('renders (set MUNINN_PX_STRICT=1 to fail instead of skipping when it cannot)', () => {
    if (process.env.MUNINN_PX_STRICT === '1') {
      expect(gl).toBe(true);
    }
  });

  it('draws the card in its corner and leaves the rest of the picture alone', () => {
    if (!gl) {
      return;
    }
    const first = frames[0] as Uint8Array;
    expect(offGrey(first, r.x + 4, r.y + 4, r.w - 8, r.h - 8)).toBeGreaterThan(20);
    expect(offGrey(first, 0, 0, W, Math.floor(H / 2))).toBe(0);
    expect(offGrey(first, 0, 0, Math.floor(W / 2), H)).toBe(0);
  });

  it('casts its soft shadow below the card', () => {
    if (!gl) {
      return;
    }
    const first = frames[0] as Uint8Array;
    expect(offGrey(first, r.x + 10, r.y + r.h + 1, r.w - 20, 3)).toBeGreaterThan(3);
  });

  it('moves the marker along the track over the clip', () => {
    if (!gl) {
      return;
    }
    expect(diff(frames[0] as Uint8Array, frames[1] as Uint8Array, r.x, r.y, r.w, r.h)).toBeGreaterThan(2);
  });

  it('is drawn over a diptych too', () => {
    if (!gl) {
      return;
    }
    expect(offGrey(frames[2] as Uint8Array, r.x + 4, r.y + 4, r.w - 8, r.h - 8)).toBeGreaterThan(20);
  });
});
