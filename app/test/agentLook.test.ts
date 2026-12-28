import type { Look } from 'muninn-renderer';
import { describe, expect, it } from 'vitest';
import { READS } from '../src/agent/rules';
import { setMaskAdjust, newMask, updateMask } from '../src/lib/develop';
import { applyLookChange, patchLook, setClipLooks, setFilmLook } from '../src/lib/look';
import { aspectCrop, chooseEffect, chooseFilter, turnPicture } from '../src/lib/lookChoices';
import { copySettings, pasteSettings } from '../src/lib/pasteSettings';
import { recordRetouches } from '../src/lib/retouchHistory';
import { clip, clipOf, project, refusal, run } from './agentFilm';

const raster = { width: 2, height: 2, data: '0,4' };
const look = (p: ReturnType<typeof project>, id = 'a'): Look | null => clipOf(p, id).look ?? null;

describe('look.set', () => {
  it('leaves one photo as the panel does with the same values', () => {
    const p = project([clip('a', { look: { warmth: 0.2, preset: 'cine', intensity: 0.4 } })]);
    const { project: next, step } = run('look.set', p, { scenes: ['a'], filter: 'retro', exposure: 0.5, contrast: 0, vignette: 0.3, imageEffect: 'none' });
    let own = look(p);
    for (const patch of [chooseFilter(own, 'retro', 'clip'), { exposure: 0.5, contrast: 0, vignette: 0.3 }, chooseEffect(null, 'clip')]) {
      own = patchLook(own, patch);
    }
    expect(next).toEqual(setClipLooks(p, ['a'], () => own));
    expect(look(next)).toEqual({ warmth: 0.2, preset: 'retro', intensity: 0.4, exposure: 0.5, vignette: 0.3, fx: 'none' });
    expect(step).toEqual({ kind: 'none' });
  });

  it('changes several scenes as the panel does with a selection: each keeps the rest of its look', () => {
    const p = project([clip('a', { look: { warmth: 0.2 } }), clip('b', { kind: 'video', look: { tint: 0.1, redEye: [{ x: 0, y: 0, r: 0.1 }] } }), clip('c')]);
    const { project: next } = run('look.set', p, { scenes: ['a', 'b'], saturation: -1 });
    const first = look(p);
    expect(next).toEqual(setClipLooks(p, ['a', 'b'], (own) => applyLookChange(own, first, patchLook(first, { saturation: -1 }))));
    expect(look(next, 'c')).toBeNull();
  });

  it('a scene named twice is changed once', () => {
    const p = project([clip('a'), clip('b')]);
    expect(look(run('look.set', p, { scenes: ['a', 'a'], turn: 'right' }).project)).toEqual({ rotate: 90 });
  });

  it('changes the whole film, where «none» is nothing', () => {
    const p = project([clip('a')], { look: { preset: 'cine', grain: 0.2 } });
    expect(run('look.set', p, { wholeFilm: true, filter: 'none' }).project).toEqual(setFilmLook(p, { grain: 0.2 }));
    expect(refusal(() => run('look.set', p, { wholeFilm: true, crop: { x: 0, y: 0, w: 0.5, h: 0.5 } }))).toBe('not-for-the-film');
    expect(refusal(() => run('look.set', p, { wholeFilm: true, scenes: ['a'] }))).toBe('scenes-or-film');
    expect(refusal(() => run('look.set', p, {}))).toBe('scenes-or-film');
  });

  it('turns, crops and gives back the whole picture', () => {
    const p = project([clip('a', { look: { crop: { x: 0.1, y: 0.1, w: 0.5, h: 0.5 } } })]);
    const turned = run('look.set', p, { scenes: ['a'], turn: 'left' }).project;
    expect(look(turned)).toEqual(patchLook(look(p), turnPicture(look(p), 270)));
    const square = run('look.set', turned, { scenes: ['a'], cropRatio: '1:1' }).project;
    expect(look(square)!.crop).toEqual(aspectCrop(1, 2 / 3));
    expect(look(run('look.set', square, { scenes: ['a'], reset: ['crop'] }).project)).toBeNull();
    expect(refusal(() => run('look.set', p, { scenes: ['a'], crop: { x: 0.6, y: 0, w: 0.5, h: 1 } }))).toBe('outside-picture');
  });

  it('curves, colours and wheels are cleaned by the functions of the panel', () => {
    const p = project([clip('a', { look: { hsl: { blue: { s: 0.5 } } } })]);
    const { project: next } = run('look.set', p, {
      scenes: ['a'],
      curve: { master: [{ x: 0, y: 0 }, { x: 0.25, y: 0.2 }, { x: 1, y: 1 }], red: [{ x: 0, y: 0 }, { x: 1, y: 1 }] },
      mixer: { blue: { luminance: -0.2 }, red: { hue: 0 } },
      wheels: { shadows: { hue: 220, saturation: 0.3 }, balance: 0.2 },
    });
    expect(look(next)).toEqual({ curve: { master: [{ x: 0, y: 0 }, { x: 0.25, y: 0.2 }, { x: 1, y: 1 }] }, hsl: { blue: { s: 0.5, l: -0.2 } }, grading: { shadows: { hue: 220, sat: 0.3, lum: 0 }, balance: 0.2 } });
    expect(look(run('look.set', next, { scenes: ['a'], reset: ['all'] }).project)).toBeNull();
  });

  it.each([
    ['unknown-choice', { filter: 'sepiaa' }],
    ['unknown-choice', { imageEffect: 'nothing-like-it' }],
    ['nothing-to-adjust', { intensity: 0.5 }],
    ['nothing-to-adjust', { leakAmount: 0.5 }],
    ['nothing-to-adjust', { frame: { size: 0.5 } }],
    ['nothing-to-adjust', { lutIntensity: 0.5 }],
    ['nothing-to-adjust', { restoreAmount: 0.5 }],
    ['nothing-to-adjust', { artStyleAmount: 0.5 }],
  ])('says %s for %j', (code, args) => {
    expect(refusal(() => run('look.set', project([clip('a')]), { scenes: ['a'], ...args }))).toBe(code);
  });

  it('refuses scenes that are not there or cannot have it', () => {
    const p = project([clip('a', { kind: 'video' }), clip('m', { kind: 'map' })]);
    expect(refusal(() => run('look.set', p, { scenes: ['z'], exposure: 1 }))).toBe('no-scene');
    expect(refusal(() => run('look.set', p, { scenes: ['m'], exposure: 1 }))).toBe('photo-or-video-only');
    expect(refusal(() => run('look.set', p, { scenes: ['a'], reset: ['red-eye'] }))).toBe('not-for-a-video');
  });
});

