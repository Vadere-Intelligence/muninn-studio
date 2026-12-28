import { describe, expect, it } from 'vitest';
import { photosHaveNewLengths, voicesAtOnce } from '../src/lib/musicNotices';
import type { Film } from '../src/lib/types';

const film = (arranged: boolean, seconds: number, more: object = {}, clip: object = {}): Film =>
  ({ id: 'f', tracks: { visual: [{ id: 'a', kind: 'photo', duration: seconds, ...clip }], audio: [] }, timing: { photoSeconds: 'auto' }, timedTo: { songs: [], arranged }, ...more }) as unknown as Film;

describe('photos with other lengths', () => {
  it('only with the first change of songs, and when it is seen', () => {
    expect(photosHaveNewLengths(film(false, 4), film(true, 6))).toBe(true);
    expect(photosHaveNewLengths(film(false, 4), film(true, 4.1))).toBe(false);
    expect(photosHaveNewLengths(film(true, 4), film(true, 6))).toBe(false);
    expect(photosHaveNewLengths(film(false, 4), film(false, 6))).toBe(false);
  });

  it('not in a fit, nor for a photo with the padlock, a video, a new scene or another section', () => {
    expect(photosHaveNewLengths(film(false, 4), film(true, 6, { timing: { photoSeconds: 'auto', fitStamp: 'x' } }))).toBe(false);
    expect(photosHaveNewLengths(film(false, 4), film(true, 6, { timing: { photoSeconds: 5 } }))).toBe(false);
    expect(photosHaveNewLengths(film(false, 4), film(true, 6, {}, { durationLocked: true }))).toBe(false);
    expect(photosHaveNewLengths(film(false, 4), film(true, 6, {}, { kind: 'video' }))).toBe(false);
    expect(photosHaveNewLengths(film(false, 4), film(true, 6, {}, { id: 'b' }))).toBe(false);
    expect(photosHaveNewLengths(film(false, 4), film(true, 6, { id: 'g' }))).toBe(false);
  });
});

describe('voices that talk at once', () => {
  const voices = (...clips: { start: number; duration: number; to?: string }[]): Film => {
    const f = film(true, 60);
    f.tracks.audio = [{ id: 'v', kind: 'voice', volume: 1, songs: [], clips: clips.map((c, i) => ({ id: `v${i}`, file: '/v.wav', start: c.start, duration: c.duration, ...(c.to ? { hook: { to: c.to, at: 0, of: 0, start: c.start } } : {}) })) }];
    return f;
  };

  it('are the ones the engine could not put one after another', () => {
    expect(voicesAtOnce(voices({ start: 40, duration: 12, to: 'a' }, { start: 48, duration: 12, to: 'a' }))).toBe(true);
    expect(voicesAtOnce(voices({ start: 30, duration: 12, to: 'a' }, { start: 42, duration: 12, to: 'a' }))).toBe(false);
  });

  it('and not the ones a person put one over the other', () => {
    expect(voicesAtOnce(voices({ start: 10, duration: 12, to: 'a' }, { start: 14, duration: 3, to: 'clip/v0' }))).toBe(false);
    expect(voicesAtOnce(voices({ start: 10, duration: 12, to: 'a' }, { start: 14, duration: 3 }))).toBe(false);
  });
});
