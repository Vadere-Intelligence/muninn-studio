import { describe, expect, it } from 'vitest';
import { effectiveAspect, FRAMES, gradeColor, isNeutral, LEAKS, PRESETS, resolveFrame, resolveLook, straightenZoom } from '../src/look.js';

const neutral = resolveLook(null, null);

describe('presets', () => {
  it('has about fifteen looks with unique ids and Spanish names', () => {
    expect(PRESETS.length).toBeGreaterThanOrEqual(15);
    expect(new Set(PRESETS.map((p) => p.id)).size).toBe(PRESETS.length);
    expect(new Set(PRESETS.map((p) => p.label)).size).toBe(PRESETS.length);
    for (const name of ['Cálido', 'Película antigua', 'Blanco y negro', 'Sepia', 'Vívido', 'Matte', 'Verano', 'Invierno']) {
      expect(PRESETS.map((p) => p.label)).toContain(name);
    }
  });

  it('every look changes some pixel, and none leaves 0..1', () => {
    for (const p of PRESETS) {
      const r = resolveLook({ preset: p.id }, null);
      const probes: [number, number, number][] = [[0.2, 0.3, 0.7], [0.8, 0.6, 0.3], [0.5, 0.5, 0.5], [0, 0, 0], [1, 1, 1]];
      const changed = probes.some((c) => gradeColor(c, r).some((v, i) => Math.abs(v - (c[i] as number)) > 0.01));
      expect(changed, p.id).toBe(true);
      for (const c of probes) {
        for (const v of gradeColor(c, r)) {
          expect(v).toBeGreaterThanOrEqual(0);
          expect(v).toBeLessThanOrEqual(1);
        }
      }
    }
  });

  it('lists leaks and frames in Spanish', () => {
    expect(LEAKS.length).toBeGreaterThanOrEqual(5);
    expect(FRAMES.map((f) => f.label)).toContain('Polaroid');
  });
});

describe('merging looks', () => {
  it('nothing is neutral', () => {
    expect(isNeutral(neutral)).toBe(true);
    expect(isNeutral(resolveLook({ exposure: 0.1 }, null))).toBe(false);
    expect(isNeutral(resolveLook({ preset: 'none' }, null))).toBe(true);
    expect(isNeutral(resolveLook({ preset: 'sepia', intensity: 0 }, null))).toBe(true);
  });

  it('adjustments of the film and the clip add up and stay in range', () => {
    const r = resolveLook({ contrast: 0.3, exposure: 0.5 }, { contrast: 0.4, exposure: 0.25, vignette: 0.2 });
    expect(r.contrast).toBeCloseTo(0.7);
    expect(r.exposure).toBeCloseTo(0.75);
    expect(r.vignette).toBeCloseTo(0.2);
    expect(resolveLook({ contrast: 0.9 }, { contrast: 0.9 }).contrast).toBe(1);
  });

  it('the clip chooses its filter, "none" switches the film filter off', () => {
    const film = { preset: 'calido', intensity: 0.5 };
    expect(resolveLook(null, film).preset?.id).toBe('calido');
    expect(resolveLook(null, film).presetIntensity).toBe(0.5);
    expect(resolveLook({ preset: 'sepia', intensity: 0.8 }, film).preset?.id).toBe('sepia');
    expect(resolveLook({ preset: 'sepia', intensity: 0.8 }, film).presetIntensity).toBe(0.8);
    expect(resolveLook({ preset: 'none' }, film).preset).toBeNull();
    expect(resolveLook({ preset: 'bogus' }, null).preset).toBeNull();
  });

  it('filters bring their own vignette and grain, scaled by the strength', () => {
    const full = resolveLook({ preset: 'pelicula-antigua' }, null);
    const half = resolveLook({ preset: 'pelicula-antigua', intensity: 0.5 }, null);
    expect(full.grain).toBeGreaterThan(0.3);
    expect(half.grain).toBeCloseTo(full.grain / 2);
    expect(half.vignette).toBeCloseTo(full.vignette / 2);
  });

  it('LUT and leak inherit and can be switched off', () => {
    expect(resolveLook(null, { lut: 'a.cube' }).lut).toBe('a.cube');
    expect(resolveLook({ lut: '' }, { lut: 'a.cube' }).lut).toBeNull();
    expect(resolveLook({ lut: 'b.cube', lutIntensity: 0.4 }, { lut: 'a.cube' })).toMatchObject({ lut: 'b.cube', lutIntensity: 0.4 });
    expect(resolveLook(null, { leak: 'warm' }).leak).toBe(1);
    expect(resolveLook({ leak: 'none' }, { leak: 'warm' }).leak).toBe(0);
  });

  it('geometry belongs to the clip only', () => {
    const r = resolveLook({ rotate: 270, straighten: 50, crop: { x: 0.1, y: 0.1, w: 0.5, h: 0.5 } }, { rotate: 90 });
    expect(r.rotateSteps).toBe(3);
    expect(r.straighten).toBe(45);
    expect(r.crop.w).toBe(0.5);
    expect(resolveLook({ rotate: -90 }, null).rotateSteps).toBe(3);
  });
});

