// The sharp part of a big photo (`detail` of a scene), through the real exporter (Electron + WebGL2): a scene that enlarges a corner of a photo must come out
// like the one drawn from the whole photo at its own size, also with the steps that look far from the pixel they paint; and without it, the detail is lost.
// Skipped when no GL context can be created (MUNINN_NO_GL=1, as in CI); set MUNINN_PX_STRICT=1 to fail instead.
import { mkdirSync, rmSync } from 'node:fs';
import path from 'node:path';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import type { PhotoDetail, PlanClip } from '../src/plan.js';
import { detailClips, detailIndexAt } from '../src/photoSource.js';
import { layerFs } from '../src/renderer.js';
import { exporterReady, renderFrames, workDir, writePng } from './exporterFrames.js';

const work = workDir('photo-detail');
const W = 320;
const H = 180;
// The photo, four times the reduced copy the scene has as its asset.
const PW = 1600;
const PH = 1200;
const K = 4;
// The part: more than the camera sees, at the photo's own size.
const PART = { x: 200, y: 160, w: 800, h: 560 };

const full = path.join(work, 'full.png');
const reduced = path.join(work, 'reduced.png');
const part = path.join(work, 'part.png');

/** Soft colours with stripes two pixels wide, which the reduced copy cannot hold. */
function pixel(x: number, y: number): [number, number, number, number] {
  const stripe = (x >> 1) % 2 === 0 || (y >> 1) % 2 === 0 ? 40 : -40;
  const big = 60 * Math.sin(x / 130) * Math.cos(y / 90);
  const c = (v: number): number => Math.max(0, Math.min(255, Math.round(v)));
  return [c(130 + big + stripe), c(120 + big / 2 + stripe), c(110 - big + stripe), 255];
}

function mean(x: number, y: number): [number, number, number, number] {
  const sum = [0, 0, 0];
  for (let j = 0; j < K; j++) {
    for (let i = 0; i < K; i++) {
      const p = pixel(x * K + i, y * K + j);
      sum[0] = (sum[0] as number) + p[0];
      sum[1] = (sum[1] as number) + p[1];
      sum[2] = (sum[2] as number) + p[2];
    }
  }
  return [Math.round((sum[0] as number) / (K * K)), Math.round((sum[1] as number) / (K * K)), Math.round((sum[2] as number) / (K * K)), 255];
}

const detail = { asset: part, width: PART.w, height: PART.h, region: { x: PART.x / PW, y: PART.y / PH, w: PART.w / PW, h: PART.h / PH }, photoWidth: PW, photoHeight: PH };
const camera = { from: { x: 0.15, y: 0.15, w: 0.4, h: 0.4 }, to: { x: 0.25, y: 0.3, w: 0.2, h: 0.2 }, easing: 'linear' };

const CASES: Record<string, Record<string, unknown>> = {
  plain: {},
  far: { look: { clarity: 0.6, glow: 0.4, dehaze: 0.3, vignette: 0.4, sharpen: 0.4, denoise: 0.2 } },
  backdrop: { fit: 'contain-blur', kenBurns: { from: { x: 0.25, y: 0.2, w: 0.3, h: 0.3 }, to: { x: 0.3, y: 0.25, w: 0.2, h: 0.2 }, easing: 'linear' } },
  turned: { look: { rotate: 90, straighten: 3, crop: { x: 0.1, y: 0.1, w: 0.8, h: 0.8 } }, kenBurns: { from: { x: 0.52, y: 0, w: 0.3, h: 0.3 }, to: { x: 0.57, y: 0.03, w: 0.2, h: 0.2 }, easing: 'linear' } },
};
const KINDS = ['whole', 'detail', 'reduced'] as const;
const FRAMES = [0, 19, 39];
const shots = new Map<string, Uint8Array[]>();

