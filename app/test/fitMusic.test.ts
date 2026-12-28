import { describe, expect, it } from 'vitest';
import { clearFit, fadeMusicEnd, fitReport, neededSeconds, photosToLeaveOut, repeatMusic, runsPastMusic, trimMusicTo, wholeSongs, withFit } from '../src/lib/fitMusic';
import { mergeSteps } from '../src/lib/session';
import type { Clip, Film, Project, Song, Timing } from '../src/lib/types';

const clip = (id: string, kind: Clip['kind'], duration: number, transition: number | null, extra: Partial<Clip> = {}): Clip => ({
  id,
  kind,
  source: `/m/${id}`,
  sourceWidth: 100,
  sourceHeight: 100,
  duration,
  fit: 'cover',
  transition: transition === null ? null : { name: 'fade', duration: transition },
  ...extra,
});

const song = (file: string, duration: number): Song => ({ file, duration });

const film = (clips: Clip[], songs: Song[], timing: Partial<Timing> = {}, crossfade = 0): Film => ({
  id: 'f',
  name: 'x',
  tracks: { visual: clips, audio: [{ id: 'music', kind: 'music', volume: 1, crossfade, songs }] },
  chapters: [],
  timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto', ...timing },
  excluded: [],
});

const project = (f: Film): Project => ({ version: 1, name: 'x', seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films: [f] });

// Ten photos of 5 s with 1 s transitions: 10 x 5 - 9 x 1 = 41 s.
const photos = (n: number, seconds = 5): Clip[] => Array.from({ length: n }, (_, i) => clip(`p${i}`, 'photo', seconds, i < n - 1 ? 1 : null));

describe('a film that runs past its music because of hand-set lengths', () => {
  it('says how long the film and the music are, only when a length was set by hand', () => {
    const long = photos(10);
    long[3] = { ...long[3]!, duration: 30, durationLocked: true };
    // 41 s + 25 s = 66 s of film against 40 s of music
    const past = runsPastMusic(film(long, [song('a', 40)]));
    expect(past?.filmSeconds).toBeCloseTo(66);
    expect(past?.musicSeconds).toBeCloseTo(40);
    expect(past?.past).toBeCloseTo(26);
    expect(runsPastMusic(film(photos(10), [song('a', 20)])), 'nothing set by hand').toBeNull();
    expect(runsPastMusic(film(long, [])), 'no music').toBeNull();
    expect(runsPastMusic(film(long, [song('a', 90)])), 'the music is longer').toBeNull();
    expect(runsPastMusic(film(long, [song('a', 40)], { fitToMusic: true })), 'the fit says it itself').toBeNull();
  });
});

