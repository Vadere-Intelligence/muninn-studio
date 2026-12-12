// A credits roll taller than the frame through the real exporter (Electron + WebGL2): every line must cross the frame, from the first one coming in at the bottom
// to the last one leaving at the top (only the lines that fitted in one screen at the block's natural place used to be drawn). Skipped when no GL context can be created.
import { mkdirSync, rmSync } from 'node:fs';
import path from 'node:path';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { exporterReady, renderFrames, workDir, writePng } from './exporterFrames.js';

const work = workDir('credits-roll-pixels');
const W = 640;
const H = 360;
const TOTAL = 250;
const LINES = 60;

const credits = {
  id: 'roll',
  startFrame: 0,
  frames: TOTAL,
  item: {
    id: 'roll', text: Array.from({ length: LINES }, (_, i) => `Persona número ${i + 1}`).join('\n'), anchor: 'time', start: 0, duration: TOTAL / 25,
    font: 'Plus Jakarta Sans', weight: 600, italic: false, size: 0.05, color: '#ffffff', opacity: 1, uppercase: false, tracking: 0, lineHeight: 1.45, align: 'center',
    outline: 0, outlineColor: '#000000', shadow: 0, boxOpacity: 0, boxPadding: 0, boxRadius: 0, scrim: 0, x: 0.5, y: 0.5, maxWidth: 1,
    animation: { in: 'roll', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none', easing: 'linear' },
  },
};

/** Share of the rows of a band (fractions of the height) that have lit pixels. */
function rowsWithText(frame: Uint8Array, from: number, to: number): number {
  let rows = 0;
  let lit = 0;
  for (let y = Math.round(from * H); y < Math.round(to * H); y++) {
    rows++;
    for (let x = 0; x < W; x++) {
      if ((frame[y * W + x] as number) > 150) {
        lit++;
        break;
      }
    }
  }
  return lit / rows;
}

// 4 %, 8 %, 50 %, 92 % and 96 % of the roll
const SAMPLES = [10, 20, 125, 230, 240];
let gl = false;
let frames: Uint8Array[] = [];

beforeAll(async () => {
  if (!exporterReady()) {
    return;
  }
  mkdirSync(work, { recursive: true });
  writePng(path.join(work, 'black.png'), W, H, () => [0, 0, 0, 255]);
  const plan = {
    version: 1, filmId: 'roll', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: TOTAL, duration: TOTAL / 25, fadeInFrames: 0, fadeOutFrames: 0,
    clips: [{ id: 'b', kind: 'photo', asset: path.join(work, 'black.png'), assetWidth: W, assetHeight: H, startFrame: 0, frames: TOTAL, fit: 'cover', kenBurns: null }],
    transitions: [], titles: [], texts: [credits],
  };
  const out = await renderFrames(work, 'roll', plan, SAMPLES, 'gray');
  if (out) {
    frames = out.frames;
    gl = true;
  }
}, 300000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

describe('the credits roll', () => {
  it('renders (set MUNINN_PX_STRICT=1 to fail instead of skipping when it cannot)', () => {
    if (process.env.MUNINN_PX_STRICT === '1') {
      expect(gl).toBe(true);
    }
  });

  it('brings the first lines in at the bottom at the start', () => {
    if (!gl) {
      return;
    }
    const [early, later] = frames as [Uint8Array, Uint8Array];
    expect(rowsWithText(early, 0.8, 1)).toBeGreaterThan(0.3);
    expect(rowsWithText(early, 0, 0.5)).toBe(0);
    // and they move up
    expect(rowsWithText(later, 0.55, 0.8)).toBeGreaterThan(0.3);
  });

  it('fills the frame in the middle of the roll', () => {
    if (!gl) {
      return;
    }
    const middle = frames[2] as Uint8Array;
    for (const [from, to] of [[0, 0.25], [0.25, 0.5], [0.5, 0.75], [0.75, 1]] as [number, number][]) {
      expect(rowsWithText(middle, from, to), `${from}..${to}`).toBeGreaterThan(0.3);
    }
  });

  it('takes the last lines out at the top at the end', () => {
    if (!gl) {
      return;
    }
    const [, , , late, last] = frames as Uint8Array[];
    expect(rowsWithText(late as Uint8Array, 0.2, 0.45)).toBeGreaterThan(0.3);
    expect(rowsWithText(last as Uint8Array, 0, 0.2)).toBeGreaterThan(0.3);
    expect(rowsWithText(last as Uint8Array, 0.5, 1)).toBe(0);
  });
});