describe('colour maths', () => {
  const grey = (v: number): [number, number, number] => [v, v, v];

  it('exposure +1 stop doubles linear light', () => {
    const out = gradeColor(grey(0.3), resolveLook({ exposure: 1 }, null));
    expect(Math.pow(out[0], 2.2) / Math.pow(0.3, 2.2)).toBeCloseTo(2, 2);
  });

  it('saturation -1 gives the luma, +1 leaves greys alone', () => {
    const mono = gradeColor([0.8, 0.4, 0.2], resolveLook({ saturation: -1 }, null));
    expect(mono[0]).toBeCloseTo(mono[1], 5);
    expect(mono[1]).toBeCloseTo(mono[2], 5);
    expect(mono[0]).toBeCloseTo(0.2126 * 0.8 + 0.7152 * 0.4 + 0.0722 * 0.2, 4);
    expect(gradeColor(grey(0.5), resolveLook({ saturation: 1 }, null))[0]).toBeCloseTo(0.5, 5);
  });

  it('warmth moves red up and blue down, tint moves green', () => {
    const warm = gradeColor(grey(0.5), resolveLook({ warmth: 0.5 }, null));
    expect(warm[0]).toBeGreaterThan(warm[2]);
    const magenta = gradeColor(grey(0.5), resolveLook({ tint: 0.5 }, null));
    expect(magenta[1]).toBeLessThan(magenta[0]);
  });

  it('contrast pivots on mid grey; shadows lift darks and highlights pull brights down', () => {
    const c = resolveLook({ contrast: 0.5 }, null);
    expect(gradeColor(grey(0.5), c)[0]).toBeCloseTo(0.5, 5);
    expect(gradeColor(grey(0.7), c)[0]).toBeGreaterThan(0.7);
    expect(gradeColor(grey(0.3), c)[0]).toBeLessThan(0.3);
    expect(gradeColor(grey(0.15), resolveLook({ shadows: 0.8 }, null))[0]).toBeGreaterThan(0.2);
    expect(gradeColor(grey(0.9), resolveLook({ highlights: -0.8 }, null))[0]).toBeLessThan(0.85);
    expect(gradeColor(grey(0.5), resolveLook({ brightness: 0.4 }, null))[0]).toBeCloseTo(0.6, 3);
  });

  it('vibrance helps muted colours more than vivid ones', () => {
    const r = resolveLook({ vibrance: 1 }, null);
    const muted = gradeColor([0.55, 0.5, 0.45], r);
    const vivid = gradeColor([0.9, 0.3, 0.1], r);
    const spread = (c: number[]): number => Math.max(...c) - Math.min(...c);
    expect(spread(muted) / 0.1).toBeGreaterThan(spread(vivid) / 0.8);
  });

  it('black and white is grey, sepia is brown', () => {
    const bw = gradeColor([0.8, 0.3, 0.2], resolveLook({ preset: 'blanco-y-negro' }, null));
    expect(bw[0]).toBeCloseTo(bw[1], 2);
    expect(bw[1]).toBeCloseTo(bw[2], 2);
    const sepia = gradeColor([0.5, 0.5, 0.5], resolveLook({ preset: 'sepia' }, null));
    expect(sepia[0]).toBeGreaterThan(sepia[1]);
    expect(sepia[1]).toBeGreaterThan(sepia[2]);
  });

  it('strength 0 is the untouched pixel, 0.5 is halfway', () => {
    const c: [number, number, number] = [0.8, 0.3, 0.2];
    gradeColor(c, resolveLook({ preset: 'vivido', intensity: 0 }, null)).forEach((v, i) => expect(v).toBeCloseTo(c[i] as number, 6));
    const full = gradeColor(c, resolveLook({ preset: 'vivido' }, null));
    const half = gradeColor(c, resolveLook({ preset: 'vivido', intensity: 0.5 }, null));
    for (let i = 0; i < 3; i++) {
      expect(half[i]).toBeCloseTo((c[i] as number) + ((full[i] as number) - (c[i] as number)) / 2, 4);
    }
  });
});

describe('geometry', () => {
  it('straightening zooms just enough to hide the corners', () => {
    expect(straightenZoom(0, 1600, 900)).toBeCloseTo(1);
    expect(straightenZoom(5, 1600, 900)).toBeGreaterThan(1.1);
    expect(straightenZoom(-5, 1600, 900)).toBeCloseTo(straightenZoom(5, 1600, 900));
  });

  it('the aspect follows quarter turns and the crop', () => {
    const none = resolveLook(null, null);
    expect(effectiveAspect(1600, 900, none)).toBeCloseTo(16 / 9);
    expect(effectiveAspect(1600, 900, resolveLook({ rotate: 90 }, null))).toBeCloseTo(9 / 16);
    expect(effectiveAspect(1600, 900, resolveLook({ crop: { x: 0, y: 0, w: 0.5, h: 1 } }, null))).toBeCloseTo(8 / 9);
  });

  it('frames leave room for the matte, Polaroid more at the bottom', () => {
    const w = resolveFrame({ style: 'white' }, 1920, 1080);
    expect(w.rect[0]).toBeGreaterThan(0);
    expect(w.rect[0] * 1920).toBeCloseTo(w.rect[1] * 1080);
    const p = resolveFrame({ style: 'polaroid' }, 1920, 1080);
    expect(1 - p.rect[3]).toBeGreaterThan(p.rect[1] * 2.5);
    expect(resolveFrame({ style: 'rounded' }, 1920, 1080).radius).toBeGreaterThan(0);
    expect(resolveFrame({ style: 'none' }, 1920, 1080).index).toBe(0);
    expect(resolveFrame({ style: 'white', color: '#112233' }, 1920, 1080).color[2]).toBeCloseTo(0x33 / 255);
  });
});
