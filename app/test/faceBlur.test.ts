import { describe, expect, it } from 'vitest';
import { DEFAULT_FACE_BLUR, allTracks, faceAt, facesAtSecond, hiddenCount, isHidden, needsSearch, pickFace, setFaceBlur, specOf, toggleRemoved, togglePerson, withScope } from '../src/lib/faceBlur';
import type { Clip, FaceBlurSpec, FaceTrackData, Project } from '../src/lib/types';

const track = (id: string, personId: string, keys: [number, number, number][], manual = false): FaceTrackData => ({
  id,
  personId,
  manual,
  keys: keys.map(([t, x, y]) => ({ t, x, y, w: 0.1, h: 0.16 })),
});

const spec = (over: Partial<FaceBlurSpec> = {}): FaceBlurSpec => ({
  ...DEFAULT_FACE_BLUR,
  analysis: {
    version: 1,
    from: 0,
    seconds: 10,
    persons: [
      { id: 'p1', sightings: 20 },
      { id: 'p2', sightings: 8 },
    ],
    tracks: [
      track('t1', 'p1', [
        [0, 0.2, 0.4],
        [4, 0.6, 0.4],
      ]),
      track('t2', 'p2', [[1, 0.8, 0.5], [3, 0.8, 0.5]]),
    ],
  },
  ...over,
});

const clip = (over: Partial<Clip> = {}): Clip => ({ id: 'c1', kind: 'video', source: '/v.mp4', sourceWidth: 1920, sourceHeight: 1080, duration: 5, fit: 'cover', ...over });

describe('which faces are hidden', () => {
  it('hides everybody by default, minus what the user removed', () => {
    const s = spec();
    expect(allTracks(s).filter((t) => isHidden(s, t)).map((t) => t.id)).toEqual(['t1', 't2']);
    expect(hiddenCount(toggleRemoved(s, 't1'))).toBe(1);
  });

  it('«solo estas» hides the listed people and «todas menos estas» the others', () => {
    const only = spec({ scope: 'only', people: ['p2'] });
    expect(allTracks(only).filter((t) => isHidden(only, t)).map((t) => t.id)).toEqual(['t2']);
    const except = spec({ scope: 'except', people: ['p2'] });
    expect(allTracks(except).filter((t) => isHidden(except, t)).map((t) => t.id)).toEqual(['t1']);
  });

  it('a region added by hand is always hidden unless removed, whatever the scope', () => {
    const manual = track('m1', 'm1', [[2, 0.5, 0.5]], true);
    const s = spec({ scope: 'only', people: [], manual: [manual] });
    expect(allTracks(s).filter((t) => isHidden(s, t)).map((t) => t.id)).toEqual(['m1']);
    expect(isHidden(toggleRemoved(s, 'm1'), manual)).toBe(false);
  });

  it('removing twice puts the face back', () => {
    const s = toggleRemoved(toggleRemoved(spec(), 't1'), 't1');
    expect(s.removed).toEqual([]);
  });
});

describe('people', () => {
  it('toggles a person in the list', () => {
    const s = togglePerson(spec({ scope: 'only' }), 'p1');
    expect(s.people).toEqual(['p1']);
    expect(togglePerson(s, 'p1').people).toEqual([]);
  });

  it('«solo estas» starts with everybody so it does not begin by hiding nobody; «todas menos estas» starts with nobody', () => {
    expect(withScope(spec(), 'only').people).toEqual(['p1', 'p2']);
    expect(withScope(spec(), 'except').people).toEqual([]);
    expect(withScope(spec({ scope: 'only', people: ['p2'] }), 'except').people).toEqual(['p2']);
  });
});

describe('faces over time', () => {
  it('interpolates between keys and is absent outside the track', () => {
    const t = track('t1', 'p1', [
      [0, 0.2, 0.4],
      [4, 0.6, 0.4],
    ]);
    expect(faceAt(t, 2)?.x).toBeCloseTo(0.4, 6);
    expect(faceAt(t, -0.05)?.x).toBeCloseTo(0.2, 6);
    expect(faceAt(t, 4.5)).toBeNull();
    expect(faceAt(t, -1)).toBeNull();
  });

  it('lists the faces of a moment with their state', () => {
    const shown = facesAtSecond(spec({ removed: ['t2'] }), 2);
    expect(shown.map((s) => [s.track.id, s.hidden])).toEqual([
      ['t1', true],
      ['t2', false],
    ]);
  });

  it('picks the smallest face under the click', () => {
    const shown = facesAtSecond(spec(), 2);
    expect(pickFace(shown, 0.4, 0.4)).toBe(0);
    expect(pickFace(shown, 0.8, 0.5)).toBe(1);
    expect(pickFace(shown, 0.1, 0.9)).toBe(-1);
  });
});

describe('project edits', () => {
  it('needs a new search when it has none or the scene was trimmed past what was searched', () => {
    expect(needsSearch(clip(), 5)).toBe(false);
    expect(needsSearch(clip({ faceBlur: { ...DEFAULT_FACE_BLUR } }), 5)).toBe(true);
    expect(needsSearch(clip({ faceBlur: spec(), in: 2 }), 5)).toBe(false);
    expect(needsSearch(clip({ faceBlur: spec(), in: 8 }), 5)).toBe(true);
    expect(needsSearch(clip({ kind: 'photo', faceBlur: spec() }), 5)).toBe(false);
    expect(needsSearch(clip({ faceBlur: spec({ enabled: false }), in: 8 }), 5)).toBe(false);
  });

  it('sets and clears the blur of one scene', () => {
    const project = { films: [{ tracks: { visual: [clip(), clip({ id: 'c2' })] } }] } as unknown as Project;
    const next = setFaceBlur(project, 'c2', specOf(clip()));
    expect(next.films[0]!.tracks.visual[1]!.faceBlur?.enabled).toBe(true);
    expect(next.films[0]!.tracks.visual[0]!.faceBlur).toBeUndefined();
    expect(setFaceBlur(next, 'c2', null).films[0]!.tracks.visual[1]!.faceBlur).toBeNull();
  });
});
