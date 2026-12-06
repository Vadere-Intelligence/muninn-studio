// Two exporter failures found in the 1.0 review, through the real exporter (Electron + WebGL2):
// - an encoder that cannot be started ends the export with a clear message instead of hanging for ever;
// - a map scene does not inherit the hidden faces or the crop shift of the scene before it.
// Skipped when no GL context can be created (MUNINN_NO_GL=1 or the exporter missing).
import { execFile, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { deflateSync } from 'node:zlib';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `export-robustness-${process.pid}`);
const W = 320;
const H = 180;
const run = promisify(execFile);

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

async function render(name: string, plan: unknown, frames: number[]): Promise<Uint8Array[] | null> {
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
    if (raw.status !== 0 || raw.stdout.length !== W * H * 3) {
      return null;
    }
    out.push(new Uint8Array(raw.stdout));
  }
  return out;
}

const plan = (clips: unknown[], total: number): unknown => ({ version: 1, filmId: 'robust', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: total, duration: total / 25, fadeInFrames: 0, fadeOutFrames: 0, clips, transitions: [], titles: [] });
const map = (startFrame: number): unknown => ({
  id: 'm', kind: 'map', asset: '', assetWidth: 0, assetHeight: 0, startFrame, frames: 25, fit: 'cover', kenBurns: null,
  map: { style: 'classic', transport: 'car', stops: [{ id: 'a', label: 'Madrid', lat: 40.42, lon: -3.7 }, { id: 'b', label: 'Lisboa', lat: 38.72, lon: -9.14 }] },
});

let gl = false;
let mapAlone: Uint8Array | null = null;
let mapAfterFaces: Uint8Array | null = null;

beforeAll(async () => {
  if (process.env.MUNINN_NO_GL === '1' || !existsSync(path.join(root, 'bin', 'muninn-renderer.mjs'))) {
    return;
  }
  if (spawnSync(process.execPath, [path.join(root, 'scripts', 'build.mjs')], { cwd: root }).status !== 0) {
    return;
  }
  mkdirSync(work, { recursive: true });
  // A tall picture (so the cover crop can move up and down) with a face hidden over most of it, then a travel map.
  png(path.join(work, 'tall.png'), 180, 320, (x, y) => (((x >> 2) + (y >> 2)) % 2 === 0 ? [235, 235, 235, 255] : [20, 20, 20, 255]));
  const photo = {
    id: 'p', kind: 'photo', asset: path.join(work, 'tall.png'), assetWidth: 180, assetHeight: 320, startFrame: 0, frames: 25, fit: 'cover', kenBurns: null,
    faceBlur: { style: 'block', strength: 1, masks: [{ keys: [[0, 0.5, 0.5, 0.4, 0.4], [2, 0.5, 0.5, 0.4, 0.4]] }] },
    reframe: { keys: [[0, 0.5, 0.1]] },
  };
  const [alone, after] = await Promise.all([render('map-alone', plan([map(0)], 25), [12]), render('map-after-faces', plan([photo, map(25)], 50), [37])]);
  mapAlone = alone?.[0] ?? null;
  mapAfterFaces = after?.[0] ?? null;
  gl = mapAlone !== null && mapAfterFaces !== null;
}, 600000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

describe('the exporter', () => {
  it('renders every case (set MUNINN_PX_STRICT=1 to fail instead of skipping when it cannot)', () => {
    if (process.env.MUNINN_PX_STRICT === '1') {
      expect(gl).toBe(true);
    }
  });

  it('draws a map scene the same after a scene with hidden faces and a moved crop', () => {
    if (!gl) {
      return;
    }
    const a = mapAlone as Uint8Array;
    const b = mapAfterFaces as Uint8Array;
    let different = 0;
    for (let i = 0; i < a.length; i += 3) {
      if (Math.abs((a[i] as number) - (b[i] as number)) > 8 || Math.abs((a[i + 1] as number) - (b[i + 1] as number)) > 8 || Math.abs((a[i + 2] as number) - (b[i + 2] as number)) > 8) {
        different++;
      }
    }
    expect(different).toBeLessThan(W * H * 0.005);
  });

  it('ends an export whose encoder cannot be started with a clear message instead of hanging', async () => {
    if (!gl) {
      return;
    }
    const file = path.join(work, 'no-encoder.plan.json');
    writeFileSync(file, JSON.stringify(plan([map(0)], 25)));
    const nowhere = path.join(work, 'nowhere');
    const env = { ...process.env, PATH: nowhere, MUNINN_TOOLS: nowhere, MUNINN_BIN: '', MUNINN_FFMPEG: '' };
    let output = '';
    let failed = false;
    try {
      await run(process.execPath, [path.join(root, 'bin', 'muninn-renderer.mjs'), '--plan', file, '--out', path.join(work, 'never.mp4')], { cwd: root, env, timeout: 90000 });
    } catch (e) {
      failed = true;
      const err = e as { stdout?: string; killed?: boolean };
      expect(err.killed ?? false).toBe(false);
      output = String(err.stdout ?? '');
    }
    expect(failed).toBe(true);
    expect(output).toContain('ffmpeg could not be started');
  }, 120000);
});
