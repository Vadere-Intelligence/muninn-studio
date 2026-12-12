import { describe, expect, it } from 'vitest';
import { renameWithCover } from '../src/lib/edit';
import { songsSeconds, wholeSongs } from '../src/lib/fitMusic';
import { closePortraitNeighbours } from '../src/lib/pair';
import { musicCut } from '../src/lib/startMusic';
import { startingText } from '../src/lib/text';
import type { Clip, Film, Project, Song } from '../src/lib/types';

const photo = (id: string, takenAt: string | null, width = 1200, height = 1800): Clip => ({ id, kind: 'photo', source: `/p/${id}.jpg`, sourceWidth: width, sourceHeight: height, duration: 4, fit: 'cover', takenAt });

const film = (clips: Clip[], songs: Song[] = [], intro: Film['intro'] = null): Film => ({
  id: 'f',
  name: 'Mi película',
  tracks: { visual: clips, audio: [{ id: 'music', kind: 'music', volume: 1, crossfade: 2, songs }] },
  chapters: [],
  timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' },
  excluded: [],
  intro,
} as Film);

const project = (f: Film, name = 'De Maracaibo a Derry'): Project => ({ version: 1, name, seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films: [f] });

describe('music that does not fit the pictures (start screen)', () => {
  const base = { photos: 30, videos: 2, style: 'soft' as const, photoSeconds: null, intro: true };

  it('says which songs are left out when the music is much longer than the pictures', () => {
    const cut = musicCut({ ...base, songs: [{ title: 'Carefree', seconds: 205 }, { title: 'Gymnopedie No 1', seconds: 187 }] });
    expect(cut).not.toBeNull();
    expect(cut!.leftOut).toEqual(['Gymnopedie No 1']);
    expect(cut!.filmSeconds).toBeLessThan(205);
  });

  it('says nothing when all the music plays, a length is unknown or the photo time is fixed', () => {
    expect(musicCut({ ...base, songs: [{ title: 'Short', seconds: 120 }] })).toBeNull();
    expect(musicCut({ ...base, songs: [{ title: 'A', seconds: 205 }, { title: 'B', seconds: null }] })).toBeNull();
    expect(musicCut({ ...base, photoSeconds: 4, songs: [{ title: 'A', seconds: 900 }] })).toBeNull();
  });

  it('a single long song is cut, not left out', () => {
    const cut = musicCut({ ...base, songs: [{ title: 'Long', seconds: 600 }] });
    expect(cut!.leftOut).toEqual([]);
  });
});

describe('songs cut by the automatic edit (fit to the music)', () => {
  it('gives the songs back to their end and says how long they last', () => {
    const f = film([photo('a', null)], [{ file: '/m/a.mp3', in: 0, duration: 180 }]);
    const whole = wholeSongs(f, new Map([['/m/a.mp3', 205]]));
    expect(whole).not.toBeNull();
    expect(whole![0]!.duration).toBe(205);
    expect(songsSeconds(f, whole!)).toBe(205);
  });

  it('is null when nothing is cut or a length is not known yet', () => {
    const f = film([photo('a', null)], [{ file: '/m/a.mp3', in: 10, duration: 195 }]);
    expect(wholeSongs(f, new Map([['/m/a.mp3', 205]]))).toBeNull();
    expect(wholeSongs(f, new Map())).toBeNull();
  });
});

describe('a new text starts with what Muninn knows about the scene', () => {
  it('uses the place and the date of the scene, never the example of the template', () => {
    const clip = { ...photo('a', '2013-03-16T12:00:00Z'), place: { name: 'Maracaibo' } };
    expect(startingText('lower-third-classic', clip)).toBe('Maracaibo\n16 de marzo de 2013');
    expect(startingText('typewriter', clip)).toBe('Maracaibo, 16 de marzo de 2013');
    expect(startingText('lower-third-classic', clip)).not.toContain('Gijón');
  });

  it('starts empty when it knows nothing, and keeps the words of a phrase template', () => {
    expect(startingText('lower-third-classic', photo('b', null))).toBe('');
    expect(startingText('postcard', photo('b', null))).toBe('');
    expect(startingText('congrats', photo('b', null))).toBe('¡Felicidades!');
  });
});

describe('one title for the film and its cover', () => {
  it('renaming the film renames a cover that still has Muninn\'s words', () => {
    const p = project(film([photo('a', null)], [], { enabled: true, place: 'De Maracaibo a Derry', date: '2006-2026' }));
    const done = renameWithCover(p, 'Vacaciones de verano');
    expect(done.cover).toBe(true);
    expect(done.project.name).toBe('Vacaciones de verano');
    expect(done.project.films[0]!.intro!.place).toBe('Vacaciones de verano');
    expect(done.project.films[0]!.intro!.date).toBe('2006-2026');
  });

  it('keeps a cover title the person wrote', () => {
    const p = project(film([photo('a', null)], [], { enabled: true, place: 'Port Louis', date: null, locked: true }));
    const done = renameWithCover(p, 'Vacaciones');
    expect(done.cover).toBe(false);
    expect(done.project.films[0]!.intro!.place).toBe('Port Louis');
  });

  it('fills a cover with no title line', () => {
    const p = project(film([photo('a', null)], [], { enabled: true, place: '', date: '10 de agosto de 2026', locked: true }), 'Verano · 2026');
    expect(renameWithCover(p, 'Verano en casa').project.films[0]!.intro!.place).toBe('Verano en casa');
  });
});

describe('portrait photos close in time (why «Juntar fotos verticales» paired none)', () => {
  it('counts consecutive portrait photos taken less than 15 minutes apart', () => {
    const clips = [photo('a', '2026-08-10T10:00:00Z'), photo('b', '2026-08-10T10:01:00Z'), photo('c', '2026-08-10T11:00:00Z'), photo('d', '2026-08-10T11:20:00Z', 1800, 1200)];
    expect(closePortraitNeighbours(film(clips))).toBe(1);
  });

  it('two photos with no time count as close, one with and one without do not', () => {
    expect(closePortraitNeighbours(film([photo('a', null), photo('b', null)]))).toBe(1);
    expect(closePortraitNeighbours(film([photo('a', '2026-08-10T10:00:00Z'), photo('b', null)]))).toBe(0);
  });
});
