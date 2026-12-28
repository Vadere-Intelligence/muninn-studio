import { describe, expect, it } from 'vitest';
import { leftOutSongs, wholePlaylist } from '../src/lib/playlist';
import type { Song, SongInfo } from '../src/lib/types';

const info = (file: string, duration: number, error?: string): SongInfo => ({ file, duration, title: `t-${file}`, artist: 'who', error }) as unknown as SongInfo;

describe('the whole playlist of a film', () => {
  const current = [{ file: 'a', in: 0, duration: 30, volume: 0.5 }] as unknown as Song[];

  it('puts back what was cut, keeps what the song had and adds the ones left out', () => {
    const songs = wholePlaylist(current, ['a', 'b', 'c'], [info('a', 100), info('b', 60), info('c', 50)], new Map([['c', { file: 'x', duration: 1, title: 'Mine', credit: 'CC' } as unknown as Song]]))!;
    expect(songs.map((s) => [s.file, s.duration, s.title])).toEqual([['a', 100, undefined], ['b', 60, 't-b'], ['c', 50, 'Mine']]);
    expect(songs[0]).toMatchObject({ volume: 0.5 });
    expect(songs[2]).toMatchObject({ credit: 'CC', in: 0 });
  });

  it('says nothing changes when every song plays to its end or cannot be read', () => {
    expect(wholePlaylist(current, ['a'], [info('a', 30.2)], new Map())).toBeNull();
    expect(wholePlaylist([], ['a'], [info('a', 0)], new Map())).toBeNull();
  });

  it('names the songs left out that can be read', () => {
    expect(leftOutSongs(current, ['a', 'b', 'c'], [info('a', 100), info('b', 60), info('c', 60, 'damaged')])).toEqual(['b']);
  });
});