describe('local adjustments', () => {
  it('a mask is the one the panel makes, with the shape and the change asked for', () => {
    const p = project([clip('a')]);
    const { project: next } = run('look.mask_add', p, { scene: 'a', kind: 'radial', center: { x: 0.3, y: 0.4 }, radius: { x: 0.1, y: 0.2 }, adjust: { warmth: 0.5 } });
    const made = { ...newMask('radial', null), adjust: { warmth: 0.5 } };
    expect(look(next)).toEqual(patchLook(null, { masks: updateMask([made], made.id, { cx: 0.3, cy: 0.4, rx: 0.1, ry: 0.2 }) }));

    const changed = run('look.mask_set', next, { scene: 'a', mask: 1, adjust: { exposure: 1 }, enabled: false }).project;
    expect(look(changed)!.masks).toEqual(updateMask(setMaskAdjust(look(next)!.masks, made.id, 'exposure', 1), made.id, { enabled: false }));
    expect(look(run('look.mask_remove', changed, { scene: 'a', mask: 1 }).project)).toBeNull();
    expect(refusal(() => run('look.mask_remove', changed, { scene: 'a', mask: 2 }))).toBe('no-item');
    expect(refusal(() => run('look.mask_set', next, { scene: 'a', mask: 1, from: { x: 0, y: 0 } }))).toBe('not-for-this-mask');
  });

  it('a brush passes over the points that add nothing, and needs strokes', () => {
    const p = project([clip('a')]);
    const points = [{ x: 0.1, y: 0.1 }, { x: 0.1001, y: 0.1 }, { x: 0.5, y: 0.5 }];
    const [mask] = look(run('look.mask_add', p, { scene: 'a', kind: 'brush', strokes: [{ points, size: 0.2 }] }).project)!.masks!;
    expect(mask!.strokes![0]).toMatchObject({ size: 0.2, feather: 0.6, points: [points[0], points[2]] });
    expect(refusal(() => run('look.mask_add', p, { scene: 'a', kind: 'brush' }))).toBe('needs-strokes');
  });

  it('there are eight at most', () => {
    let p = project([clip('a')]);
    for (let i = 0; i < 8; i++) {
      p = run('look.mask_add', p, { scene: 'a', kind: 'linear' }).project;
    }
    expect(refusal(() => run('look.mask_add', p, { scene: 'a', kind: 'linear' }))).toBe('too-many');
  });

  it('the silhouette of the AI serves for the blur of the background too, and never travels', () => {
    const p = project([clip('a'), clip('b')]);
    const masked = run('look.mask_add', p, { scene: 'a', kind: 'subject', raster }).project;
    const blurred = run('look.background_blur', masked, { scene: 'a', enabled: true, amount: 0.8 }).project;
    expect(look(blurred)!.backgroundBlur).toEqual({ enabled: true, amount: 0.8, raster });
    expect(look(run('look.background_blur', blurred, { scene: 'a', enabled: false }).project)!.backgroundBlur).toBeUndefined();
    const pasted = run('look.paste', blurred, { from: 'a', to: ['b'], parts: ['look'] }).project;
    expect(look(pasted, 'b')).toBeNull();
  });
});

