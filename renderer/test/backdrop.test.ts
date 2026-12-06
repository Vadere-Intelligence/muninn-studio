import { describe, expect, it } from 'vitest';
import { backdropMap, distanceToSubject, edgeSigma, MAX_DISTANCE, MAX_RADIUS, radiusShare, resolveBackdrop } from '../src/backdrop.js';
import { encodeMaskRaster } from '../src/develop.js';
import { isNeutral, resolveLook } from '../src/look.js';

/** Subject = the left third of a w x h picture. */
const leftThird = (w: number, h: number): ReturnType<typeof encodeMaskRaster> => encodeMaskRaster(new Uint8Array(w * h).map((_, i) => ((i % w) / w < 1 / 3 ? 255 : 0)), w, h);

describe('background blur settings', () => {
  const raster = leftThird(60, 40);

  it('is off without the switch or the subject, and then the look is neutral', () => {
    expect(resolveBackdrop(null).on).toBe(false);
    expect(resolveBackdrop({ enabled: false, raster }).on).toBe(false);
    expect(resolveBackdrop({ enabled: true }).on).toBe(false);
    expect(resolveBackdrop({ enabled: true, raster, amount: 0 }).on).toBe(false);
    expect(isNeutral(resolveLook({ backgroundBlur: { enabled: true, raster: { width: 0, height: 0, data: '' } } }, null))).toBe(true);
    expect(isNeutral(resolveLook({ backgroundBlur: { enabled: false, raster } }, null))).toBe(true);
    expect(isNeutral(resolveLook({ backgroundBlur: { enabled: true, raster } }, null))).toBe(false);
  });

  it('fills in the defaults and clamps the numbers', () => {
    const b = resolveBackdrop({ enabled: true, raster });
    expect(b).toMatchObject({ on: true, amount: 0.5, softness: 0.4, bloom: 0 });
    expect(b.radius).toBeCloseTo(0.5 * MAX_RADIUS, 12);
    expect(resolveBackdrop({ enabled: true, raster, amount: 9, softness: -3, bloom: 2 })).toMatchObject({ amount: 1, softness: 0, bloom: 1 });
  });

  it('is a clip-only look: the film look does not carry it', () => {
    const film = resolveLook(null, { backgroundBlur: { enabled: true, raster } });
    expect(film.backdrop.on).toBe(false);
  });
});

describe('the baked maps', () => {
  it('measures the distance to the subject in pixels', () => {
    const plane = new Float32Array(10 * 5);
    for (let y = 0; y < 5; y++) {
      for (let x = 0; x < 3; x++) {
        plane[y * 10 + x] = 1;
      }
    }
    const d = distanceToSubject(plane, 10, 5);
    expect(d[2]).toBe(0);
    expect(d[3]).toBe(1);
    expect(d[9]).toBe(7);
    expect(d[2 * 10 + 5]).toBe(3);
  });

  it('keeps the subject, grows the distance with it and softens the edge', () => {
    const map = backdropMap(leftThird(120, 80), 0.4)!;
    expect(map.width).toBe(120);
    expect(map.data.length).toBe(120 * 80 * 3);
    const at = (x: number, y: number, c: number): number => map.data[(y * 120 + x) * 3 + c] as number;
    expect(at(10, 40, 0)).toBe(255);
    expect(at(110, 40, 0)).toBe(0);
    // Coverage falls across the edge (x = 40), the distance grows away from it, and the grown copy reaches past the edge.
    expect(at(39, 40, 0)).toBeGreaterThan(at(41, 40, 0));
    expect(at(41, 40, 1)).toBeLessThan(at(50, 40, 1));
    expect(at(50, 40, 1)).toBeLessThan(at(60, 40, 1));
    expect(at(60, 40, 1)).toBeLessThanOrEqual(at(115, 40, 1));
    expect(at(10, 40, 1)).toBe(0);
    expect(at(40, 40, 2)).toBeGreaterThan(at(40, 40, 0));
    expect(at(100, 40, 2)).toBe(0);
    // Distance is a fraction of the long side over MAX_DISTANCE.
    expect(at(110, 40, 1)).toBe(Math.round(Math.min(1, 70 / 120 / MAX_DISTANCE) * 255));
  });

  it('a softer edge spreads the coverage over more pixels', () => {
    const width = (soft: number): number => {
      const m = backdropMap(leftThird(240, 160), soft)!;
      let n = 0;
      for (let x = 0; x < 240; x++) {
        const v = m.data[(80 * 240 + x) * 3] as number;
        n += v > 10 && v < 245 ? 1 : 0;
      }
      return n;
    };
    expect(width(1)).toBeGreaterThan(width(0));
    expect(edgeSigma(1, 768)).toBeGreaterThan(edgeSigma(0, 768));
  });

  it('returns null for a raster that does not describe its picture', () => {
    expect(backdropMap({ width: 4, height: 4, data: 'AAAA' }, 0.4)).toBeNull();
  });

  it('the blur grows from the edge of the subject to the far background', () => {
    expect(radiusShare(0)).toBeCloseTo(0.3, 6);
    expect(radiusShare(0.35)).toBeCloseTo(1, 6);
    expect(radiusShare(1)).toBe(1);
    let last = 0;
    for (let d = 0; d <= 0.35; d += 0.05) {
      expect(radiusShare(d)).toBeGreaterThanOrEqual(last);
      last = radiusShare(d);
    }
  });
});