describe('fit report', () => {
  it('compares the film with the music as played, crossfades included', () => {
    const f = film(photos(10), [song('a', 30), song('b', 20)], {}, 2);
    const r = fitReport(f);
    expect(r.musicSeconds).toBeCloseTo(48);
    expect(r.filmSeconds).toBeCloseTo(41);
    expect(r.miss).toBeCloseTo(-7);
    expect(r.problem).toBe('none');
    expect(r.active).toBe(false);
  });

  it('counts videos as fixed time and everything else as scalable', () => {
    const clips = [clip('p0', 'photo', 5, 1), clip('v0', 'video', 12, 1), clip('m0', 'map', 5, 1), clip('p1', 'photo', 5, null)];
    const r = fitReport(film(clips, [song('a', 60)]));
    expect(r.photos).toBe(3);
    expect(r.videoSeconds).toBeCloseTo(11); // 12 - half of two 1 s transitions
    expect(r.shortest).toBeCloseTo(11 + 3);
    expect(r.longest).toBeCloseTo(11 + 90);
  });

  it('treats motion photos like the engine: a clip-only scene is fixed, one that holds the still scales after its clip', () => {
    const motion = { kind: 'google', offset: 0, length: 1, keyTime: 2, seconds: 3, hasAudio: false, width: 10, height: 10, fps: 30, sound: false, volume: 1, stabilize: false } as const;
    const rigid = clip('m0', 'photo', 4, 1, { motion: { ...motion, mode: 'motion' } });
    const hybrid = clip('m1', 'photo', 4, 1, { motion: { ...motion, mode: 'motion-still' } });
    const plain = clip('p0', 'photo', 5, null);
    const r = fitReport(film([rigid, hybrid, plain], [song('a', 60)]));
    expect(r.photos).toBe(2); // the clip-only scene is not a free photo
    expect(r.videoSeconds).toBeCloseTo(3.5 + 2); // the clip-only scene and the clip of the other
    expect(r.shortest).toBeCloseTo(3.5 + 2 + 0.8 + 1);
  });

  it('names the three impossible cases', () => {
    const videos = film([clip('v0', 'video', 20, 1), clip('v1', 'video', 20, null), clip('p0', 'photo', 5, null)].map((c, i, all) => (i === 2 ? c : c)), [song('a', 15)]);
    expect(fitReport(videos).problem).toBe('videosLongerThanMusic');

    const crowded = film(photos(40), [song('a', 20)]);
    const r = fitReport(crowded);
    expect(r.problem).toBe('photosBelowMinimum');
    expect(r.photosToDrop).toBeGreaterThanOrEqual(20);

    const sparse = film(photos(3), [song('a', 300)]);
    expect(fitReport(sparse).problem).toBe('musicTooLong');
  });

  it('adds the opening slide to the film and to the limits', () => {
    const f = { ...film(photos(4), [song('a', 60)]), intro: { enabled: true, place: 'Gijón', duration: 4, transition: { name: 'fade', duration: 1 } } } as Film;
    const r = fitReport(f);
    expect(fitReport(film(photos(4), [song('a', 60)])).filmSeconds).toBeCloseTo(17);
    expect(r.filmSeconds).toBeCloseTo(20); // 3.5 s of slide + the first photo less half of the slide's transition
    expect(r.shortest).toBeCloseTo(3.5 + 4 - 0);
  });
});

