import { describe, expect, it } from 'vitest';
import { updateSong } from '../src/lib/audio';
import { musicSongs } from '../src/lib/edit';
import { arrangeSongs, changeMusic, followSong, leftOut, NEW_MUSIC, NEW_MUSIC_FITTED, notPlayed, withAdded, withNotPlayed } from '../src/lib/musicEdit';
import { mergeSteps, type ServerStep } from '../src/lib/session';
import { moveSong } from '../src/lib/timeline';
import type { Project, Song } from '../src/lib/types';

const A: Song = { file: '/a.mp3', in: 0, duration: 180 };
const B: Song = { file: '/b.mp3', in: 0, duration: 200 };
/** Cut short by the automatic edit: the file is longer. */
const C: Song = { file: '/c.mp3', in: 0, duration: 67 };

function film(songs: Song[] | null, timing: object = {}): Project {
  const audio = songs ? [{ id: 'music', kind: 'music', volume: 1, songs }] : [{ id: 'original', kind: 'original', volume: 1, songs: [] }];
  return { version: 1, name: 'x', seed: 1, style: 'soft', films: [{ id: 'f1', name: 'x', tracks: { visual: [], audio }, timing: { photoSeconds: 'auto', transitionSeconds: 'auto', snapToBeat: true, ...timing } }] } as unknown as Project;
}

const songsOf = (p: Project): [string, number][] => musicSongs(p.films[0]!).map((s) => [s.file, s.duration]);

describe('changing the songs of a finished film', () => {
  it('plays the last song to its end when it is no longer the last one', () => {
    const p = arrangeSongs(film([A, B, C]), (now) => moveSong(now, 2, 0));
    // 0 = the engine reads the length of the file
    expect(songsOf(p)).toEqual([['/c.mp3', 0], ['/a.mp3', 180], ['/b.mp3', 200]]);
  });

  it('leaves the others, a song with a loop and a film fitted to its music as they are', () => {
    expect(songsOf(arrangeSongs(film([A, B, C]), (now) => moveSong(now, 0, 1)))).toEqual([['/b.mp3', 200], ['/a.mp3', 180], ['/c.mp3', 67]]);
    const loop = { ...C, loop: { start: 1, end: 9 } };
    expect(songsOf(arrangeSongs(film([A, loop]), (now) => moveSong(now, 1, 0)))[0]).toEqual(['/c.mp3', 67]);
    for (const timing of [{ fitToMusic: true }, { fitStamp: 'abc' }]) {
      expect(songsOf(arrangeSongs(film([A, C], timing), (now) => moveSong(now, 1, 0)))[0]).toEqual(['/c.mp3', 67]);
    }
  });

  it('keeps the length the person gave to the last song when it moves', () => {
    const byHand = { ...C, duration: 110, whole: true };
    expect(songsOf(arrangeSongs(film([A, B, byHand]), (now) => moveSong(now, 2, 0)))[0]).toEqual(['/c.mp3', 110]);
  });

  it('gives back the same project when nothing changes', () => {
    const p = film([A, B]);
    expect(arrangeSongs(p, (now) => moveSong(now, 1, 2))).toBe(p);
    expect(arrangeSongs(p, (now) => withAdded(now, []))).toBe(p);
  });

  it('hears an added song whole, but the first music of a film follows the pictures', () => {
    const added = musicSongs(arrangeSongs(film([A]), (now) => withAdded(now, [B])).films[0]!);
    expect(added.map((s) => s.whole)).toEqual([undefined, true]);
    const first = musicSongs(arrangeSongs(film(null), (now) => withAdded(now, [B])).films[0]!);
    expect(first).toEqual([B]);
  });

  it('several quick changes ask the server for all they need, once', () => {
    expect(mergeSteps(NEW_MUSIC, { kind: 'update', options: { durations: { c1: 4 } } })).toEqual({ kind: 'update', options: { durations: { c1: 4 }, newMusic: true } });
    expect(mergeSteps({ kind: 'update' }, NEW_MUSIC)).toEqual(NEW_MUSIC);
  });

  it('changes the songs of the film on screen in one edit, and gives back what was asked for', () => {
    let project = film([A, B, C]);
    const steps: ServerStep[] = [];
    const session = { current: () => project, edit: (fn: (p: Project) => Project, step: ServerStep = { kind: 'update' }) => void (steps.push(step), (project = fn(project))) };
    expect(changeMusic(session, (now) => now)).toBeNull();
    expect(steps).toEqual([]);
    expect(changeMusic(session, (now) => moveSong(now, 2, 0))).toEqual(musicSongs(project.films[0]!));
    expect(steps).toEqual([NEW_MUSIC]);
    expect(songsOf(project)[0]).toEqual(['/c.mp3', 0]);
    // the film is going to be as long as its songs: each one comes with the length it is to be heard for
    project = film([A, C]);
    changeMusic(session, (now) => [...now, ...now], NEW_MUSIC_FITTED);
    expect(steps.at(-1)).toEqual({ kind: 'update', options: { newMusic: true, fitNow: true } });
    expect(songsOf(project).map(([, seconds]) => seconds)).toEqual([180, 67, 180, 67]);
  });

  it('«Alargar la película» keeps the list as it is now and brings back only what was left out', () => {
    const D: Song = { file: '/d.mp3', in: 0, duration: 0, whole: true };
    const E: Song = { file: '/e.mp3', in: 0, duration: 0, whole: true };
    // the engine cut D where the pictures end and left E out
    const cutD = { ...D, duration: 31 };
    const left = notPlayed([A, B, D, E], film([A, B, cutD]).films[0]!);
    expect(left).toEqual({ missing: [E], cut: { song: cutD, duration: 0 } });
    expect(withNotPlayed([A, B, cutD], left)).toEqual([A, B, D, E]);
    // meanwhile B went first and A was taken out
    expect(withNotPlayed([B, cutD], left)).toEqual([B, D, E]);
    // a length set by hand since, and a song that was added again
    expect(withNotPlayed([{ ...cutD, duration: 12 }, E], left)).toEqual([{ ...cutD, duration: 12 }, E]);
    // a length the person had set before is not a cut
    expect(notPlayed([A, { ...B, duration: 40 }, E], film([A, { ...B, duration: 40 }]).films[0]!).cut).toBeNull();
  });

  it('knows where a song has gone, also when it is there twice', () => {
    const [a, b, again] = [{ ...A }, { ...B }, { ...A }];
    expect(followSong([a, b], [b, a], 0)).toBe(1);
    expect(followSong([a, b], [b], 0)).toBeNull();
    expect(followSong([a, b, again], [again, a, b], 2)).toBe(0);
    // the last one, that was cut short, comes with another length
    expect(followSong([a, b, again], [{ ...again, duration: 0 }, a, b], 2)).toBe(0);
    // the engine gives back every song again
    expect(followSong([a, b, again], [{ ...a }, { ...b }, { ...again }], 2)).toBe(2);
  });

  it('knows the songs that did not fit', () => {
    expect(leftOut([A, B, B, C], film([A]).films[0]!).map((s) => s.file)).toEqual(['/b.mp3', '/c.mp3']);
  });
});

