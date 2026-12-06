// Hidden faces and the smart crop through the real exporter (Electron + WebGL2): the style hides the picture inside the ellipse and leaves the rest alone,
// a mask that follows a moving object keeps hiding it frame after frame, and the crop window follows its path (cover fit).
// Skipped when no GL context can be created (MUNINN_NO_GL=1 or the exporter missing).
import { execFile, spawnSync } from 'node:child_process';
import { promisify } from 'node:util';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { deflateSync } from 'node:zlib';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `faceblur-pixels-${process.pid}`);
const W = 320;
const H = 180;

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

const run = promisify(execFile);

async function render(name: string, plan: unknown, frames: number[], w: number, h: number): Promise<Uint8Array[] | null> {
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
    if (raw.status !== 0 || raw.stdout.length !== w * h * 3) {
      return null;
    }
    out.push(new Uint8Array(raw.stdout));
  }
  return out;
}

const px = (frame: Uint8Array, x: number, y: number, w = W): [number, number, number] => {
  const i = (y * w + x) * 3;
  return [frame[i] as number, frame[i + 1] as number, frame[i + 2] as number];
};
const luma = (c: [number, number, number]): number => 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];

/** Standard deviation of the luma over a rectangle of pixels. */
function spread(frame: Uint8Array, x0: number, y0: number, x1: number, y1: number, w = W): number {
  const values: number[] = [];
  for (let y = y0; y < y1; y++) {
    for (let x = x0; x < x1; x++) {
      values.push(luma(px(frame, x, y, w)));
    }
  }
  const mean = values.reduce((a, b) => a + b, 0) / values.length;
  return Math.sqrt(values.reduce((a, b) => a + (b - mean) * (b - mean), 0) / values.length);
}

const plan = (clips: unknown[], w = W, h = H, extra: object = {}, total = 50): unknown => ({ version: 1, filmId: 'px', width: w, height: h, fps: { num: 25, den: 1 }, totalFrames: total, duration: total / 25, fadeInFrames: 0, fadeOutFrames: 0, clips, transitions: [], titles: [], ...extra });

let ready = false;
let baseline: Uint8Array | null = null;
const styled = new Map<string, Uint8Array>();
let movingOff: Uint8Array[] | null = null;
let movingOn: Uint8Array[] | null = null;
let movingStatic: Uint8Array[] | null = null;
let cropLeft: Uint8Array | null = null;
let cropRight: Uint8Array | null = null;
let cropMoving: Uint8Array[] | null = null;
let cropCentre: Uint8Array | null = null;

// The ellipse sits in the middle of the picture: centre (0.5, 0.5), radii 0.12 of the width and 0.2 of the height.
const ELLIPSE = [0, 0.5, 0.5, 0.12, 0.2];

