import { describe, expect, it } from 'vitest';
import { resolveLook, type Look } from '../src/look.js';
import { naturalFrameWidth, photoPointAt, readsEverywhere, seenPhoto, type PhotoPlacement } from '../src/photoView.js';

const place = (look: Look | null = null, extra: Partial<PhotoPlacement> = {}): PhotoPlacement => ({
  look: resolveLook(look, null, 1920, 1080),
  photoWidth: 16320,
  photoHeight: 12240,
  frameWidth: 1920,
  frameHeight: 1080,
  fit: 'contain-blur',
  window: { x: 0, y: 0, w: 1, h: 1 },
  ...extra,
});

describe('which part of the photo a part of the frame shows', () => {
  it('a photo shown whole inside the frame: its edges are where the frame shows them', () => {
    const at = place();
    // 4:3 in 16:9: it takes three quarters of the width
    expect(photoPointAt(at, 0.125, 0)?.[0]).toBeCloseTo(0, 6);
    expect(photoPointAt(at, 0.875, 1)).toEqual([expect.closeTo(1, 6), expect.closeTo(1, 6)]);
    expect(photoPointAt(at, 0.05, 0.5)).toBeNull();
    expect(naturalFrameWidth(at)).toBeCloseTo(21760, 3);
  });

  it('a photo that covers the frame: 100 % is the width of the photo', () => {
    const at = place(null, { fit: 'cover' });
    expect(naturalFrameWidth(at)).toBeCloseTo(16320, 3);
    expect(photoPointAt(at, 0, 0)).toEqual([expect.closeTo(0, 6), expect.closeTo(0.125, 6)]);
  });

  it('counts the crop, the camera and the matte of a frame in the real 100 %', () => {
    expect(naturalFrameWidth(place({ crop: { x: 0.25, y: 0.25, w: 0.5, h: 0.5 } }))).toBeCloseTo(21760 / 2, 3);
    expect(naturalFrameWidth(place(null, { fit: 'cover', window: { x: 0.2, y: 0.2, w: 0.5, h: 0.5 } }))).toBeCloseTo(16320 / 2, 3);
    expect(naturalFrameWidth(place({ frame: { style: 'white' } }))).toBeGreaterThan(21760);
  });

  it('a small part asks for a small region with its own density', () => {
    const at = place(null, { fit: 'cover', frameWidth: 16320, frameHeight: 9180 });
    const seen = seenPhoto(at, { x: 0.5, y: 0.5, w: 0.1, h: 0.1 })!;
    expect(seen.density).toBeCloseTo(1, 6);
    expect(seen.region.x).toBeLessThanOrEqual(0.5);
    expect(seen.region.x).toBeGreaterThan(0.48);
    expect(seen.region.w).toBeGreaterThan(0.1);
    expect(seen.region.w).toBeLessThan(0.13);
    // the same frame drawn half as big shows two pixels of the photo in each of its own
    expect(seenPhoto({ ...at, frameWidth: 8160, frameHeight: 4590 }, { x: 0.5, y: 0.5, w: 0.1, h: 0.1 })!.density).toBeCloseTo(2, 6);
  });

  it('a reframed photo is cut around its subject, as the shader does, and not in the middle', () => {
    // a wide photo in a vertical frame: the crop only moves sideways
    const subject = { keys: [[0, 0.8, 0.5], [4, 0.3, 0.5]] };
    const tall = { fit: 'cover', photoWidth: 16000, photoHeight: 9000, frameWidth: 1080, frameHeight: 1920 } as const;
    const middle = { x: 0.4, y: 0.4, w: 0.2, h: 0.2 };
    const half = (9 / 16) ** 2 / 2;
    for (const [seconds, x] of [[0, 0.8], [2, 0.55], [4, 0.3]] as const) {
      const at = place(null, { ...tall, reframe: subject, seconds });
      expect(photoPointAt(at, 0.5, 0.5)).toEqual([expect.closeTo(x, 6), expect.closeTo(0.5, 6)]);
      const { region } = seenPhoto(at, middle)!;
      expect(region.x).toBeLessThan(x);
      expect(region.x + region.w).toBeGreaterThan(x);
      expect(region.w).toBeLessThan(0.1);
    }
    // never past the edge of the photo, and a photo shown whole is not cut at all
    expect(photoPointAt(place(null, { ...tall, reframe: { keys: [[0, 1, 0.5]] } }), 0.5, 0.5)?.[0]).toBeCloseTo(1 - half, 6);
    expect(photoPointAt(place(null, { ...tall, fit: 'contain-blur', reframe: subject }), 0.5, 0.5)).toEqual([0.5, 0.5]);
  });

  it('a quarter turn, as the shader reads it', () => {
    const at = place({ rotate: 90 });
    // turned clockwise, the top-left corner of the frame's picture is the bottom-left one of the photo
    const [fw] = [(12240 / 16320) / (1920 / 1080)];
    const p = photoPointAt(at, (1 - fw) / 2, 0)!;
    expect(p[0]).toBeCloseTo(0, 6);
    expect(p[1]).toBeCloseTo(1, 6);
  });

  it('every pixel of the part falls inside the region it asks for, whatever the geometry', () => {
    const look: Look = { rotate: 270, straighten: 7, crop: { x: 0.1, y: 0.05, w: 0.7, h: 0.8 }, perspective: { vertical: 0.4, horizontal: -0.2, distortion: 0.3 }, frame: { style: 'polaroid' } };
    const at = place(look, { window: { x: 0.1, y: 0.1, w: 0.8, h: 0.8 } });
    for (const part of [{ x: 0.3, y: 0.2, w: 0.2, h: 0.2 }, { x: 0, y: 0, w: 0.5, h: 0.5 }, { x: 0.55, y: 0.6, w: 0.1, h: 0.3 }]) {
      const { region } = seenPhoto(at, part)!;
      for (let i = 0; i < 400; i++) {
        const p = photoPointAt(at, part.x + part.w * ((i * 0.618) % 1), part.y + (part.h * i) / 400);
        if (p) {
          expect(p[0]).toBeGreaterThanOrEqual(region.x);
          expect(p[0]).toBeLessThanOrEqual(region.x + region.w);
          expect(p[1]).toBeGreaterThanOrEqual(region.y);
          expect(p[1]).toBeLessThanOrEqual(region.y + region.h);
        }
      }
    }
  });

  it('a part with no photo in it asks for nothing', () => {
    expect(seenPhoto(place(), { x: 0, y: 0, w: 0.05, h: 1 })).toBeNull();
  });

  it('mirrors and the like need the whole photo; colours and neighbour filters do not', () => {
    expect(readsEverywhere(resolveLook({ fx: 'kaleido-6' }, null))).toBe(true);
    expect(readsEverywhere(resolveLook({ fx: 'sketch' }, null))).toBe(false);
    expect(readsEverywhere(resolveLook(null, null))).toBe(false);
  });
});
