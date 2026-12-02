import { describe, expect, it } from 'vitest';
import { removeClips } from '../src/lib/edit';
import { addOverlay, boxFractions, collageSources, fileName, overlayLabel, overlays, overlayStartSeconds, patchMotion, patchOverlay, removeOverlay, reorderOverlay, snapCentre, startAt, type OverlayItem } from '../src/lib/overlay';
import type { Clip, Project } from '../src/lib/types';

const clip = (id: string, kind: Clip['kind'] = 'photo'): Clip => ({ id, kind, source: kind === 'collage' ? '' : `/p/${id}.jpg`, sourceWidth: 1, sourceHeight: 1, duration: 4, fit: 'cover' });
const project = (): Project => ({
  version: 1, name: 'x', seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
  films: [{ id: 'f', name: 'x', tracks: { visual: [clip('a'), clip('b'), clip('c')], audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }],
});
const item = (id: string, extra: Partial<OverlayItem> = {}): OverlayItem => ({
  id, kind: 'photo', source: '/pics/Gato.png', sourceWidth: 800, sourceHeight: 600, in: 0, hdr: false, anchor: 'clip', clipId: 'b', start: 1, duration: 3,
  x: 0.5, y: 0.5, width: 0.3, aspect: 0, rotation: 0, opacity: 1, fit: 'cover', focusX: 0.5, focusY: 0.5, zoom: 1, radius: 0,
  mask: { shape: 'none', feather: 0 }, border: 0, borderColor: '#ffffff', shadow: 0, key: { mode: 'none', color: '#00ff00', tolerance: 0.35, softness: 0.15, spill: 0.5, invert: false },
  blend: 'normal', animation: { in: 'fade', inSeconds: 0.5, out: 'fade', outSeconds: 0.4, emphasis: 'none' }, ...extra,
});
const starts = new Map([['a', 0], ['b', 4], ['c', 8]]);

describe('overlay edits', () => {
  it('adds, changes, reorders and removes', () => {
    let p = addOverlay(project(), item('o1'));
    p = addOverlay(p, item('o2'));
    expect(overlays(p.films[0]!).map((o) => o.id)).toEqual(['o1', 'o2']);
    p = patchOverlay(p, 'o1', { x: 0.2, mask: { shape: 'heart', feather: 0 } });
    expect(overlays(p.films[0]!)[0]).toMatchObject({ x: 0.2, mask: { shape: 'heart' } });
    p = reorderOverlay(p, 'o1', 1);
    expect(overlays(p.films[0]!).map((o) => o.id)).toEqual(['o2', 'o1']);
    expect(overlays(reorderOverlay(p, 'o2', -1).films[0]!).map((o) => o.id)).toEqual(['o2', 'o1']);
    p = removeOverlay(p, 'o2');
    expect(overlays(p.films[0]!).map((o) => o.id)).toEqual(['o1']);
  });

  it('never mutates the project it was given', () => {
    const before = project();
    const after = addOverlay(before, item('o1'));
    expect(overlays(before.films[0]!)).toHaveLength(0);
    expect(after).not.toBe(before);
  });

  it('a film from before the overlay layer has none', () => {
    expect(overlays(project().films[0]!)).toEqual([]);
  });

  it('keeps or clears the end of a movement', () => {
    const a = item('o1');
    expect(patchMotion(a, { x: 0.9 })).toEqual({ easing: 'ease-in-out', x: 0.9 });
    expect(patchMotion({ ...a, motion: { easing: 'linear', x: 0.1 } }, { y: 0.3 })).toEqual({ easing: 'linear', x: 0.1, y: 0.3 });
    expect(patchMotion(a, null)).toBeNull();
  });

  it('removing a collage scene does not put it in the "left out" list', () => {
    const p = project();
    const withCollage: Project = { ...p, films: [{ ...p.films[0]!, tracks: { ...p.films[0]!.tracks, visual: [...p.films[0]!.tracks.visual, clip('k', 'collage')] } }] };
    const result = removeClips(withCollage, ['k']);
    expect(result.films[0]!.excluded).toHaveLength(0);
    expect(result.films[0]!.tracks.visual).toHaveLength(3);
  });
});

describe('overlay timing', () => {
  const film = project().films[0]!;

  it('starts where its scene starts, or at a fixed time, or counted from the end', () => {
    expect(overlayStartSeconds(item('o'), film, starts, 12)).toBe(5);
    expect(overlayStartSeconds(item('o', { anchor: 'time', start: 2.5 }), film, starts, 12)).toBe(2.5);
    expect(overlayStartSeconds(item('o', { anchor: 'end', start: 0, duration: 3 }), film, starts, 12)).toBe(9);
    expect(overlayStartSeconds(item('o', { clipId: 'gone' }), film, starts, 12)).toBeNull();
  });

  it('re-anchors a moved bar to the scene it falls on', () => {
    expect(startAt(item('o'), 6.1, film, starts)).toEqual({ anchor: 'clip', clipId: 'b', start: 2.1 });
    expect(startAt(item('o', { anchor: 'time' }), 6.1, film, starts)).toEqual({ anchor: 'time', clipId: null, start: 6.1 });
    expect(startAt(item('o', { anchor: 'end', start: -1 }), 3, film, starts)).toEqual({ anchor: 'time', clipId: null, start: 3 });
  });
});

describe('snapping', () => {
  const frame = { width: 1920, height: 1080 };
  it('sticks to the centre lines and shows the guide', () => {
    const s = snapCentre(0.505, 0.493, 0.1, 0.1, frame);
    expect(s.x).toBe(0.5);
    expect(s.y).toBe(0.5);
    expect(s.guideX).toBe(0.5);
    expect(s.guideY).toBe(0.5);
  });

  it('sticks the edges of the box to the safe area', () => {
    const s = snapCentre(0.8, 0.5, 0.1, 0.1, frame);
    // safe right edge in 16:9 is 0.94: the box (half width 0.1) rests against it at a centre of 0.84
    const near = snapCentre(0.835, 0.4, 0.1, 0.1, frame);
    expect(near.x).toBeCloseTo(0.84);
    expect(near.guideX).toBeCloseTo(0.94);
    expect(s.guideX).toBeUndefined();
  });

  it('leaves it alone when nothing is near', () => {
    const s = snapCentre(0.43, 0.77, 0.05, 0.05, frame);
    expect(s).toMatchObject({ x: 0.43, y: 0.77 });
    expect(s.guideX).toBeUndefined();
  });
});

describe('geometry and names', () => {
  it('gives the box in fractions of the frame, with the movement end on request', () => {
    const o = item('o', { x: 0.25, y: 0.75, width: 0.2, aspect: 1, motion: { easing: 'linear', x: 0.8 } });
    const start = boxFractions(o, { width: 1000, height: 500 });
    const end = boxFractions(o, { width: 1000, height: 500 }, true);
    expect(start.cx).toBeCloseTo(0.25);
    expect(start.w).toBeCloseTo(0.2);
    expect(start.h).toBeCloseTo(0.4);
    expect(end.cx).toBeCloseTo(0.8);
    expect(end.cy).toBeCloseTo(0.75);
  });

  it('names things in Spanish', () => {
    expect(overlayLabel(item('o'))).toBe('Foto encima');
    expect(overlayLabel(item('o', { kind: 'video' }))).toBe('Vídeo encima');
    expect(overlayLabel(item('o', { kind: 'sticker' }))).toBe('Pegatina');
    expect(overlayLabel(item('o', { role: 'logo' }))).toBe('Logotipo');
    expect(fileName('/a/b/c.png')).toBe('c.png');
  });
});

describe('collage sources', () => {
  it('uses the picked photo scenes, or the one on screen', () => {
    const film = project().films[0]!;
    expect(collageSources(film, ['b', 'c'], 'a')).toEqual(['b', 'c']);
    expect(collageSources(film, [], 'c')).toEqual(['c']);
    expect(collageSources(film, [], 'intro')).toEqual(['a']);
    expect(collageSources({ ...film, tracks: { ...film.tracks, visual: [] } }, [], null)).toEqual([]);
  });
});
