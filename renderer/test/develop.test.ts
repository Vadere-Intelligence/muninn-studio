import { describe, expect, it } from 'vitest';
import {
  BAND_CENTERS,
  CURVE_PRESETS,
  bandWeights,
  brushMaskSize,
  curveEvaluator,
  curveTable,
  curveTexture,
  gradeWheels,
  hslMix,
  hslToRgb,
  isIdentityCurve,
  maskWeight,
  rasterizeBrush,
  resolveDevelop,
  resolveGradingValues,
  resolveHslValues,
  resolveMasks,
  rgbToHsl,
  zoneWeights,
} from '../src/develop.js';
import { gradeColor, isNeutral, resolveLook } from '../src/look.js';
import { layerFs } from '../src/renderer.js';

const master = (i: number) => CURVE_PRESETS[i]!.master;

describe('tone curve', () => {
  it('keeps its end points and never goes backwards, for any preset and for steep random curves', () => {
    const sets = CURVE_PRESETS.map((p) => p.master);
    let seed = 7;
    const rnd = (): number => {
      seed = (seed * 16807) % 2147483647;
      return seed / 2147483647;
    };
    for (let k = 0; k < 40; k++) {
      const n = 3 + Math.floor(rnd() * 5);
      const xs = Array.from({ length: n }, () => rnd()).sort((a, b) => a - b);
      const ys = Array.from({ length: n }, () => rnd()).sort((a, b) => a - b);
      sets.push([{ x: 0, y: ys[0] as number }, ...xs.slice(1, -1).map((x, i) => ({ x, y: ys[i + 1] as number })), { x: 1, y: ys[n - 1] as number }]);
    }
    for (const pts of sets) {
      const t = curveTable(pts);
      expect(t[0]).toBeCloseTo(pts[0]?.y ?? 0, 5);
      expect(t[255]).toBeCloseTo(pts[pts.length - 1]?.y ?? 1, 5);
      for (let i = 1; i < 256; i++) {
        expect(t[i] as number).toBeGreaterThanOrEqual((t[i - 1] as number) - 1e-6);
      }
    }
  });

  it('passes through the points and is the identity with the two end points', () => {
    const f = curveEvaluator([
      { x: 0, y: 0 },
      { x: 0.3, y: 0.45 },
      { x: 1, y: 1 },
    ]);
    expect(f(0.3)).toBeCloseTo(0.45, 6);
    expect(curveTable(null)[128]).toBeCloseTo(128 / 255, 6);
    expect(isIdentityCurve({ master: master(0) })).toBe(true);
    expect(isIdentityCurve({ red: [{ x: 0, y: 0.1 }, { x: 1, y: 1 }] })).toBe(false);
  });

  it('applies the master curve and then the channel curve', () => {
    const tex = curveTexture({ master: [{ x: 0, y: 0.2 }, { x: 1, y: 1 }], red: [{ x: 0, y: 0 }, { x: 1, y: 0.5 }] });
    // red: master(0) = 0.2, then red(0.2) = 0.1; green is only the master
    expect(tex[0]).toBeCloseTo(0.1, 2);
    expect(tex[1]).toBeCloseTo(0.2, 2);
  });
});

describe('HSL bands', () => {
  it('weights sum to 1 and move continuously with the hue', () => {
    let prev = bandWeights(0);
    for (let h = 0.25; h <= 360; h += 0.25) {
      const w = bandWeights(h);
      expect(w.reduce((a, b) => a + b, 0)).toBeCloseTo(1, 6);
      w.forEach((v, i) => expect(Math.abs(v - (prev[i] as number))).toBeLessThan(0.06));
      prev = w;
    }
  });

  it('a band centre belongs entirely to its band', () => {
    BAND_CENTERS.forEach((c, i) => expect(bandWeights(c)[i]).toBeCloseTo(1, 6));
  });

  it('changes only the colours it is aimed at', () => {
    const bands = resolveHslValues({ blue: { s: -1 } }, null).bands;
    const blue = hslMix([0.2, 0.3, 0.9], bands);
    expect(rgbToHsl(blue)[1]).toBeLessThan(0.1);
    expect(hslMix([0.9, 0.2, 0.2], bands)[0]).toBeCloseTo(0.9, 2);
    const grey = hslMix([0.5, 0.5, 0.5], resolveHslValues({ red: { h: 1, s: 1, l: 1 } }, null).bands);
    expect(grey[0]).toBeCloseTo(0.5, 4);
  });

  it('round trips RGB through HSL', () => {
    const c: [number, number, number] = [0.8, 0.35, 0.1];
    const [h, s, l] = rgbToHsl(c);
    hslToRgb(h, s, l).forEach((v, i) => expect(v).toBeCloseTo(c[i] as number, 5));
  });
});

