import { describe, expect, it } from 'vitest';
import { musicSongs } from '../src/lib/edit';
import { arrangeSongs, leftOut, NEW_MUSIC, withAdded } from '../src/lib/musicEdit';
import { mergeSteps } from '../src/lib/session';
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

  it('knows the songs that did not fit', () => {
    expect(leftOut([A, B, B, C], film([A]).films[0]!).map((s) => s.file)).toEqual(['/b.mp3', '/c.mp3']);
  });
});
