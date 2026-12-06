import { describe, expect, it } from 'vitest';
import {
  canSeparate,
  clampLevel,
  isIdentity,
  MAX_LEVEL,
  presetOf,
  SEPARATION_PRESETS,
  separationKey,
  separationOf,
  separationRange,
  setSeparation,
  wantsSeparation,
  withLevel,
} from '../src/lib/soundSeparation';
import type { Clip, Project } from '../src/lib/types';

const clip = (id: string, extra: Partial<Clip> = {}): Clip => ({ id, kind: 'video', source: `/m/${id}.mp4`, sourceWidth: 1920, sourceHeight: 1080, duration: 4, fit: 'cover', hasAudio: true, ...extra });
const project = (clips: Clip[] = [clip('a'), clip('b')]): Project => ({ version: 1, films: [{ id: 'f', name: 'f', tracks: { visual: clips, audio: [] }, chapters: [], timing: {}, excluded: [] }] }) as unknown as Project;
const visual = (p: Project, id: string): Clip => p.films[0]!.tracks.visual.find((c) => c.id === id)!;

describe('levels of «Separar sonido»', () => {
  it('a scene without the field is at 100 / 100 / 100 and is not processed', () => {
    const c = clip('a');
    expect(separationOf(c)).toEqual({ voices: 1, music: 1, noise: 1 });
    expect(isIdentity(separationOf(c))).toBe(true);
    expect(wantsSeparation(c)).toBe(false);
  });

  it('keeps every level between 0 and 150 % in whole percent points', () => {
    expect(clampLevel(2)).toBe(MAX_LEVEL);
    expect(clampLevel(-0.3)).toBe(0);
    expect(clampLevel(0.456)).toBeCloseTo(0.46, 5);
    expect(clampLevel(Number.NaN)).toBe(1);
    expect(clampLevel(undefined)).toBe(1);
  });

  it('the four quick settings are the ones the owner asked for', () => {
    expect(SEPARATION_PRESETS.map((p) => p.id)).toEqual(['voices-only', 'no-music', 'no-noise', 'original']);
    expect(SEPARATION_PRESETS.find((p) => p.id === 'voices-only')!.levels).toEqual({ voices: 1, music: 0, noise: 0 });
    expect(SEPARATION_PRESETS.find((p) => p.id === 'no-music')!.levels).toEqual({ voices: 1, music: 0, noise: 1 });
    expect(SEPARATION_PRESETS.find((p) => p.id === 'no-noise')!.levels).toEqual({ voices: 1, music: 1, noise: 0 });
    expect(SEPARATION_PRESETS.find((p) => p.id === 'original')!.levels).toEqual({ voices: 1, music: 1, noise: 1 });
  });

  it('finds which quick setting the levels are, or none after a hand change', () => {
    expect(presetOf({ voices: 1, music: 0, noise: 0 })).toBe('voices-only');
    expect(presetOf({ voices: 1, music: 1, noise: 1 })).toBe('original');
    expect(presetOf({ voices: 1, music: 0.5, noise: 0 })).toBeNull();
  });

  it('sets the levels of one scene only, and 100 / 100 / 100 removes the field', () => {
    const set = setSeparation(project(), 'a', { voices: 1, music: 0, noise: 0.5 });
    expect(visual(set, 'a').separation).toEqual({ voices: 1, music: 0, noise: 0.5 });
    expect(visual(set, 'b').separation).toBeUndefined();
    const back = setSeparation(set, 'a', { voices: 1, music: 1, noise: 1 });
    expect('separation' in visual(back, 'a')).toBe(false);
    // the old project is untouched, so undo gets it back
    expect(visual(set, 'a').separation).toBeDefined();
  });

  it('putting the original back on a scene that has nothing changes nothing', () => {
    const p = project();
    expect(setSeparation(p, 'a', { voices: 1, music: 1, noise: 1 })).toEqual(p);
  });

  it('moves one slider and leaves the other two', () => {
    expect(withLevel({ voices: 1, music: 0.5, noise: 1 }, 'noise', 0.2)).toEqual({ voices: 1, music: 0.5, noise: 0.2 });
    expect(withLevel({ voices: 1, music: 1, noise: 1 }, 'voices', 9).voices).toBe(MAX_LEVEL);
  });
});

describe('which scenes can be separated', () => {
  it('needs a video with sound that plays', () => {
    expect(canSeparate(clip('a'))).toBe(true);
    expect(canSeparate(clip('a', { hasAudio: false }))).toBe(false);
    expect(canSeparate(clip('a', { kind: 'photo' }))).toBe(false);
    expect(canSeparate(clip('a', { volume: 0 }))).toBe(false);
  });

  it('is not offered where the engine drops the sound: frozen, ramped or faster than 4x', () => {
    expect(canSeparate(clip('a', { video: { freeze: true } }))).toBe(false);
    expect(canSeparate(clip('a', { video: { speed: 8 } }))).toBe(false);
    expect(canSeparate(clip('a', { video: { ramp: [{ at: 0, speed: 1 }, { at: 1, speed: 2 }] } }))).toBe(false);
    expect(canSeparate(clip('a', { video: { speed: 0.5 } }))).toBe(true);
  });

  it('asks for the separation only when a level moved', () => {
    expect(wantsSeparation(clip('a', { separation: { voices: 1, music: 0, noise: 1 } }))).toBe(true);
    expect(wantsSeparation(clip('a', { separation: { voices: 1, music: 1, noise: 1 } }))).toBe(false);
  });
});

describe('the stretch that is separated', () => {
  it('is the part of the file the scene plays, rounded outwards to a tenth, as the engine does', () => {
    expect(separationRange(clip('a', { in: 2.34, duration: 4 }))).toEqual({ start: 2.3, end: 6.4 });
    expect(separationRange(clip('a', { in: 1, duration: 4, video: { speed: 0.5 } }))).toEqual({ start: 1, end: 3 });
    expect(separationRange(clip('a', { in: 0, duration: 4, video: { speed: 2 } }))).toEqual({ start: 0, end: 8 });
  });

  it('does not change when a slider moves, so the stems are not made again', () => {
    const a = clip('a', { in: 1, separation: { voices: 1, music: 0, noise: 1 } });
    const b = clip('a', { in: 1, separation: { voices: 1.2, music: 0.3, noise: 0 } });
    expect(separationKey(a)).toBe(separationKey(b));
    expect(separationKey(clip('a', { in: 5 }))).not.toBe(separationKey(a));
  });
});
