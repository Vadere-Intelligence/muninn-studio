// GPU memory of the frame-sized text textures through the real exporter (Electron + WebGL2): a chapter card or an opening slide keeps its texture only while it is
// on screen (they used to stay for the whole export: about 11 MB per card at 1080p). Skipped when no GL context can be created.
import { mkdirSync, rmSync } from 'node:fs';
import path from 'node:path';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { exporterReady, renderFrames, workDir, writePng } from './exporterFrames.js';

const work = workDir('texture-release-pixels');
const W = 320;
const H = 180;
const FRAMES = [10, 35, 55, 75, 95, 115];

let gl = false;
let sizes: Record<number, Record<string, number>> = {};
let frames: Uint8Array[] = [];

beforeAll(async () => {
  if (!exporterReady()) {
    return;
  }
  mkdirSync(work, { recursive: true });
  writePng(path.join(work, 'grey.png'), W, H, () => [60, 60, 60, 255]);
  const photo = (id: string, startFrame: number, frames: number, extra: Record<string, unknown> = {}): unknown => ({
    id, kind: 'photo', asset: path.join(work, 'grey.png'), assetWidth: W, assetHeight: H, startFrame, frames, fit: 'cover', kenBurns: null, ...extra,
  });
  const plan = {
    version: 1, filmId: 'release', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 120, duration: 4.8, fadeInFrames: 0, fadeOutFrames: 0, transitions: [],
    clips: [
      photo('i1', 0, 25, { intro: { place: 'Oviedo', date: '2026' } }),
      photo('i2', 25, 25, { intro: { place: 'Gijón', date: '2027', style: 'serif' } }),
      photo('p', 50, 70),
    ],
    titles: [
      { text: 'Capítulo uno', startFrame: 50, frames: 20, fadeFrames: 2 },
      { text: 'Capítulo dos', startFrame: 70, frames: 20, fadeFrames: 2 },
      { text: 'Capítulo tres', startFrame: 90, frames: 20, fadeFrames: 2 },
    ],
  };
  const out = await renderFrames(work, 'release', plan, FRAMES, 'gray');
  if (!out) {
    return;
  }
  frames = out.frames;
  for (const line of out.log.split('\n')) {
    const m = /^TEXTURES (\d+) (\{.*\})$/.exec(line.trim());
    if (m) {
      sizes[Number(m[1])] = JSON.parse(m[2] as string) as Record<string, number>;
    }
  }
  gl = Object.keys(sizes).length === FRAMES.length;
}, 300000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
  sizes = {};
});

/** Lit pixels in the band of the chapter card (lower part of the frame). */
function titleInk(frame: Uint8Array): number {
  let n = 0;
  for (let y = Math.round(H * 0.7); y < H; y++) {
    for (let x = 0; x < W; x++) {
      if ((frame[y * W + x] as number) > 180) {
        n++;
      }
    }
  }
  return n;
}

describe('text textures', () => {
  it('renders (set MUNINN_PX_STRICT=1 to fail instead of skipping when it cannot)', () => {
    if (process.env.MUNINN_PX_STRICT === '1') {
      expect(gl).toBe(true);
    }
  });

  it('keeps only the opening slide on screen', () => {
    if (!gl) {
      return;
    }
    expect(sizes[10]?.intros).toBe(1);
    expect(sizes[35]?.intros).toBe(1);
    expect(sizes[55]?.intros).toBe(0);
  });

  it('keeps only the chapter card on screen, and none after the last one', () => {
    if (!gl) {
      return;
    }
    for (const f of [55, 75, 95]) {
      expect(sizes[f]?.titles, String(f)).toBe(1);
    }
    expect(sizes[115]?.titles).toBe(0);
  });

  it('still draws every chapter card', () => {
    if (!gl) {
      return;
    }
    for (const i of [2, 3, 4]) {
      expect(titleInk(frames[i] as Uint8Array), String(FRAMES[i])).toBeGreaterThan(100);
    }
    expect(titleInk(frames[5] as Uint8Array)).toBe(0);
  });
});