describe('colour grading', () => {
  it('zones sum to 1', () => {
    for (let l = 0; l <= 1; l += 0.05) {
      expect(zoneWeights(l, 0.3, 0.5).reduce((a, b) => a + b, 0)).toBeCloseTo(1, 6);
    }
  });

  it('tints the shadows more than the highlights', () => {
    const g = resolveGradingValues({ shadows: { hue: 240, sat: 1, lum: 0 } });
    const dark = gradeWheels([0.1, 0.1, 0.1], g);
    const bright = gradeWheels([0.9, 0.9, 0.9], g);
    expect(dark[2] - dark[0]).toBeGreaterThan(bright[2] - bright[0] + 0.05);
  });
});

describe('masks', () => {
  it('a brush covers its centre and not the far side; an eraser takes it away', () => {
    const size = brushMaskSize(1.5);
    expect(size.width).toBe(1024);
    const painted = rasterizeBrush([{ size: 0.2, feather: 0.3, flow: 1, points: [{ x: 0.3, y: 0.5 }, { x: 0.4, y: 0.5 }] }], size.width, size.height);
    expect(painted[Math.floor(size.height / 2) * size.width + Math.floor(size.width * 0.35)]).toBe(255);
    expect(painted[Math.floor(size.height / 2) * size.width + Math.floor(size.width * 0.9)]).toBe(0);
    const erased = rasterizeBrush(
      [
        { size: 0.2, feather: 0.3, flow: 1, points: [{ x: 0.3, y: 0.5 }] },
        { erase: true, size: 0.4, feather: 0.3, flow: 1, points: [{ x: 0.3, y: 0.5 }] },
      ],
      size.width,
      size.height,
    );
    expect(erased.reduce((a, b) => Math.max(a, b), 0)).toBe(0);
  });

  it('is resolution independent: the covered fraction is the same at two sizes', () => {
    const strokes = [{ size: 0.3, feather: 0.5, flow: 0.8, points: [{ x: 0.2, y: 0.4 }, { x: 0.7, y: 0.6 }] }];
    const cover = (w: number, h: number): number => rasterizeBrush(strokes, w, h).reduce((a, b) => a + b, 0) / 255 / (w * h);
    expect(Math.abs(cover(256, 144) - cover(512, 288))).toBeLessThan(0.01);
  });

  it('gradient masks go from full to nothing; the radial one is soft at the edge and inverts', () => {
    const [lin] = resolveMasks([{ id: 'a', kind: 'linear', x0: 0.5, y0: 0.2, x1: 0.5, y1: 0.8, adjust: { exposure: 1 } }]);
    expect(maskWeight(lin!, 0.5, 0.1, 100, 100)).toBeCloseTo(1, 6);
    expect(maskWeight(lin!, 0.5, 0.5, 100, 100)).toBeCloseTo(0.5, 2);
    expect(maskWeight(lin!, 0.5, 0.9, 100, 100)).toBeCloseTo(0, 6);
    const [rad] = resolveMasks([{ id: 'b', kind: 'radial', cx: 0.5, cy: 0.5, rx: 0.2, ry: 0.2, feather: 0.5, adjust: { exposure: 1 } }]);
    expect(maskWeight(rad!, 0.5, 0.5, 100, 100)).toBe(1);
    expect(maskWeight(rad!, 0.95, 0.5, 100, 100)).toBe(0);
    const edge = maskWeight(rad!, 0.5 + 0.15, 0.5, 100, 100);
    expect(edge).toBeGreaterThan(0.05);
    expect(edge).toBeLessThan(0.95);
    const [inv] = resolveMasks([{ id: 'c', kind: 'radial', invert: true, cx: 0.5, cy: 0.5, rx: 0.2, ry: 0.2, adjust: { exposure: 1 } }]);
    expect(maskWeight(inv!, 0.5, 0.5, 100, 100)).toBe(0);
  });

  it('keeps at most 8 masks and skips switched off or empty brushes', () => {
    const many = Array.from({ length: 12 }, (_, i) => ({ id: `m${i}`, kind: 'linear' as const, adjust: { exposure: 0.2 } }));
    expect(resolveMasks(many)).toHaveLength(8);
    expect(resolveMasks([{ id: 'x', kind: 'radial', enabled: false, adjust: { exposure: 1 } }, { id: 'y', kind: 'brush', strokes: [], adjust: { exposure: 1 } }])).toHaveLength(0);
  });
});

