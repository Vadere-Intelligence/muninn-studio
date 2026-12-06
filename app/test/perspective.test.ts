import { describe, expect, it } from 'vitest';
import { autoMessageKey, autoPatch, hasPerspective, perspectivePatch, perspectiveText, tidyPerspective, type PerspectiveEstimate } from '../src/lib/perspective';
import { patchLook, tidyLook } from '../src/lib/look';
import { copySettings, pasteSettings } from '../src/lib/pasteSettings';
import type { Clip, Project } from '../src/lib/types';

const est = (extra: Partial<PerspectiveEstimate> = {}): PerspectiveEstimate => ({ applicable: true, vertical: 0.35, straighten: 1.2, confidence: 0.8, verticalLines: 12, horizonLines: 3, horizonFound: false, reason: null, ...extra });

describe('perspective sliders', () => {
  it('drops the zero fields and everything when nothing is left', () => {
    expect(tidyPerspective(null)).toBeNull();
    expect(tidyPerspective({})).toBeNull();
    expect(tidyPerspective({ vertical: 0, horizontal: 0, distortion: 0 })).toBeNull();
    expect(tidyPerspective({ vertical: 0.3, horizontal: 0 })).toEqual({ vertical: 0.3 });
    expect(tidyPerspective({ vertical: Number.NaN, distortion: -0.2 })).toEqual({ distortion: -0.2 });
    expect(hasPerspective({ vertical: 0.004 })).toBe(false);
    expect(hasPerspective({ vertical: 0.4 })).toBe(true);
  });

  it('clamps to the slider range and rounds to two decimals', () => {
    expect(tidyPerspective({ vertical: 3, horizontal: -3, distortion: 0.12345 })).toEqual({ vertical: 1, horizontal: -1, distortion: 0.12 });
  });

  it('patches one slider and keeps the others', () => {
    const a = perspectivePatch(null, { vertical: 0.4 });
    expect(a).toEqual({ vertical: 0.4 });
    expect(perspectivePatch(a, { distortion: -0.3 })).toEqual({ vertical: 0.4, distortion: -0.3 });
    expect(perspectivePatch(a, { vertical: 0 })).toBeNull();
  });

  it('writes the slider values like the rest of the panel', () => {
    expect(perspectiveText(0.356)).toBe('+36');
    expect(perspectiveText(-0.2)).toBe('-20');
    expect(perspectiveText(0)).toBe('0');
  });
});

describe('the look keeps perspective only when it does something', () => {
  it('leaves old looks alone', () => {
    expect(tidyLook({ exposure: 0.2, straighten: 2 })).toEqual({ exposure: 0.2, straighten: 2 });
    expect(tidyLook({ perspective: { vertical: 0, horizontal: 0 } })).toBeNull();
    expect(tidyLook({ exposure: 0.2, perspective: null })).toEqual({ exposure: 0.2 });
  });

  it('keeps a real correction, tidied', () => {
    expect(tidyLook({ perspective: { vertical: 0.3, horizontal: 0 } })).toEqual({ perspective: { vertical: 0.3 } });
    expect(patchLook({ straighten: 1 }, { perspective: { distortion: 0.2 } })).toEqual({ straighten: 1, perspective: { distortion: 0.2 } });
  });
});

describe('«Automático»', () => {
  it('proposes the keystone and the roll, resets the crop and the horizontal slider and keeps the lens correction', () => {
    const patch = autoPatch({ perspective: { horizontal: 0.4, distortion: -0.2 }, crop: { x: 0.1, y: 0.1, w: 0.8, h: 0.8 } }, est());
    expect(patch).toEqual({ perspective: { vertical: 0.35, distortion: -0.2 }, straighten: 1.2, crop: null });
    const merged = patchLook({ perspective: { horizontal: 0.4, distortion: -0.2 }, crop: { x: 0.1, y: 0.1, w: 0.8, h: 0.8 } }, patch ?? {});
    expect(merged).toEqual({ perspective: { vertical: 0.35, distortion: -0.2 }, straighten: 1.2 });
  });

  it('proposes nothing when the detector had nothing', () => {
    expect(autoPatch(null, est({ applicable: false, reason: 'unsure', vertical: 0, straighten: 0 }))).toBeNull();
  });

  it('keeps the roll inside the straighten slider', () => {
    expect(autoPatch(null, est({ straighten: 30 }))?.straighten).toBe(15);
    expect(autoPatch(null, est({ straighten: -0.04 }))?.straighten).toBe(-0);
  });

  it('says what happened in one line', () => {
    expect(autoMessageKey(est())).toBe('inspector.perspective.foundKeystone');
    expect(autoMessageKey(est({ vertical: 0, horizonFound: true }))).toBe('inspector.perspective.foundRoll');
    expect(autoMessageKey(est({ applicable: false, reason: 'alreadyStraight' }))).toBe('inspector.perspective.alreadyStraight');
    expect(autoMessageKey(est({ applicable: false, reason: 'noLines' }))).toBe('inspector.perspective.noLines');
    expect(autoMessageKey(est({ applicable: false, reason: 'unsure' }))).toBe('inspector.perspective.unsure');
  });
});

describe('pasting settings', () => {
  const photo = (id: string, extra: Partial<Clip> = {}): Clip => ({ id, kind: 'photo', source: `/p/${id}.jpg`, sourceWidth: 4000, sourceHeight: 3000, duration: 4, fit: 'cover', transition: { name: 'fade', duration: 1 }, ...extra });
  const project = (clips: Clip[]): Project =>
    ({ version: 1, name: 'x', seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films: [{ id: 'f', name: 'x', tracks: { visual: clips, audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }] }) as unknown as Project;

  it('carries the keystone with the framing and never the subject of the background blur', () => {
    const source = photo('s', { look: { perspective: { vertical: 0.3 }, straighten: 1, backgroundBlur: { enabled: true, raster: { width: 2, height: 2, data: 'AP8A/w==' } } } });
    const snap = copySettings(source);
    expect(snap.frameLook).toEqual({ perspective: { vertical: 0.3 }, straighten: 1 });
    expect(JSON.stringify(snap)).not.toContain('backgroundBlur');
    const r = pasteSettings(project([source, photo('a')]), ['a'], snap, ['frame']);
    expect(r.project.films[0]!.tracks.visual.find((c) => c.id === 'a')!.look).toMatchObject({ perspective: { vertical: 0.3 }, straighten: 1 });
  });
});
