import { describe, expect, it } from 'vitest';
import { coverFallbackTitle, friendlyWhy, humanize, musicLength, orderClips, pushHistory, redoHistory, removeClips, setIntro, setName, sameKenBurns, startHistory, undoHistory, visibleSeconds } from '../src/lib/edit';
import type { Clip, Project } from '../src/lib/types';

const clip = (id: string, duration: number, transitionSeconds: number | null): Clip => ({
  id,
  kind: 'photo',
  source: `/p/${id}.jpg`,
  sourceWidth: 100,
  sourceHeight: 100,
  duration,
  fit: 'cover',
  transition: transitionSeconds === null ? null : { name: 'fade', duration: transitionSeconds },
});

const project = (): Project => ({
  version: 1,
  name: 'x',
  seed: 1,
  style: 'soft',
  output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
  films: [
    {
      id: 'f',
      name: 'x',
      tracks: { visual: [clip('a', 5, 1), clip('b', 5, 1), clip('c', 5, null)], audio: [{ id: 'music', kind: 'music', volume: 1, crossfade: 2, songs: [{ file: 's1', duration: 100 }, { file: 's2', duration: 50 }] }] },
      chapters: [],
      timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' },
      excluded: [],
    },
  ],
});

describe('edits', () => {
  it('visible seconds drop the halves of the neighbouring transitions', () => {
    const film = project().films[0]!;
    expect(visibleSeconds(film, 0)).toBeCloseTo(4.5);
    expect(visibleSeconds(film, 1)).toBeCloseTo(4);
    expect(visibleSeconds(film, 2)).toBeCloseTo(4.5);
  });
  it('removes and reorders clips but never empties the film', () => {
    const p = project();
    expect(removeClips(p, ['b']).films[0]!.tracks.visual.map((c) => c.id)).toEqual(['a', 'c']);
    expect(removeClips(p, ['a', 'b', 'c']).films[0]!.tracks.visual).toHaveLength(3);
    expect(removeClips(p, ['b']).films[0]!.excluded).toEqual([{ source: '/p/b.jpg', kind: 'photo', reasons: ['removed by you'] }]);
    expect(orderClips(p, ['c', 'a', 'b']).films[0]!.tracks.visual.map((c) => c.id)).toEqual(['c', 'a', 'b']);
  });
  it('names the film and the project together and locks the intro it edits', () => {
    expect(setName(project(), '  Mi viaje ').name).toBe('Mi viaje');
    expect(setName(project(), ' ').films[0]!.name).toBe('Mi película');
    expect(setIntro(project(), { place: 'Gijón' }).films[0]!.intro).toMatchObject({ place: 'Gijón', locked: true });
  });
  it('measures the music with its crossfades', () => {
    expect(musicLength(project().films[0]!)).toBe(148);
  });
  it('compares framings with a tolerance', () => {
    const kb = { from: { x: 0, y: 0, w: 1, h: 1 }, to: { x: 0.1, y: 0.1, w: 0.8, h: 0.8 }, easing: 'ease-in-out' as const };
    expect(sameKenBurns(kb, { ...kb, to: { ...kb.to, x: 0.1001 } })).toBe(true);
    expect(sameKenBurns(kb, null)).toBe(false);
    expect(sameKenBurns(null, undefined)).toBe(true);
  });
});

describe('history', () => {
  it('undoes and redoes, and a new edit drops the redo branch', () => {
    let h = startHistory(1);
    h = pushHistory(h, 2);
    h = pushHistory(h, 3);
    h = undoHistory(h);
    expect(h.present).toBe(2);
    h = redoHistory(h);
    expect(h.present).toBe(3);
    h = undoHistory(undoHistory(h));
    expect(h.present).toBe(1);
    expect(undoHistory(h)).toBe(h);
    h = pushHistory(h, 9);
    expect(h.future).toEqual([]);
    expect(redoHistory(h)).toBe(h);
  });
});

describe('wording', () => {
  it('turns the director reasons into Spanish', () => {
    expect(friendlyWhy(['best of 2 similar photos (g1)', 'Ken Burns zooms in on faces (person1); the focus region stays in frame'], 'photo')).toEqual(['Era la mejor de 2 fotos muy parecidas.', 'Se acerca despacio a las caras.']);
    expect(friendlyWhy([], 'video')[0]).toMatch(/vídeo/);
  });
  it('humanizes transition names', () => {
    expect(humanize('ZoomLeftWipe')).toBe('Zoom left wipe');
    expect(humanize('x_axis_translation')).toBe('X axis translation');
  });
});

describe('film name follows the opening slide', () => {
  it('builds the title from the place, or from the date when there is no place', async () => {
    const { introTitle } = await import('../src/lib/edit');
    expect(introTitle({ enabled: true, place: 'Maracaibo', date: '2006–2026' })).toBe('Maracaibo');
    expect(introTitle({ enabled: true, place: null, date: '2006–2026' })).toBe('2006–2026');
    expect(introTitle({ enabled: true, place: ' Gijón ', date: null })).toBe('Gijón');
    expect(introTitle({ enabled: false, place: 'Gijón' })).toBeNull();
    expect(introTitle(null)).toBeNull();
  });

  it('keeps name and slide in step while the name is automatic, and respects a name the user wrote', () => {
    const base = project();
    const withSlide = setIntro({ ...base, name: 'Mi película' }, { enabled: true, place: 'Maracaibo', date: '2006–2026' });
    expect(withSlide.name).toBe('Maracaibo');
    expect(withSlide.films[0]?.name).toBe('Maracaibo');
    const moved = setIntro(withSlide, { place: 'Isla Mauricio' });
    expect(moved.name).toBe('Isla Mauricio');
    const custom = setIntro(setName(moved, 'Nuestro viaje'), { place: 'Caracas' });
    expect(custom.name).toBe('Nuestro viaje');
  });
});

describe('the cover title when it is empty', () => {
  it('is the film name, unless the name is an automatic one', () => {
    const film = (name: string) => ({ id: 'f', name, tracks: { visual: [], audio: [] }, chapters: [], timing: { photoSeconds: 'auto' as const, snapToBeat: true, transitionSeconds: 'auto' as const }, excluded: [] });
    expect(coverFallbackTitle(film('  Verano en Gijón '))).toBe('Verano en Gijón');
    expect(coverFallbackTitle(film('Mi película'))).toBeNull();
    expect(coverFallbackTitle(film('Film'))).toBeNull();
    expect(coverFallbackTitle(film(''))).toBeNull();
  });
});