describe('the repeats that fill a fixed photo time', () => {
  const again: Song = { ...A, duration: 7, repeat: true };

  it('are not songs of the list: a change leaves them out, wherever the new song goes', () => {
    const p = film([A, B, again], { photoSeconds: 3 });
    expect(songsOf(arrangeSongs(p, (now) => withAdded(now, [C])))).toEqual([['/a.mp3', 180], ['/b.mp3', 200], ['/c.mp3', 67]]);
    expect(songsOf(arrangeSongs(p, (now) => now.filter((_, i) => i !== 0)))).toEqual([['/b.mp3', 200]]);
    expect(arrangeSongs(p, (now) => moveSong(now, 1, 2)), 'past a repeat is where it was').toBe(p);
  });

  it('«Alargar la película» does not turn them into songs', () => {
    const left = notPlayed([A, B, C], film([A, B, again]).films[0]!);
    expect(left).toEqual({ missing: [C], cut: null });
    expect(withNotPlayed([A, B, again], left)).toEqual([A, B, C]);
  });

  it('the selection of a song never ends on one', () => {
    expect(followSong([B, A], [{ ...B }, { ...again }, { ...A }], 1)).toBe(2);
    expect(followSong([A, B], [{ ...B }, { ...B, duration: 7, repeat: true }], 0)).toBeNull();
  });

  it('sound as their song: its volume and fades are theirs, its start and length are not', () => {
    const volumes = (p: Project): unknown[] => musicSongs(p.films[0]!).map((s) => [s.volume, s.duration]);
    expect(volumes(updateSong(film([A, B, again]), 0, { volume: 0.5 }))).toEqual([[0.5, 180], [undefined, 200], [0.5, 7]]);
    expect(volumes(updateSong(film([A, B, again]), 0, { duration: 90, whole: true }))).toEqual([[undefined, 90], [undefined, 200], [undefined, 7]]);
  });
});