describe('timing switches', () => {
  it('keeps the scope, drops the engine factors when it goes off and clears the weights without touching the times', () => {
    const on = withFit({ photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto', fitFactor: 1.4, fitTransitionFactor: 1.2 }, { on: true, scope: 'photos' });
    expect(on).toMatchObject({ fitToMusic: true, fitScope: 'photos', fitFactor: 1.4 });
    const off = withFit(on, { on: false });
    expect(off.fitToMusic).toBe(false);
    expect(off.fitScope).toBe('photos');
    expect(off.fitFactor).toBeUndefined();

    const weighted = film([clip('p0', 'photo', 5, 1, { fitWeight: 4 }), { ...clip('p1', 'photo', 6, null), fitWeight: 5 }].map((c) => ({ ...c, transition: c.transition ? { ...c.transition, fitWeight: 1 } : c.transition })), [song('a', 30)]);
    const cleared = clearFit(project(weighted)).films[0]!;
    expect(cleared.tracks.visual.map((c) => c.duration)).toEqual([5, 6]);
    expect(cleared.tracks.visual.every((c) => c.fitWeight === undefined && c.transition?.fitWeight === undefined)).toBe(true);
  });
});

describe('ways out', () => {
  it('repeats the playlist until it reaches what the film needs, cutting the last repeat', () => {
    const f = film(photos(10), [song('a', 20), song('b', 10)], {}, 2); // the film needs 41 s; the music plays 28 s
    expect(neededSeconds(f)).toBeCloseTo(41); // the photos at their own visible time
    const songs = repeatMusic(f)!;
    expect(songs.length).toBeGreaterThan(2);
    expect(songs.slice(0, 2)).toEqual(f.tracks.audio[0]!.songs);
    const total = songs.reduce((s, x) => s + x.duration, 0) - 2 * (songs.length - 1);
    expect(total).toBeGreaterThanOrEqual(41 - 0.06);
    expect(total).toBeLessThan(41 + 20);
  });

  it('does not repeat music that already reaches', () => {
    expect(repeatMusic(film(photos(10), [song('a', 100)]))).toBeNull();
  });

  it('takes the repeats that fill a fixed photo time for what they are, not for songs', () => {
    const again = { ...song('a', 7), repeat: true };
    const whole = wholeSongs(film(photos(10), [song('a', 20), song('b', 20), again]), new Map([['a', 60], ['b', 20]]))!;
    expect(whole.map((s) => [s.file, s.duration])).toEqual([['a', 60], ['b', 20]]);
    expect(wholeSongs(film(photos(10), [song('a', 60), again]), new Map([['a', 60]])), 'the repeat is short, the song is not').toBeNull();
    const repeated = repeatMusic(film(photos(20), [song('a', 10), song('b', 5), { ...song('a', 3), repeat: true }], {}, 0))!;
    expect(repeated.slice(0, 4).map((s) => [s.file, s.duration, s.repeat])).toEqual([['a', 10, undefined], ['b', 5, undefined], ['a', 10, undefined], ['b', 5, undefined]]);
  });

  it('trims the music to the longest film with a fade-out and drops whole songs after it', () => {
    const f = film(photos(2), [song('a', 50), song('b', 50), song('c', 50)], {}, 0);
    const trimmed = trimMusicTo(f, 60)!;
    expect(trimmed.map((s) => s.file)).toEqual(['a', 'b']);
    expect(trimmed[1]!.duration).toBeCloseTo(10);
    expect(trimmed[1]!.fadeOut).toBeGreaterThan(0);
    expect(trimMusicTo(f, 500)).toBeNull();
  });

  it('lets the music end first with a fade on the last song only once', () => {
    const f = film(photos(3), [song('a', 20), song('b', 20)]);
    const faded = fadeMusicEnd(f)!;
    expect(faded[0]!.fadeOut).toBeUndefined();
    expect(faded[1]!.fadeOut).toBeGreaterThan(0);
    expect(fadeMusicEnd({ ...f, tracks: { ...f.tracks, audio: [{ ...f.tracks.audio[0]!, songs: faded }] } })).toBeNull();
  });

  it('leaves out evenly spaced photos, never the ends, locked or non-photo scenes', () => {
    const clips = [...photos(12)];
    clips[3] = { ...clips[3]!, durationLocked: true };
    clips[5] = { ...clips[5]!, kind: 'video' };
    const f = film(clips, [song('a', 10)]);
    const ids = photosToLeaveOut(f, 3);
    expect(ids).toHaveLength(3);
    expect(ids).not.toContain('p0');
    expect(ids).not.toContain('p11');
    expect(ids).not.toContain('p3');
    expect(ids).not.toContain('p5');
    expect(photosToLeaveOut(f, 0)).toEqual([]);
    expect(photosToLeaveOut(f, 99).length).toBe(8);
  });
});

describe('server steps', () => {
  const timing: Timing = { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto', fitToMusic: true };

  it('keeps a one-off fit when a quick second edit joins it', () => {
    expect(mergeSteps({ kind: 'retime', timing, fitNow: true }, { kind: 'retime', timing })).toEqual({ kind: 'retime', timing, fitNow: true });
    expect(mergeSteps({ kind: 'retime', timing, fitNow: true }, { kind: 'update' })).toEqual({ kind: 'update', options: { fitNow: true } });
    expect(mergeSteps({ kind: 'update', options: { fitNow: true } }, { kind: 'update', options: { style: 'travel' } })).toEqual({ kind: 'update', options: { style: 'travel', fitNow: true } });
    expect(mergeSteps({ kind: 'update' }, { kind: 'update' })).toEqual({ kind: 'update' });
  });
});