describe('retouching', () => {
  it('spots are thinned strokes; a clone needs where from', () => {
    const p = project([clip('a')]);
    const { project: next } = run('look.retouch_add', p, { scene: 'a', strokes: [{ kind: 'heal', points: [{ x: 0.5, y: 0.5 }] }, { kind: 'clone', points: [{ x: 0.2, y: 0.2 }], source: { x: 0.4, y: 0.4 }, radius: 0.02, opacity: 0.5 }] });
    expect(look(next)!.spots).toMatchObject([{ kind: 'heal', radius: 0.012, source: null, feather: null, opacity: null }, { kind: 'clone', source: { x: 0.4, y: 0.4 }, opacity: 0.5 }]);
    expect(refusal(() => run('look.retouch_add', p, { scene: 'a', strokes: [{ kind: 'clone', points: [{ x: 0, y: 0 }] }] }))).toBe('needs-source');
    const off = run('look.retouch_change', next, { scene: 'a', items: [1], change: 'off' }).project;
    expect(look(off)!.spots!.map((s) => s.enabled ?? null)).toEqual([false, null]);
    expect(look(run('look.retouch_change', off, { scene: 'a', items: [1, 2], change: 'remove' }).project)).toBeNull();
  });

  it('a mark near a detected eye goes to it; the ones found replace the others', () => {
    const p = project([clip('a')]);
    const eyes = [{ x: 0.4, y: 0.4, r: 0.02, red: true }];
    const marked = run('look.red_eye', p, { scene: 'a', marks: [{ x: 0.41, y: 0.4, radius: 0.012 }, { x: 0.9, y: 0.9, radius: 0.012 }], eyes }).project;
    expect(look(marked)!.redEye).toEqual([{ x: 0.4, y: 0.4, r: 0.02 }, { x: 0.9, y: 0.9, r: 0.012 }]);
    expect(look(run('look.red_eye', marked, { scene: 'a', found: [{ x: 0.4, y: 0.4, r: 0.02 }] }).project)!.redEye).toHaveLength(1);
    const many = Array.from({ length: 16 }, (_, i) => ({ x: i / 16, y: 0, radius: 0.01 }));
    expect(refusal(() => run('look.red_eye', marked, { scene: 'a', marks: many }))).toBe('too-many');
  });

  it('chooses the faces of a portrait by their number, wherever they end up being counted', () => {
    const p = project([clip('a')]);
    const found = [0, 1, 2].map((index) => ({ index, x: index * 0.3, y: 0, w: 0.2, h: 0.2 }));
    const one = run('look.portrait', p, { scene: 'a', faces: [2], found, amount: 0.9 }).project;
    expect(look(one)!.portrait).toEqual({ enabled: true, amount: 0.9, centers: [{ x: 0.4, y: 0.1 }] });
    expect(look(run('look.portrait', one, { scene: 'a', faces: [1, 2, 3], found }).project)!.portrait).toEqual({ enabled: true, amount: 0.9 });
    expect(refusal(() => run('look.portrait', p, { scene: 'a', faces: [4], found }))).toBe('no-face');
    expect(look(run('look.portrait', one, { scene: 'a', enabled: false }).project)).toBeNull();
  });

  it('a removal keeps how it was chosen', () => {
    const p = project([clip('a')]);
    const { project: next } = run('look.erase', p, { scene: 'a', selection: { points: [{ x: 0.5, y: 0.5, add: true }], box: null, strokes: [] }, mask: { width: 4, height: 4, mask: '0,16' }, grow: 6, quality: 'high', seed: 2 });
    expect(look(next)!.erase).toMatchObject([{ mask: '0,16', grow: null, points: [{ x: 0.5, y: 0.5 }], strokes: null, quality: 'high', seed: 2 }]);
    expect(refusal(() => run('look.erase_change', next, { scene: 'a', items: [2], change: 'off' }))).toBe('no-item');
  });
});

