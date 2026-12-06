import { describe, expect, it } from 'vitest';
import { geometryFit, geometryIsNeutral, geometryZoom, KD_SCALE, KH_SCALE, KV_SCALE, resolveGeometry, straightenZoomOnly, warpToOutput, warpToSource } from '../src/geometry.js';
import { isNeutral, resolveLook, straightenZoom } from '../src/look.js';

const ASPECT = 4 / 3;

describe('perspective and lens geometry', () => {
  it('a neutral fix changes nothing and keeps the old straighten zoom', () => {
    expect(geometryIsNeutral(resolveGeometry(null))).toBe(true);
    expect(geometryIsNeutral(resolveGeometry({}))).toBe(true);
    for (const angle of [0, 1.5, -7, 12]) {
      expect(geometryZoom(angle, resolveGeometry({}), 4000, 3000)).toBe(straightenZoom(angle, 4000, 3000));
      expect(straightenZoomOnly(angle, 4000, 3000)).toBe(straightenZoom(angle, 4000, 3000));
    }
    expect(isNeutral(resolveLook({ perspective: { vertical: 0, horizontal: 0, distortion: 0 } }, null))).toBe(true);
    expect(isNeutral(resolveLook({ perspective: { vertical: 0.2 } }, null))).toBe(false);
    expect(isNeutral(resolveLook({ perspective: { distortion: -0.2 } }, null))).toBe(false);
  });

  it('clamps and scales the sliders', () => {
    const g = resolveGeometry({ vertical: 5, horizontal: -0.5, distortion: 0.5 });
    expect(g.kv).toBeCloseTo(-KV_SCALE, 12);
    expect(g.kh).toBeCloseTo(0.5 * KH_SCALE, 12);
    expect(g.kd).toBeCloseTo(0.5 * KD_SCALE, 12);
    expect(geometryIsNeutral(resolveGeometry({ vertical: Number.NaN }))).toBe(true);
  });

  it('positive vertical stretches the top: it reads a narrower strip of the source there', () => {
    const g = resolveGeometry({ vertical: 0.5 });
    expect(warpToSource(0.5, -0.5, g, ASPECT)![0]).toBeLessThan(0.5);
    expect(warpToSource(0.5, 0.5, g, ASPECT)![0]).toBeGreaterThan(0.5);
  });

  it('round trips the homography and keeps straight lines straight', () => {
    const g = resolveGeometry({ vertical: 0.4, horizontal: 0.2 });
    for (const [x, y] of [[-0.4, -0.3], [0.3, 0.45], [0, -0.5], [0.5, 0.5]] as const) {
      const s = warpToSource(x, y, g, ASPECT)!;
      const back = warpToOutput(s[0], s[1], g)!;
      expect(back[0]).toBeCloseTo(x, 9);
      expect(back[1]).toBeCloseTo(y, 9);
    }
    const p = ([[-0.4, -0.4], [0, 0], [0.4, 0.4]] as const).map(([x, y]) => warpToSource(x, y, g, ASPECT)!);
    const cross = (p[1]![0] - p[0]![0]) * (p[2]![1] - p[0]![1]) - (p[1]![1] - p[0]![1]) * (p[2]![0] - p[0]![0]);
    expect(Math.abs(cross)).toBeLessThan(1e-9);
  });

  it('a keystone gets a shifted window that needs less zoom than the centred one', () => {
    const g = resolveGeometry({ vertical: 0.5 });
    const fit = geometryFit(0, g, 4000, 3000);
    expect(fit.zoom).toBeLessThan(1.5);
    expect(Math.abs(fit.ty)).toBeGreaterThan(0.01);
    expect(fit.tx).toBeCloseTo(0, 6);
    // Neutral geometry: no shift at all.
    expect(geometryFit(2, resolveGeometry({}), 4000, 3000)).toEqual({ zoom: straightenZoom(2, 4000, 3000), tx: 0, ty: 0 });
  });

  it('the lens term is radial and signed barrel (+) / pincushion (-)', () => {
    const barrel = resolveGeometry({ distortion: 1 });
    const pin = resolveGeometry({ distortion: -1 });
    const b = warpToSource(0.5, 0.5, barrel, ASPECT)!;
    const p = warpToSource(0.5, 0.5, pin, ASPECT)!;
    expect(b[0]).toBeCloseTo(0.5 * (1 + KD_SCALE), 9);
    expect(p[0]).toBeCloseTo(0.5 * (1 - KD_SCALE), 9);
    const inner = warpToSource(0.2, 0.15, barrel, ASPECT)!;
    expect(inner[0] / inner[1]).toBeCloseTo(0.2 / 0.15, 9);
  });

  it.each([
    [0.5, 0, 0, 0],
    [-0.8, 0.3, 0, 2.5],
    [0, 0, 1, 0],
    [0.3, -0.4, -0.5, -4],
  ])('the zoom leaves no empty corner (v %f h %f d %f angle %f)', (vertical, horizontal, distortion, angle) => {
    const g = resolveGeometry({ vertical, horizontal, distortion });
    const w = 4000;
    const h = 3000;
    const { zoom, tx, ty } = geometryFit(angle, g, w, h);
    expect(zoom).toBeGreaterThanOrEqual(1);
    expect(zoom).toBeLessThanOrEqual(4);
    const a = (angle * Math.PI) / 180;
    let worst = 0;
    for (let i = 0; i <= 40; i++) {
      const t = i / 40 - 0.5;
      for (const [ox, oy] of [[t, -0.5], [t, 0.5], [-0.5, t], [0.5, t]] as const) {
        const px = (ox * w) / zoom;
        const py = (oy * h) / zoom;
        const s = warpToSource((Math.cos(a) * px + Math.sin(a) * py) / w + tx, (-Math.sin(a) * px + Math.cos(a) * py) / h + ty, g, w / h);
        expect(s).not.toBeNull();
        worst = Math.max(worst, Math.abs(s![0]), Math.abs(s![1]));
      }
    }
    expect(worst).toBeLessThanOrEqual(0.5 + 1e-5);
    if (zoom > 1.0001) {
      expect(worst).toBeGreaterThan(0.5 - 1e-3);
    }
  });

  // The same numbers as PerspectiveTests.ParityValuesWithTheRenderer in tests/Muninn.Core.Tests.
  it('agrees with the Core maths', () => {
    const g = resolveGeometry({ vertical: 0.4, horizontal: -0.2, distortion: 0.5 });
    const s = warpToSource(0.3, -0.4, g, 1.5)!;
    expect(s[0]).toBeCloseTo(0.27302944, 6);
    expect(s[1]).toBeCloseTo(-0.36403926, 6);
    const fit = geometryFit(2, g, 3000, 2000);
    expect(fit.zoom).toBeCloseTo(1.21277356, 5);
    expect(fit.tx).toBeCloseTo(0.019, 6);
    expect(fit.ty).toBeCloseTo(-0.1, 6);
    expect(geometryZoom(2, g, 3000, 2000)).toBe(fit.zoom);
  });
});