describe('look integration', () => {
  it('old looks stay neutral and the new fields switch the look on', () => {
    expect(isNeutral(resolveLook({ preset: 'none' }, null))).toBe(true);
    expect(isNeutral(resolveLook({ curve: { master: master(1) } }, null))).toBe(false);
    expect(isNeutral(resolveLook({ hsl: { red: { h: 0.5 } } }, null))).toBe(false);
    expect(isNeutral(resolveLook({ clarity: 0.3 }, null))).toBe(false);
    expect(isNeutral(resolveLook({ masks: [{ id: 'm', kind: 'radial', adjust: {} }] }, null))).toBe(true);
    expect(isNeutral(resolveLook({ masks: [{ id: 'm', kind: 'radial', adjust: { exposure: 0.3 } }] }, null))).toBe(false);
  });

  it('the curve is part of the CPU twin', () => {
    const r = resolveLook({ curve: { master: [{ x: 0, y: 0 }, { x: 0.5, y: 0.3 }, { x: 1, y: 1 }] } }, null);
    expect(gradeColor([0.5, 0.5, 0.5], r)[0]).toBeLessThan(0.36);
  });

  it('film and clip develop settings combine: curve of the clip wins, sliders add up', () => {
    const d = resolveDevelop({ clarity: 0.3, curve: { master: master(2) } }, { clarity: 0.2, curve: { master: master(3) } });
    expect(d.clarity).toBeCloseTo(0.5, 6);
    expect(d.curve?.[0]).toBeCloseTo(0, 2);
  });

  it('the layer shader carries the new stages', () => {
    const fs = layerFs();
    for (const name of ['devCurve', 'devHsl', 'devGrade', 'devLocal', 'uSplit', 'uMaskTex']) {
      expect(fs).toContain(name);
    }
  });
});

import { decodeMaskRaster, encodeMaskRaster, maskIsActive, maskLayer, resolveMasks } from '../src/develop.js';

describe('AI selections (baked rasters)', () => {
  const left = new Uint8Array([255, 255, 0, 0, 255, 255, 0, 0]);
  it('packs and unpacks the same bytes as MaskRaster in C#', () => {
    const r = encodeMaskRaster(left, 4, 2);
    expect(r.data).toBe('HwIAAh8CAAI=');
    expect(Array.from(decodeMaskRaster(r) as Uint8Array)).toEqual(Array.from(left));
  });
  it('rejects data that does not fit its size', () => {
    expect(decodeMaskRaster({ width: 4, height: 2, data: 'AAA' })).toBeNull();
    expect(decodeMaskRaster({ width: 4, height: 3, data: encodeMaskRaster(left, 4, 2).data })).toBeNull();
  });
  it('is active only with a raster and the background is inverted', () => {
    const raster = encodeMaskRaster(left, 4, 2);
    expect(maskIsActive({ id: 'a', kind: 'subject', adjust: { exposure: 1 } })).toBe(false);
    const [sub, bg, sky] = resolveMasks([
      { id: 's', kind: 'subject', raster, adjust: { exposure: 1 } },
      { id: 'b', kind: 'background', raster, adjust: { exposure: 1 } },
      { id: 'k', kind: 'sky', raster, invert: true, adjust: { exposure: 1 } },
    ]);
    expect([sub?.kind, sub?.invert, bg?.invert, sky?.invert]).toEqual([2, false, true, true]);
    expect(sub?.raster).toBe(raster);
  });
  it('scales the selection to the layer size', () => {
    const [m] = resolveMasks([{ id: 's', kind: 'subject', raster: encodeMaskRaster(left, 4, 2), adjust: { exposure: 1 } }]);
    const layer = maskLayer(m!, 8, 4);
    expect(layer[0]).toBe(255);
    expect(layer[7]).toBe(0);
    expect(layer.length).toBe(32);
  });
});
