import { describe, expect, it } from 'vitest';
import { blankHintKey, blankRequest, canExport, folderSources, isEmptyFilm, takesFolders } from '../src/lib/blank';
import { removeClips } from '../src/lib/edit';
import type { Clip, Project } from '../src/lib/types';

const clip = (id: string): Clip => ({ id, kind: 'photo', source: `/p/${id}.jpg`, sourceWidth: 100, sourceHeight: 100, duration: 4, fit: 'cover', transition: null });

const project = (clips: Clip[], manual?: boolean): Project => ({
  version: 1,
  name: 'x',
  seed: 1,
  style: 'soft',
  output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
  films: [
    {
      id: 'f',
      name: 'x',
      ...(manual === undefined ? {} : { manual }),
      tracks: { visual: clips, audio: [{ id: 'music', kind: 'music', volume: 1, crossfade: 2, songs: [] }] },
      chapters: [],
      timing: { photoSeconds: 4, snapToBeat: false, transitionSeconds: 1 },
      excluded: [],
    },
  ],
});

describe('«Empezar desde cero» on the start screen', () => {
  it('with nothing chosen asks for an empty film', () => {
    expect(blankRequest({ folder: null, emptyFolder: false, songs: [], noMusic: false, unusable: [] })).toEqual({ mediaFolder: null, songs: [] });
    expect(blankHintKey({ folder: null, emptyFolder: false })).toBe('start.blank.hintEmpty');
  });

  it('takes the folder chosen, unless it has nothing to show', () => {
    expect(blankRequest({ folder: '/fotos', emptyFolder: false, songs: [], noMusic: false, unusable: [] }).mediaFolder).toBe('/fotos');
    expect(blankHintKey({ folder: '/fotos', emptyFolder: false })).toBe('start.blank.hintFolder');
    expect(blankRequest({ folder: '/vacía', emptyFolder: true, songs: [], noMusic: false, unusable: [] }).mediaFolder).toBeNull();
    expect(blankHintKey({ folder: '/vacía', emptyFolder: true })).toBe('start.blank.hintEmpty');
  });

  it('keeps the songs that can be read, in their order, and none with «Sin música»', () => {
    const songs = ['/m/b.mp3', '/m/rota.mp3', '/m/a.mp3'];
    expect(blankRequest({ folder: null, emptyFolder: false, songs, noMusic: false, unusable: ['/m/rota.mp3'] }).songs).toEqual(['/m/b.mp3', '/m/a.mp3']);
    expect(blankRequest({ folder: null, emptyFolder: false, songs, noMusic: true, unusable: [] }).songs).toEqual([]);
  });
});

describe('a film made by hand in the editor', () => {
  it('is empty with no scenes and then has nothing to export', () => {
    const empty = project([], true);
    expect(isEmptyFilm(empty)).toBe(true);
    expect(canExport(empty)).toBe(false);
    const one = project([clip('a')], true);
    expect(isEmptyFilm(one)).toBe(false);
    expect(canExport(one)).toBe(true);
  });

  it('may lose its last scene; an automatic film keeps it', () => {
    const manual = project([clip('a'), clip('b')], true);
    expect(removeClips(manual, ['a', 'b']).films[0]!.tracks.visual).toHaveLength(0);
    const automatic = project([clip('a'), clip('b')]);
    expect(removeClips(automatic, ['a', 'b']).films[0]!.tracks.visual).toHaveLength(2);
  });

  it('takes whole folders, photos and videos together', () => {
    expect(takesFolders(project([], true))).toBe(true);
    expect(takesFolders(project([clip('a')]))).toBe(false);
    expect(folderSources({ photos: ['/f/1.jpg'], videos: ['/f/2.mp4'] })).toEqual(['/f/1.jpg', '/f/2.mp4']);
  });
});
