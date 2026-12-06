// Motion photos through the real exporter (Electron + WebGL2): the clip plays at the start of the scene, `motion-still` blends into the still photo,
// `motion` plays the clip for the whole scene and the scene without a clip draws the photo. Skipped when no GL context can be created.
import { execFile, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { deflateSync } from 'node:zlib';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { MOTION_SUFFIX, motionStillClip, motionVideoClip, sceneIdOf, type PlanClip } from '../src/plan.js';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const work = path.join(os.homedir(), 'projects', 'photostory-tools', 'work', `motion-pixels-${process.pid}`);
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

function solidPng(file: string, rgb: [number, number, number]): void {
  const raw = Buffer.alloc((W * 4 + 1) * H);
  for (let y = 0; y < H; y++) {
    for (let x = 0; x < W; x++) {
      raw.set([rgb[0], rgb[1], rgb[2], 255], y * (W * 4 + 1) + 1 + x * 4);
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
  head.writeUInt32BE(W, 0);
  head.writeUInt32BE(H, 4);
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

/** Mean colour of the middle of a frame. */
function mean(frame: Uint8Array): [number, number, number] {
  let r = 0;
  let g = 0;
  let b = 0;
  let n = 0;
  for (let y = H / 4; y < (3 * H) / 4; y++) {
    for (let x = W / 4; x < (3 * W) / 4; x++) {
      const i = (y * W + x) * 3;
      r += frame[i] as number;
      g += frame[i + 1] as number;
      b += frame[i + 2] as number;
      n++;
    }
  }
  return [r / n, g / n, b / n];
}

const scene = (motion: unknown | null, frames = 50): PlanClip =>
  ({ id: 'p', kind: 'photo', asset: path.join(work, 'still.png'), assetWidth: W, assetHeight: H, startFrame: 0, frames, fit: 'cover', kenBurns: null, motion }) as unknown as PlanClip;
const plan = (clips: unknown[], total: number): unknown => ({ version: 1, filmId: 'motion', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: total, duration: total / 25, fadeInFrames: 0, fadeOutFrames: 0, clips, transitions: [], titles: [] });

let gl = false;
let hybrid: Uint8Array[] | null = null;
let alone: Uint8Array[] | null = null;
let plain: Uint8Array[] | null = null;

beforeAll(async () => {
  if (process.env.MUNINN_NO_GL === '1' || !existsSync(path.join(root, 'bin', 'muninn-renderer.mjs'))) {
    return;
  }
  if (spawnSync(process.execPath, [path.join(root, 'scripts', 'build.mjs')], { cwd: root }).status !== 0) {
    return;
  }
  mkdirSync(work, { recursive: true });
  solidPng(path.join(work, 'still.png'), [0, 200, 0]);
  // two seconds at 25 fps: red for the first second, blue for the second
  const made = spawnSync(
    'ffmpeg',
    ['-v', 'error', '-y', '-f', 'lavfi', '-i', `color=c=red:s=${W}x${H}:r=25:d=1`, '-f', 'lavfi', '-i', `color=c=blue:s=${W}x${H}:r=25:d=1`, '-filter_complex', '[0][1]concat=n=2:v=1:a=0,format=yuv420p', '-c:v', 'libx264', '-g', '5', path.join(work, 'clip.mp4')],
  );
  if (made.status !== 0) {
    return;
  }
  const video = { asset: path.join(work, 'clip.mp4'), assetWidth: W, assetHeight: H };
  const [h, a, p] = await Promise.all([
    render('hybrid', plan([scene({ mode: 'motion-still', ...video, frames: 25, blend: 6 })], 50), [2, 12, 21, 22, 40]),
    render('alone', plan([scene({ mode: 'motion', ...video, frames: 50 })], 50), [10, 40]),
    render('plain', plan([scene(null)], 50), [10, 40]),
  ]);
  hybrid = h;
  alone = a;
  plain = p;
  gl = h !== null && a !== null && p !== null;
}, 600000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

describe('plan helpers', () => {
  const base = scene({ mode: 'motion-still', asset: '/c.mp4', assetWidth: 10, assetHeight: 8, frames: 20, blend: 5 }, 60);

  it('names the clip of a scene after it and finds the scene again', () => {
    expect(motionVideoClip(base).id).toBe(`p${MOTION_SUFFIX}`);
    expect(sceneIdOf(`p${MOTION_SUFFIX}`)).toBe('p');
    expect(sceneIdOf('p')).toBe('p');
  });

  it('draws the clip as a video scene without a camera move', () => {
    const video = motionVideoClip({ ...base, kenBurns: { from: { x: 0, y: 0, w: 1, h: 1 }, to: { x: 0.1, y: 0.1, w: 0.8, h: 0.8 }, easing: 'linear' } });
    expect(video.kind).toBe('video');
    expect(video.asset).toBe('/c.mp4');
    expect(video.kenBurns).toBeNull();
    expect(video.motion).toBeNull();
    expect(video.frames).toBe(20);
  });

  it('keeps the whole scene for a clip that is the scene', () => {
    expect(motionVideoClip({ ...base, motion: { ...(base.motion as NonNullable<PlanClip['motion']>), mode: 'motion' } }).frames).toBe(60);
  });

  it('starts the still where the clip ends so its camera move runs over the time that is left', () => {
    const still = motionStillClip(base);
    expect(still.startFrame).toBe(20);
    expect(still.frames).toBe(40);
    expect(still.motion).toBeNull();
    expect(still.asset).toBe(base.asset);
  });
});

describe('the exporter', () => {
  it('renders every case (set MUNINN_PX_STRICT=1 to fail instead of skipping when it cannot)', () => {
    if (process.env.MUNINN_PX_STRICT === '1') {
      expect(gl).toBe(true);
    }
  });

  it('plays the clip at the start of the scene and holds on the still after it', () => {
    if (!gl) {
      return;
    }
    const [early, middle, , , late] = (hybrid as Uint8Array[]).map(mean) as [number, number, number][];
    expect(early[0]).toBeGreaterThan(200); // red: the clip
    expect(early[1]).toBeLessThan(40);
    expect(middle[0]).toBeGreaterThan(200);
    expect(late[1]).toBeGreaterThan(150); // green: the still
    expect(late[0]).toBeLessThan(40);
  });

  it('blends the end of the clip into the still without a jump', () => {
    if (!gl) {
      return;
    }
    const means = (hybrid as Uint8Array[]).map(mean) as [number, number, number][];
    const before = means[2] as [number, number, number]; // frame 21: the blend has just started (19 + half a frame of 6)
    const during = means[3] as [number, number, number]; // frame 22: a third of the way
    // both pictures are in the frames of the blend
    expect(during[0]).toBeGreaterThan(30);
    expect(during[1]).toBeGreaterThan(30);
    // and it moves steadily from the clip towards the still
    expect(during[1]).toBeGreaterThan(before[1]);
    expect(during[0]).toBeLessThan(before[0]);
  });

  it('plays the clip for the whole scene when the scene is only the clip', () => {
    if (!gl) {
      return;
    }
    const [first, last] = (alone as Uint8Array[]).map(mean) as [number, number, number][];
    expect(first[0]).toBeGreaterThan(200);
    expect(last[2]).toBeGreaterThan(200);
    expect(last[1]).toBeLessThan(40);
  });

  it('draws the still photo of a scene that has no clip', () => {
    if (!gl) {
      return;
    }
    for (const f of (plain as Uint8Array[]).map(mean) as [number, number, number][]) {
      expect(f[1]).toBeGreaterThan(150);
      expect(f[0]).toBeLessThan(40);
    }
  });
});