describe('copying and the history', () => {
  it('pastes what «Pegar ajustes» pastes', () => {
    const p = project([clip('a', { look: { exposure: 1, vignette: 0.4 }, transition: { name: 'wipe', duration: 1 } }), clip('b', { look: { redEye: [{ x: 0, y: 0, r: 0.1 }] } }), clip('c')]);
    const all = run('look.paste', p, { from: 'a', to: ['b', 'c'] });
    expect(all.project).toEqual(pasteSettings(p, ['b', 'c'], copySettings(clipOf(p, 'a')), ['look', 'frame', 'effects', 'transition']).project);
    expect(all.step).toEqual({ kind: 'update' });
    expect(run('look.paste', p, { from: 'a', to: ['b'], parts: ['look'] }).step).toEqual({ kind: 'none' });
    expect(run('look.paste', p, { from: 'a', to: ['a'] }).project).toBe(p);
    expect(refusal(() => run('look.paste', project([clip('v', { kind: 'video' }), clip('b')]), { from: 'v', to: ['b'], parts: ['look'] }))).toBe('nothing-to-copy');
  });

  it('every change is a step, and the photo goes to any of them', () => {
    let p = project([clip('a')]);
    for (const args of [{ exposure: 0.5 }, { filter: 'cine' }, { vignette: 0.5 }]) {
      p = recordRetouches(p, run('look.set', p, { scenes: ['a'], ...args }).project);
    }
    const view = READS['look.view']!(p, { scene: 'a' }) as { history: { applied: number; steps: { step: number }[] } };
    expect(view.history).toMatchObject({ applied: 3, steps: [{ step: 1 }, { step: 2 }, { step: 3 }] });
    const back = run('look.history', p, { scene: 'a', goTo: 1 }).project;
    expect(look(back)).toEqual({ exposure: 0.5 });
    expect(recordRetouches(p, back)).toBe(back);
    expect(look(run('look.history', back, { scene: 'a', goTo: 3 }).project)).toEqual(look(p));
    expect(look(run('look.history', p, { scene: 'a', remove: 2 }).project)).toEqual({ exposure: 0.5, vignette: 0.5 });
    expect(refusal(() => run('look.history', p, { scene: 'a', goTo: 4 }))).toBe('no-step');
    expect(refusal(() => run('look.history', p, { scene: 'a' }))).toBe('one-of');
  });

  it('takes a film the engine changed, or none when it is the same', () => {
    const p = project([clip('a')]);
    expect(run('look.adopt', p, { view: structuredClone(p) }).project).toBe(p);
    const other = project([clip('a', { look: { exposure: 1 } })]);
    expect(run('look.adopt', p, { view: other }).project).toBe(other);
  });
});

it('the options have what look.set accepts, with names', () => {
  const o = READS['look.options']!(null, {}) as Record<string, { id: string; name: string }[]>;
  const p = project([clip('a')]);
  for (const f of o.filters!) {
    expect(refusal(() => run('look.set', p, { scenes: ['a'], filter: f.id }))).toBe('accepted');
  }
  for (const x of o.imageEffects!) {
    expect(refusal(() => run('look.set', p, { scenes: ['a'], imageEffect: x.id }))).toBe('accepted');
    expect(x.name).toBeTruthy();
  }
});
