import { describe, expect, it } from 'vitest';
import { patchLook, setClipLooks, setFilmLook, sliderText, tidyLook, FINE_SLIDERS } from '../src/lib/look';
import type { Project } from '../src/lib/types';

const project = (): Project => ({
  version: 1,
  name: 'p',
  seed: 1,
  style: 'soft',
  output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
  films: [
    {
      id: 'f',
      name: 'f',
      tracks: {
        visual: [
          { id: 'a', kind: 'photo', source: 'a.jpg', sourceWidth: 10, sourceHeight: 10, duration: 3, fit: 'cover' },
          { id: 'b', kind: 'photo', source: 'b.jpg', sourceWidth: 10, sourceHeight: 10, duration: 3, fit: 'cover' },
        ],
        audio: [],
      },
      chapters: [],
      timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' },
      excluded: [],
    },
  ],
});

describe('look helpers', () => {
  it('drops fields that change nothing, and the whole look when empty', () => {
    expect(tidyLook({ exposure: 0, contrast: 0.2, frame: { style: 'none' }, leak: 'none', rotate: 360 })).toEqual({ contrast: 0.2 });
    expect(tidyLook({ exposure: 0, redEye: [], intensity: 1 })).toBeNull();
    expect(tidyLook(null)).toBeNull();
    expect(tidyLook({ intensity: 0.5 })).toBeNull();
  });

  it('keeps a "none" filter on a clip (it overrides the film)', () => {
    expect(tidyLook({ preset: 'none' })).toEqual({ preset: 'none' });
  });

  it('patches and clears', () => {
    const a = patchLook(null, { preset: 'sepia', intensity: 0.6 });
    expect(a).toEqual({ preset: 'sepia', intensity: 0.6 });
    expect(patchLook(a, { preset: null, intensity: null })).toBeNull();
    expect(patchLook({ contrast: 0.3 }, { contrast: 0 })).toBeNull();
  });

  it('writes the look of some clips, or of the film, without touching the rest', () => {
    const p = setClipLooks(project(), ['a'], () => ({ grain: 0.4 }));
    expect(p.films[0]?.tracks.visual[0]?.look).toEqual({ grain: 0.4 });
    expect(p.films[0]?.tracks.visual[1]?.look).toBeUndefined();
    const q = setFilmLook(p, { vignette: 0.3 });
    expect(q.films[0]?.look).toEqual({ vignette: 0.3 });
    expect(q.films[0]?.tracks.visual[0]?.look).toEqual({ grain: 0.4 });
  });

  it('keeps colourising only while it is on, and drops its strength when it is off or the default', () => {
    expect(tidyLook({ colorize: false })).toBeNull();
    expect(tidyLook({ colorize: true, colorizeAmount: 0.8 })).toEqual({ colorize: true });
    expect(tidyLook({ colorize: true, colorizeAmount: 0.5 })).toEqual({ colorize: true, colorizeAmount: 0.5 });
    expect(tidyLook({ colorizeAmount: 0.5 })).toBeNull();
    expect(patchLook({ colorize: true, colorizeAmount: 0.5 }, { colorize: null, colorizeAmount: null })).toBeNull();
    expect(patchLook({ contrast: 0.2 }, { colorize: true })).toEqual({ contrast: 0.2, colorize: true });
  });

  it('has a Spanish name for every fine slider and readable values', () => {
    for (const s of FINE_SLIDERS) {
      expect(s.label.length).toBeGreaterThan(2);
    }
    const contrast = FINE_SLIDERS.find((s) => s.key === 'contrast')!;
    expect(sliderText(contrast, 0.24)).toBe('+24');
    expect(sliderText(contrast, -0.5)).toBe('-50');
    expect(sliderText({ key: 'straighten', label: 'Enderezar', min: -15, max: 15, step: 0.1 }, 2.5)).toBe('2,5°');
  });
});
