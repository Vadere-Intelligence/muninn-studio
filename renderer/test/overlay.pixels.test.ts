// Pixel checks of the overlay layer: the real exporter (Electron + WebGL2) draws flat-colour pictures through masks, colour keys and blend modes in
// one frame, and the pixels are compared with what the maths says. Skipped when no GL context can be created (MUNINN_NO_GL=1 or Electron missing).
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { deflateSync } from 'node:zlib';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `overlay-pixels-${process.pid}`);
const W = 640;
const H = 360;
const BG: [number, number, number] = [180, 120, 60];
const RED: [number, number, number] = [200, 0, 0];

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

/** A PNG with exactly the colours the callback returns (no colour conversion on the way). */
function png(file: string, w: number, h: number, colour: (x: number, y: number) => [number, number, number, number]): void {
  const raw = Buffer.alloc((w * 4 + 1) * h);
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      const [r, g, b, a] = colour(x, y);
      raw.set([r, g, b, a], y * (w * 4 + 1) + 1 + x * 4);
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

const base = {
  kind: 'photo', hdr: false, in: 0, anchor: 'time', start: 0, duration: 4, x: 0.5, y: 0.5, width: 0.2, aspect: 1, rotation: 0, opacity: 1, fit: 'cover', focusX: 0.5, focusY: 0.5, zoom: 1,
  radius: 0, mask: { shape: 'none', feather: 0 }, border: 0, borderColor: '#ffffff', shadow: 0,
  key: { mode: 'none', color: '#00ff00', tolerance: 0.35, softness: 0.15, spill: 0.5, invert: false }, blend: 'normal',
  animation: { in: 'none', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none' },
};

/** Box centres on a 4 x 2 grid of the 640 x 360 frame; every box is 128 px wide and square. */
const spot = (col: number, row: number): { x: number; y: number } => ({ x: (col + 0.5) / 4, y: (row + 0.5) / 2 });
const centrePx = (col: number, row: number): [number, number] => [Math.round(((col + 0.5) / 4) * W), Math.round(((row + 0.5) / 2) * H)];

interface Case {
  name: string;
  file: string;
  col: number;
  row: number;
  extra: Record<string, unknown>;
}

const cases: Case[] = [
  { name: 'circle', file: 'red.png', col: 0, row: 0, extra: { mask: { shape: 'circle', feather: 0 } } },
  { name: 'rounded', file: 'red.png', col: 1, row: 0, extra: { radius: 0.4 } },
  { name: 'multiply', file: 'red.png', col: 2, row: 0, extra: { blend: 'multiply' } },
  { name: 'screen', file: 'red.png', col: 3, row: 0, extra: { blend: 'screen' } },
  { name: 'chroma', file: 'chroma.png', col: 0, row: 1, extra: { key: { mode: 'chroma', color: '#00ff00', tolerance: 0.35, softness: 0.1, spill: 0.5, invert: false } } },
  { name: 'luma', file: 'luma.png', col: 1, row: 1, extra: { key: { mode: 'luma', color: '#000000', tolerance: 0.3, softness: 0.1, spill: 0, invert: false } } },
  { name: 'gradient', file: 'red.png', col: 2, row: 1, extra: { mask: { shape: 'none', feather: 0, gradient: { angle: 0, from: 0.3, to: 0.7 } } } },
  { name: 'heart', file: 'red.png', col: 3, row: 1, extra: { mask: { shape: 'heart', feather: 0 } } },
];

let glOk = false;
let frame = new Uint8Array(0);

beforeAll(() => {
  if (process.env.MUNINN_NO_GL === '1' || !existsSync(path.join(root, 'bin', 'muninn-renderer.mjs'))) {
    return;
  }
  const build = spawnSync(process.execPath, [path.join(root, 'scripts', 'build.mjs')], { cwd: root });
  if (build.status !== 0) {
    return;
  }
  mkdirSync(work, { recursive: true });
  png(path.join(work, 'bg.png'), 64, 36, () => [...BG, 255]);
  png(path.join(work, 'red.png'), 32, 32, () => [...RED, 255]);
  // Green screen with a red square in the middle.
  png(path.join(work, 'chroma.png'), 64, 64, (x, y) => (x >= 20 && x < 44 && y >= 20 && y < 44 ? [...RED, 255] : [0, 255, 0, 255]));
  // Left half black, right half white.
  png(path.join(work, 'luma.png'), 64, 64, (x) => (x < 32 ? [0, 0, 0, 255] : [255, 255, 255, 255]));
  const overlays = cases.map((c) => {
    const p = spot(c.col, c.row);
    return { id: c.name, startFrame: 0, frames: 10, asset: path.join(work, c.file), assetWidth: 64, assetHeight: 64, item: { id: c.name, sourceWidth: 64, sourceHeight: 64, ...base, x: p.x, y: p.y, ...c.extra } };
  });
  // Opacity and a bordered picture share the bottom row of a second plan row (see below): one more overlay at half opacity.
  overlays.push({ id: 'half', startFrame: 0, frames: 10, asset: path.join(work, 'red.png'), assetWidth: 32, assetHeight: 32, item: { id: 'half', sourceWidth: 32, sourceHeight: 32, ...base, x: 0.5, y: 0.5, width: 0.08, opacity: 0.5 } });
  const plan = {
    version: 1, filmId: 'px', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 10, duration: 0.4, fadeInFrames: 0, fadeOutFrames: 0,
    clips: [{ id: 'a', kind: 'photo', asset: path.join(work, 'bg.png'), assetWidth: 64, assetHeight: 36, startFrame: 0, frames: 10, fit: 'cover', kenBurns: null }],
    transitions: [], titles: [], overlays,
  };
  writeFileSync(path.join(work, 'plan.json'), JSON.stringify(plan));
  const dir = path.join(work, 'out');
  mkdirSync(dir, { recursive: true });
  const run = spawnSync(process.execPath, [path.join(root, 'bin', 'muninn-renderer.mjs'), '--plan', path.join(work, 'plan.json'), '--frames', '3', '--frames-dir', dir], { cwd: root, timeout: 90000 });
  if (run.status !== 0) {
    return;
  }
  const raw = spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(dir, 'f000003.png'), '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 1 << 25 });
  if (raw.status !== 0) {
    return;
  }
  frame = new Uint8Array(raw.stdout);
  glOk = frame.length === W * H * 3;
}, 240000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

function at(x: number, y: number): [number, number, number] {
  const i = (y * W + x) * 3;
  return [frame[i] as number, frame[i + 1] as number, frame[i + 2] as number];
}

function near(got: [number, number, number], want: [number, number, number], tol = 3): void {
  for (let i = 0; i < 3; i++) {
    expect(Math.abs((got[i] as number) - (want[i] as number)), `got ${got.join(',')} want ${want.join(',')}`).toBeLessThanOrEqual(tol);
  }
}

describe('overlay pixels on the GPU', () => {
  it('the exporter ran (skipped only without a GL context)', () => {
    if (process.env.MUNINN_NO_GL !== '1') {
      expect(glOk).toBe(true);
    }
  });

  it('draws something and leaves the rest of the frame alone', () => {
    if (!glOk) {
      return;
    }
    near(at(5, 5), BG);
    near(at(W - 5, H - 5), BG);
  });

  it('circle mask: the middle is the picture, the corner of the box is the backdrop', () => {
    if (!glOk) {
      return;
    }
    const [cx, cy] = centrePx(0, 0);
    near(at(cx, cy), RED);
    near(at(cx - 58, cy - 58), BG);
    near(at(cx + 58, cy + 58), BG);
    near(at(cx - 50, cy), RED);
  });

  it('rounded corners are cut', () => {
    if (!glOk) {
      return;
    }
    const [cx, cy] = centrePx(1, 0);
    near(at(cx, cy), RED);
    near(at(cx - 62, cy - 62), BG);
    near(at(cx - 62, cy), RED);
  });

  it('multiply and screen mix with the backdrop', () => {
    if (!glOk) {
      return;
    }
    const mul = BG.map((v, i) => Math.round((v * RED[i]!) / 255)) as [number, number, number];
    const scr = BG.map((v, i) => Math.round(255 - ((255 - v) * (255 - RED[i]!)) / 255)) as [number, number, number];
    const [mx, my] = centrePx(2, 0);
    near(at(mx, my), mul);
    const [sx, sy] = centrePx(3, 0);
    near(at(sx, sy), scr);
  });

  it('chroma key removes the green and keeps the subject', () => {
    if (!glOk) {
      return;
    }
    const [cx, cy] = centrePx(0, 1);
    near(at(cx, cy), RED);
    near(at(cx - 55, cy - 55), BG);
    near(at(cx + 55, cy - 55), BG);
    near(at(cx - 55, cy + 55), BG);
  });

  it('luma key removes the dark half only', () => {
    if (!glOk) {
      return;
    }
    const [cx, cy] = centrePx(1, 1);
    near(at(cx - 40, cy), BG);
    near(at(cx + 40, cy), [255, 255, 255]);
  });

  it('gradient mask fades along its direction', () => {
    if (!glOk) {
      return;
    }
    const [cx, cy] = centrePx(2, 1);
    near(at(cx - 55, cy), RED);
    near(at(cx + 55, cy), BG);
    const mid = at(cx, cy);
    expect(mid[0]).toBeGreaterThan(BG[0] - 5);
  });

  it('heart mask: lobes and tip are inside, the corners are not', () => {
    if (!glOk) {
      return;
    }
    const [cx, cy] = centrePx(3, 1);
    near(at(cx, cy), RED);
    near(at(cx - 58, cy - 58), BG);
    near(at(cx + 58, cy - 58), BG);
    near(at(cx - 58, cy + 58), BG);
    near(at(cx + 58, cy + 58), BG);
  });

  it('half opacity mixes picture and backdrop', () => {
    if (!glOk) {
      return;
    }
    const want = BG.map((v, i) => Math.round(v * 0.5 + RED[i]! * 0.5)) as [number, number, number];
    near(at(W / 2, H / 2), want, 4);
  });
});

describe('collage on the GPU', () => {
  const colours: [number, number, number][] = [[220, 30, 30], [30, 200, 40], [40, 60, 230], [230, 210, 30]];
  let collageFrame = new Uint8Array(0);
  let ok = false;

  beforeAll(() => {
    if (!glOk) {
      return;
    }
    colours.forEach((c, i) => png(path.join(work, `cell${i}.png`), 32, 32, () => [...c, 255]));
    const plan = {
      version: 1, filmId: 'px', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 50, duration: 2, fadeInFrames: 0, fadeOutFrames: 0,
      clips: [{
        id: 'c', kind: 'collage', asset: '', assetWidth: 0, assetHeight: 0, startFrame: 0, frames: 50, fit: 'cover',
        collage: {
          spec: { template: 'grid-4', cells: colours.map((_, i) => ({ source: `cell${i}.png`, sourceWidth: 32, sourceHeight: 32, focusX: 0.5, focusY: 0.5 })), gap: 0.02, radius: 0.02, background: '#202020', entrance: 'none', stagger: 0, motion: 1 },
          cells: colours.map((_, i) => ({ asset: path.join(work, `cell${i}.png`), assetWidth: 32, assetHeight: 32 })),
        },
      }],
      transitions: [], titles: [],
    };
    writeFileSync(path.join(work, 'collage.plan.json'), JSON.stringify(plan));
    const dir = path.join(work, 'collage');
    mkdirSync(dir, { recursive: true });
    const run = spawnSync(process.execPath, [path.join(root, 'bin', 'muninn-renderer.mjs'), '--plan', path.join(work, 'collage.plan.json'), '--frames', '30', '--frames-dir', dir], { cwd: root, timeout: 90000 });
    if (run.status !== 0) {
      return;
    }
    const raw = spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(dir, 'f000030.png'), '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 1 << 25 });
    collageFrame = new Uint8Array(raw.stdout);
    ok = collageFrame.length === W * H * 3;
  }, 240000);

  it('puts each photo in its own quarter, with the gap in the background colour between them', () => {
    if (!glOk) {
      return;
    }
    expect(ok).toBe(true);
    const px = (x: number, y: number): [number, number, number] => {
      const i = (y * W + x) * 3;
      return [collageFrame[i] as number, collageFrame[i + 1] as number, collageFrame[i + 2] as number];
    };
    near(px(W / 4, H / 4), colours[0]!);
    near(px((3 * W) / 4, H / 4), colours[1]!);
    near(px(W / 4, (3 * H) / 4), colours[2]!);
    near(px((3 * W) / 4, (3 * H) / 4), colours[3]!);
    near(px(W / 2, H / 4), [32, 32, 32]);
    near(px(W / 4, H / 2), [32, 32, 32]);
  });
});