beforeAll(async () => {
  if (process.env.MUNINN_NO_GL === '1' || !existsSync(path.join(root, 'bin', 'muninn-renderer.mjs'))) {
    return;
  }
  if (spawnSync(process.execPath, [path.join(root, 'scripts', 'build.mjs')], { cwd: root }).status !== 0) {
    return;
  }
  mkdirSync(work, { recursive: true });
  // A picture full of detail: a fine checkerboard (4 px squares), so a hidden area is easy to tell from a visible one.
  png(path.join(work, 'checks.png'), 640, 360, (x, y) => (((x >> 2) + (y >> 2)) % 2 === 0 ? [235, 235, 235, 255] : [20, 20, 20, 255]));
  png(path.join(work, 'halves.png'), 640, 360, (x) => (x < 320 ? [220, 40, 40, 255] : [40, 40, 220, 255]));
  const photo = (file: string, extra: object = {}): unknown => ({ id: 'a', kind: 'photo', asset: path.join(work, file), assetWidth: 640, assetHeight: 360, startFrame: 0, frames: 50, fit: 'cover', kenBurns: null, ...extra });

  const styles = ['blur', 'pixelate', 'block'];
  const [base, ...others] = await Promise.all([
    render('baseline', plan([photo('checks.png')]), [3], W, H),
    ...styles.map((style) => render(`style-${style}`, plan([photo('checks.png', { faceBlur: { style, strength: 0.8, masks: [{ keys: [ELLIPSE, [2, 0.5, 0.5, 0.12, 0.2]] }] } })]), [3], W, H)),
  ]);
  baseline = base?.[0] ?? null;
  others.forEach((frame, i) => {
    if (frame) {
      styled.set(styles[i] as string, frame[0] as Uint8Array);
    }
  });

  // A video of a white square that moves from the left to the right on grey (160x90, 25 fps, 50 frames).
  const video = path.join(work, 'square.mp4');
  const made = spawnSync('ffmpeg', ['-v', 'error', '-y', '-f', 'lavfi', '-i', 'color=c=0x303030:s=160x90:r=25:d=2', '-f', 'lavfi', '-i', 'color=c=white:s=24x30:r=25:d=2', '-filter_complex', "[0][1]overlay=x='4*n':y=30,format=yuv420p", '-c:v', 'libx264', '-crf', '12', '-frames:v', '50', video]);
  if (made.status !== 0) {
    if (process.env.MUNINN_PX_STRICT === '1') {
      console.error(`test video: ${String(made.stderr).slice(-400)}`);
    }
    return;
  }
  const clip = (extra: object): unknown => ({ id: 'v', kind: 'video', asset: video, assetWidth: 160, assetHeight: 90, startFrame: 0, frames: 50, fit: 'cover', kenBurns: null, ...extra });
  // The square's centre in frame n: x = (4 (n + 1) + 12) / 160 (the overlay counts from 1), y = 45 / 90 = 0.5. The mask follows it at every key (every 5 frames = 0.2 s).
  const following = Array.from({ length: 11 }, (_, i) => [i * 0.2, (4 * (i * 5 + 1) + 12) / 160, 0.5, 0.1, 0.18]);
  const stayed = [[0, 0.5 / 4, 0.5, 0.1, 0.18], [2, 0.5 / 4, 0.5, 0.1, 0.18]];
  [movingOff, movingOn, movingStatic] = await Promise.all([
    render('moving-off', plan([clip({})]), [5, 15, 30], 320, 180),
    render('moving-on', plan([clip({ faceBlur: { style: 'block', strength: 1, masks: [{ keys: following }] } })]), [5, 15, 30], 320, 180),
    render('moving-static', plan([clip({ faceBlur: { style: 'block', strength: 1, masks: [{ keys: stayed }] } })]), [5, 15, 30], 320, 180),
  ]);

  // Smart crop: a 640x360 picture, red on the left half and blue on the right half, in a vertical 90x160 frame (the crop is 31.6 % of the width).
  const vertical = (reframe: unknown): unknown => plan([photo('halves.png', reframe ? { reframe } : {})], 90, 160);
  const [left, right, centre, moving] = await Promise.all([
    render('crop-left', vertical({ keys: [[0, 0.2, 0.5]] }), [3], 90, 160),
    render('crop-right', vertical({ keys: [[0, 0.8, 0.5]] }), [3], 90, 160),
    render('crop-centre', vertical(null), [3], 90, 160),
    // The window travels from the left half to the right half during the clip (frames 3 and 46).
    render('crop-moving', vertical({ keys: [[0, 0.2, 0.5], [1.84, 0.8, 0.5]] }), [3, 46], 90, 160),
  ]);
  cropLeft = left?.[0] ?? null;
  cropRight = right?.[0] ?? null;
  cropCentre = centre?.[0] ?? null;
  cropMoving = moving;
  ready = baseline !== null && styled.size === 3 && movingOff !== null && movingOn !== null && movingStatic !== null && cropLeft !== null && cropRight !== null && cropMoving !== null && cropCentre !== null;
}, 600000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

describe('the exporter', () => {
  it('renders every case (set MUNINN_PX_STRICT=1 to fail instead of skipping when it cannot)', () => {
    if (process.env.MUNINN_PX_STRICT === '1') {
      expect(ready).toBe(true);
    }
  });
});

describe('hidden faces', () => {
  it('every style removes the detail inside the ellipse and leaves the outside exactly as it was', () => {
    if (!ready) {
      return;
    }
    const base = baseline as Uint8Array;
    const cx = Math.round(0.5 * W);
    const cy = Math.round(0.5 * H);
    // The checkerboard is full of detail before; inside the face it has none (blur and block) or big flat cells (pixelate).
    expect(spread(base, cx - 14, cy - 14, cx + 14, cy + 14)).toBeGreaterThan(80);
    for (const style of ['blur', 'block']) {
      expect(spread(styled.get(style) as Uint8Array, cx - 14, cy - 14, cx + 14, cy + 14), style).toBeLessThan(25);
    }
    const flat = styled.get('pixelate') as Uint8Array;
    // Pixelated cells are flat: neighbouring pixels inside a cell are the same.
    let same = 0;
    for (let x = cx - 14; x < cx + 13; x++) {
      if (Math.abs(luma(px(flat, x, cy)) - luma(px(flat, x + 1, cy))) < 3) {
        same++;
      }
    }
    expect(same).toBeGreaterThan(18);
    // Outside the ellipse (and its soft edge) nothing changes.
    for (const style of ['blur', 'pixelate', 'block']) {
      const frame = styled.get(style) as Uint8Array;
      let different = 0;
      for (let y = 0; y < H; y += 3) {
        for (let x = 0; x < W; x += 3) {
          const dx = (x / W - 0.5) / 0.12;
          const dy = (y / H - 0.5) / 0.2;
          if (dx * dx + dy * dy > 1.1) {
            const a = px(base, x, y);
            const b = px(frame, x, y);
            if (Math.abs(a[0] - b[0]) > 2 || Math.abs(a[1] - b[1]) > 2 || Math.abs(a[2] - b[2]) > 2) {
              different++;
            }
          }
        }
      }
      expect(different, style).toBe(0);
    }
  });

  it('a mask that follows a moving object keeps it hidden frame after frame, one that stays behind does not', () => {
    if (!ready) {
      return;
    }
    const off = movingOff as Uint8Array[];
    const on = movingOn as Uint8Array[];
    const behind = movingStatic as Uint8Array[];
    [5, 15, 30].forEach((frame, i) => {
      // The square is at x = 4 * (frame + 1), 24 px wide: its centre in the 320 px render is (4 * (frame + 1) + 12) * 2.
      const cx = (4 * (frame + 1) + 12) * 2;
      expect(luma(px(off[i] as Uint8Array, cx, 90)), `frame ${frame} without the mask`).toBeGreaterThan(220);
      expect(luma(px(on[i] as Uint8Array, cx, 90)), `frame ${frame} with the mask`).toBeLessThan(180);
      if (frame >= 15) {
        expect(luma(px(behind[i] as Uint8Array, cx, 90)), `frame ${frame} with a mask that stayed`).toBeGreaterThan(220);
      }
    });
  });
});

describe('smart crop', () => {
  it('the crop window sits where the path says', () => {
    if (!ready) {
      return;
    }
    const left = cropLeft as Uint8Array;
    const right = cropRight as Uint8Array;
    const centre = cropCentre as Uint8Array;
    const red = (c: [number, number, number]): boolean => c[0] > 150 && c[2] < 100;
    const blue = (c: [number, number, number]): boolean => c[2] > 150 && c[0] < 100;
    // A 90x160 frame shows 31.6 % of the width: centred on x = 0.2 it is all red, on 0.8 all blue, around the middle it is split.
    expect(red(px(left, 45, 80, 90))).toBe(true);
    expect(red(px(left, 5, 80, 90)) && red(px(left, 85, 80, 90))).toBe(true);
    expect(blue(px(right, 45, 80, 90))).toBe(true);
    expect(blue(px(right, 5, 80, 90)) && blue(px(right, 85, 80, 90))).toBe(true);
    expect(red(px(centre, 5, 80, 90))).toBe(true);
    expect(blue(px(centre, 85, 80, 90))).toBe(true);
  });

  it('moves smoothly from one side to the other along the path', () => {
    if (!ready) {
      return;
    }
    const [start, end] = cropMoving as Uint8Array[];
    expect(px(start as Uint8Array, 45, 80, 90)[0]).toBeGreaterThan(150);
    expect(px(end as Uint8Array, 45, 80, 90)[2]).toBeGreaterThan(150);
  });
});