beforeAll(async () => {
  if (!exporterReady()) {
    return;
  }
  mkdirSync(work, { recursive: true });
  writePng(full, PW, PH, pixel);
  writePng(reduced, PW / K, PH / K, mean);
  writePng(part, PART.w, PART.h, (x, y) => pixel(x + PART.x, y + PART.y));
  for (const [name, extra] of Object.entries(CASES)) {
    for (const kind of KINDS) {
      const photo = kind === 'whole' ? { asset: full, assetWidth: PW, assetHeight: PH } : { asset: reduced, assetWidth: PW / K, assetHeight: PH / K, ...(kind === 'detail' ? { detail } : {}) };
      const clip = { id: 'c', kind: 'photo', startFrame: 0, frames: 40, fit: 'cover', kenBurns: camera, ...photo, ...extra };
      const plan = { version: 1, filmId: 'detail', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 40, duration: 1.6, fadeInFrames: 0, fadeOutFrames: 0, clips: [clip], transitions: [], titles: [] };
      const out = await renderFrames(work, `${name}-${kind}`, plan, FRAMES);
      if (out) {
        shots.set(`${name}-${kind}`, out.frames);
      }
    }
  }
}, 900000);

afterAll(() => rmSync(work, { recursive: true, force: true }));

function difference(a: Uint8Array, b: Uint8Array): number {
  let sum = 0;
  for (let i = 0; i < a.length; i++) {
    sum += Math.abs((a[i] as number) - (b[i] as number));
  }
  return sum / a.length;
}

describe('the sharp part of a big photo', () => {
  it('is only in the shader of the scenes that have one', () => {
    expect(layerFs()).not.toContain('uDetail');
    expect(layerFs(null, true)).toContain('uDetail');
    // nothing reads the photo past the two functions: it would miss the sharp part
    expect(layerFs(null, true).split('texture(uSrc').length - 1).toBe(0);
    expect(layerFs(null, true).split('textureLod(uSrc').length - 1).toBe(1);
  });

  for (const name of Object.keys(CASES)) {
    it(`comes out like the whole photo: ${name}`, () => {
      const whole = shots.get(`${name}-whole`);
      const sharp = shots.get(`${name}-detail`);
      const soft = shots.get(`${name}-reduced`);
      if (!whole || !sharp || !soft) {
        expect(process.env.MUNINN_PX_STRICT).not.toBe('1');
        return;
      }
      const last = FRAMES.length - 1;
      FRAMES.forEach((f, i) => {
        const d = difference(whole[i] as Uint8Array, sharp[i] as Uint8Array);
        if (process.env.MUNINN_PX_STRICT === '1') {
          console.log(`${name} frame ${f}: with the part ${d.toFixed(2)}, without ${difference(whole[i] as Uint8Array, soft[i] as Uint8Array).toFixed(2)}`);
        }
        // With one or two photo pixels for each of the frame's both rules are the same; in between the part keeps detail that the plain rule of one big
        // texture averages away (these stripes are the worst case). The two cases with a number in between: the middle of every move, and the end of the backdrop.
        const between = f === 19 || (name === 'backdrop' && f === 39);
        expect(d).toBeLessThan(between ? 8 : 1);
      });
      expect(difference(whole[last] as Uint8Array, soft[last] as Uint8Array)).toBeGreaterThan(10);
    });
  }
});

describe('the parts of a camera that closes in', () => {
  const part = (asset: string, fromFrame: number, next: PhotoDetail | null): PhotoDetail => ({ asset, width: 10, height: 10, region: { x: 0, y: 0, w: 1, h: 1 }, photoWidth: 100, photoHeight: 100, fromFrame, next });
  const scene = { id: 'c', detail: part('', 0, part('a.png', 20, part('b.png', 50, null))) } as unknown as PlanClip;

  it('are shown one after the other, and none while the whole photo is enough', () => {
    expect([0, 19, 20, 49, 50, 99].map((f) => detailIndexAt(scene, f))).toEqual([-1, -1, 1, 1, 2, 2]);
    expect(detailClips(scene).map((c) => [c.id, c.asset])).toEqual([['c#detail1', 'a.png'], ['c#detail2', 'b.png']]);
    expect(detailClips({ id: 'x' } as unknown as PlanClip)).toEqual([]);
  });
});
