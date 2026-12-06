import { describe, expect, it } from 'vitest';
import {
  clipSeconds,
  hasMotionPhotos,
  isMotionPhoto,
  minVisibleSeconds,
  motionModeOf,
  motionStillReason,
  setFilmMotionMode,
  setMotionMode,
  setMotionSound,
  setMotionStabilize,
} from '../src/lib/motion';
import type { Clip, MotionSpec, Project } from '../src/lib/types';

const spec = (extra: Partial<MotionSpec> = {}): MotionSpec => ({
  kind: 'samsung',
  offset: 100,
  length: 5000,
  keyTime: 2.9,
  seconds: 3,
  hasAudio: true,
  width: 1440,
  height: 1080,
  fps: 30,
  sound: false,
  volume: 1,
  stabilize: false,
  ...extra,
});
const photo = (id: string, motion?: MotionSpec | null): Clip => ({ id, kind: 'photo', source: `/p/${id}.jpg`, sourceWidth: 4000, sourceHeight: 3000, duration: 5, fit: 'cover', motion });
const project = (clips: Clip[]): Project => ({
  version: 1,
  name: 'x',
  seed: 1,
  style: 'soft',
  output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
  films: [{ id: 'f', name: 'x', tracks: { visual: clips, audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }],
});
const film = (p: Project) => p.films[0]!;

describe('motion photos', () => {
  it('only a photo with a clip is a motion photo', () => {
    expect(isMotionPhoto(photo('a', spec()))).toBe(true);
    expect(isMotionPhoto(photo('b'))).toBe(false);
    expect(isMotionPhoto({ ...photo('c', spec()), kind: 'video' })).toBe(false);
    expect(hasMotionPhotos(film(project([photo('b')])))).toBe(false);
    expect(hasMotionPhotos(film(project([photo('b'), photo('a', spec())])))).toBe(true);
  });

  it('the effective mode is the scene, then the film, then still', () => {
    const p = project([photo('a', spec()), photo('b', spec({ mode: 'motion' })), photo('c')]);
    const [a, b, c] = film(p).tracks.visual as [Clip, Clip, Clip];
    expect(motionModeOf(film(p), a)).toBe('still');
    expect(motionModeOf(film(setFilmMotionMode(p, 'motion-still')), a)).toBe('motion-still');
    expect(motionModeOf(film(setFilmMotionMode(p, 'motion-still')), b)).toBe('motion');
    expect(motionModeOf(film(setFilmMotionMode(p, 'motion')), c)).toBe('still');
  });

  it('a photo with edits that only live on the still frame stays a still', () => {
    const p = setFilmMotionMode(project([photo('a', spec({ mode: 'motion' }))]), 'motion');
    const base = film(p).tracks.visual[0] as Clip;
    expect(motionStillReason(base)).toBeNull();
    expect(motionModeOf(film(p), base)).toBe('motion');
    const face = { enabled: true, style: 'blur', strength: 1, margin: 0.3, scope: 'all', people: [], removed: [], manual: [] } as unknown as Clip['faceBlur'];
    const cases: [string, Partial<Clip>][] = [
      ['faceBlur', { faceBlur: face }],
      ['erase', { look: { erase: [{ id: 'e', maskWidth: 4, maskHeight: 4, mask: '1,2' }] } }],
      ['spots', { look: { spots: [{ id: 's', kind: 'heal', points: [{ x: 0.5, y: 0.5 }], radius: 0.01 }] } }],
      ['portrait', { look: { portrait: { enabled: true } } }],
      ['backgroundBlur', { look: { backgroundBlur: { enabled: true } } }],
      ['aiMask', { look: { masks: [{ id: 'm', kind: 'subject', raster: { width: 2, height: 2, data: 'AAAA' } }] } }],
    ];
    for (const [reason, extra] of cases) {
      const clip = { ...base, ...extra } as Clip;
      expect(motionStillReason(clip)).toBe(reason);
      expect(motionModeOf(film(p), clip)).toBe('still');
    }
    // switched off or empty edits do not count
    const off = { ...base, faceBlur: { ...face!, enabled: false }, look: { erase: [{ id: 'e', enabled: false, maskWidth: 4, maskHeight: 4, mask: '1,2' }], portrait: { enabled: false } } } as Clip;
    expect(motionStillReason(off)).toBeNull();
  });

  it('a scene can go back to following the film', () => {
    let p = project([photo('a', spec())]);
    p = setMotionMode(p, ['a'], 'motion');
    expect(film(p).tracks.visual[0]!.motion?.mode).toBe('motion');
    p = setMotionMode(p, ['a'], null);
    expect(film(p).tracks.visual[0]!.motion?.mode).toBeNull();
  });

  it('a mode change leaves photos without a clip alone', () => {
    const p = setMotionMode(project([photo('a', spec()), photo('b')]), ['a', 'b'], 'motion');
    expect(film(p).tracks.visual[1]!.motion).toBeUndefined();
  });

  it('the film choice still is stored as null', () => {
    expect(film(setFilmMotionMode(project([]), 'still')).motionPhotos).toBeNull();
    expect(film(setFilmMotionMode(project([]), 'motion')).motionPhotos).toBe('motion');
  });

  it('the shortest scene follows the backend rules', () => {
    const f = (p: Project) => film(p);
    const at = (s: Partial<MotionSpec>, mode: 'motion' | 'motion-still'): number => {
      const p = project([photo('a', spec({ ...s, mode }))]);
      return minVisibleSeconds(f(p), f(p).tracks.visual[0]!);
    };
    expect(minVisibleSeconds(film(project([photo('a', spec())])), photo('a', spec()))).toBe(0);
    expect(at({ seconds: 3, keyTime: 2.9 }, 'motion')).toBe(3);
    expect(at({ seconds: 5, keyTime: 2.9 }, 'motion')).toBe(3);
    expect(at({ seconds: 2, keyTime: 1.5 }, 'motion')).toBe(2);
    expect(at({ seconds: 3, keyTime: 2.9 }, 'motion-still')).toBeCloseTo(3.7);
    expect(at({ seconds: 3, keyTime: 1.5 }, 'motion-still')).toBeCloseTo(2.3);
    expect(at({ seconds: 3, keyTime: 0.5 }, 'motion-still')).toBeCloseTo(3.8);
    expect(at({ seconds: 3, keyTime: -1 }, 'motion-still')).toBeCloseTo(3.8);
    expect(at({ seconds: 6, keyTime: 5 }, 'motion-still')).toBeCloseTo(3.8);
    expect(at({ seconds: 2, keyTime: 3 }, 'motion-still')).toBeCloseTo(2.8);
    expect(clipSeconds(spec(), 'still')).toBe(0);
  });

  it('keeping the sound adds the original track once', () => {
    let p = project([photo('a', spec()), photo('b', spec())]);
    p = setMotionSound(p, ['a'], { sound: true });
    expect(film(p).tracks.audio.filter((t) => t.kind === 'original')).toHaveLength(1);
    expect(film(p).tracks.audio[0]).toMatchObject({ id: 'original', kind: 'original', volume: 1 });
    p = setMotionSound(p, ['b'], { sound: true, volume: 0.4 });
    expect(film(p).tracks.audio).toHaveLength(1);
    expect(film(p).tracks.visual[1]!.motion).toMatchObject({ sound: true, volume: 0.4 });
    expect(film(p).tracks.visual[0]!.motion?.volume).toBe(1);
  });

  it('switching the sound off or changing the level does not add a track', () => {
    let p = setMotionSound(project([photo('a', spec())]), ['a'], { volume: 0.5 });
    p = setMotionSound(p, ['a'], { sound: false });
    expect(film(p).tracks.audio).toHaveLength(0);
  });

  it('the stabiliser is switched per scene', () => {
    const p = setMotionStabilize(project([photo('a', spec()), photo('b', spec())]), ['b'], true);
    expect(film(p).tracks.visual.map((c) => c.motion?.stabilize)).toEqual([false, true]);
  });
});
