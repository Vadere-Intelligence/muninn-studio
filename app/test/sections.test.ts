import { describe, expect, it } from 'vitest';
import { setIntro, setName } from '../src/lib/edit';
import { addSection, changedSection, moveScenes, moveSection, neighbour, newSectionName, putBack, removeSection, renameSection, viewOf } from '../src/lib/sections';
import type { Clip, Film, Project } from '../src/lib/types';

const clip = (id: string, source = `/${id}.jpg`): Clip => ({ id, kind: 'photo', source, sourceWidth: 3000, sourceHeight: 2000, in: 0, duration: 4, fit: 'cover', transition: null }) as unknown as Clip;
const film = (id: string, name: string, clips: string[], more: Partial<Film> = {}): Film => ({ id, name, tracks: { visual: clips.map((c) => clip(c, `/${name}/${c}.jpg`)), audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [], ...more });
const project = (films: Film[], more: Partial<Project> = {}): Project => ({ version: films.length > 1 ? 2 : 1, name: 'Nuestro año', seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films, ...more });
const two = (): Project => project([film('film-1', 'La boda', ['c001', 'c002', 'c003'], { style: 'soft' }), film('film-2', 'El viaje', ['c001', 'c002'], { style: 'energetic' })]);

describe('a section seen as a project', () => {
  it('is the very same project when there is only one', () => {
    const doc = project([film('film-1', 'x', ['c001'])]);
    expect(viewOf(doc, 'film-1')).toBe(doc);
    const next = { ...doc, seed: 5 };
    expect(putBack(doc, 'film-1', next)).toBe(next);
  });

  it('has its own film, name and style, and always the same object', () => {
    const doc = two();
    const view = viewOf(doc, 'film-2');
    expect(view).toBe(viewOf(doc, 'film-2'));
    expect([view.version, view.name, view.style, view.films.length]).toEqual([1, 'El viaje', 'energetic', 1]);
    expect('style' in view.films[0]!).toBe(false);
    // it goes on being the same when another section or the name of the film changes, and not when the shape of the film does
    expect(viewOf({ ...renameSection(doc, 'film-1', 'Bodas'), name: 'otro' }, 'film-2')).toBe(view);
    expect(viewOf({ ...doc, output: { ...doc.output, width: 1080 } }, 'film-2')).not.toBe(view);
  });

  it('goes back to its place and touches nothing else', () => {
    const doc = two();
    const view = viewOf(doc, 'film-2');
    expect(putBack(doc, 'film-2', view)).toBe(doc);
    const next = putBack(doc, 'film-2', { ...view, style: 'travel', reframe: 'smart', films: [{ ...view.films[0]!, chapters: [{ title: 'a', time: 0 }] }] });
    expect(next.films[0]).toBe(doc.films[0]);
    expect([next.version, next.name, next.style, next.reframe]).toEqual([2, 'Nuestro año', 'soft', 'smart']);
    expect([next.films[1]!.style, next.films[1]!.name, next.films[1]!.chapters.length]).toEqual(['travel', 'El viaje', 1]);
  });

  it('is renamed without renaming the film, also when its cover names it', () => {
    const doc = two();
    expect(putBack(doc, 'film-1', setName(viewOf(doc, 'film-1'), 'Boda de Ana'))).toMatchObject({ name: 'Nuestro año', films: [{ name: 'Boda de Ana' }, { name: 'El viaje' }] });
    const covered = putBack(doc, 'film-1', setName(setIntro(viewOf(doc, 'film-1'), { place: 'La boda' }), 'La boda'));
    expect(putBack(covered, 'film-1', setIntro(viewOf(covered, 'film-1'), { place: 'Lisboa' }))).toMatchObject({ name: 'Nuestro año', films: [{ name: 'Lisboa' }, { name: 'El viaje' }] });
  });

  it('an answer for a section that is gone changes nothing', () => {
    const doc = two();
    const late = { ...viewOf(doc, 'film-2'), seed: 9 };
    const alone = removeSection(doc, 'film-2');
    expect(putBack(alone, 'film-2', late)).toBe(alone);
  });
});

describe('the list of sections', () => {
  it('adds a film with an id, a name and a style of its own', () => {
    const doc = project([film('film-1', 'La boda', ['c001'])], { devices: [{ key: 'a', offset: 1 }] } as Partial<Project>);
    const added = project([film('film-1', 'x', ['c001', 'c002'])], { style: 'energetic', name: 'x', devices: [{ key: 'a', offset: 2 }, { key: 'b', offset: 3 }] } as Partial<Project>);
    const r = addSection(doc, added, 'El viaje');
    expect(r.id).toBe(r.doc.films[1]!.id);
    expect(r.doc).toMatchObject({ version: 2, name: 'Nuestro año', style: 'soft', devices: [{ key: 'a', offset: 1 }, { key: 'b', offset: 3 }], films: [{ id: 'film-1', style: 'soft' }, { id: r.id, name: 'El viaje', style: 'energetic' }] });
    expect(r.doc.films[0]!.tracks).toBe(doc.films[0]!.tracks);
    // an id is never used twice, not even after its section is gone
    expect(addSection(removeSection(r.doc, r.id), added, 'Otra').id).not.toBe(r.id);
  });

  it('gives a new one a name no other has', () => {
    const nth = (n: number): string => `Sección ${n}`;
    expect(newSectionName(two(), ['Lisboa', 'fotos'], 'Mi película', nth)).toBe('Lisboa');
    expect(newSectionName(two(), ['Mi película', 'Navidad'], 'Mi película', nth)).toBe('Navidad');
    expect(newSectionName(two(), ['El viaje', ' ', null], 'Mi película', nth)).toBe('Sección 3');
    expect(newSectionName(project([film('a', 'Sección 2', ['c001'])]), [], 'Mi película', nth)).toBe('Sección 3');
  });

  it('goes back to a project as before when one is left, with its own style', () => {
    const alone = removeSection(two(), 'film-1');
    expect(alone).toMatchObject({ version: 1, name: 'Nuestro año', style: 'energetic' });
    expect('style' in alone.films[0]!).toBe(false);
    expect(removeSection(alone, 'film-2')).toBe(alone);
  });

  it('renames and moves them', () => {
    const doc = two();
    expect(renameSection(doc, 'film-2', '  Roma ').films[1]!.name).toBe('Roma');
    expect(renameSection(doc, 'film-2', '  ')).toBe(doc);
    expect(moveSection(doc, 'film-2', -1).films.map((f) => f.id)).toEqual(['film-2', 'film-1']);
    expect(moveSection(doc, 'film-1', -1)).toBe(doc);
    expect(moveSection(doc, 'film-1', 5).films.map((f) => f.id)).toEqual(['film-2', 'film-1']);
  });
});

describe('what an undo changed', () => {
  const doc = two();
  const edited = putBack(doc, 'film-1', { ...viewOf(doc, 'film-1'), films: [{ ...viewOf(doc, 'film-1').films[0]!, chapters: [{ title: 'n', time: 0 }] }] });

  it('is the section that is different, and the one on screen when it is among them', () => {
    expect(changedSection(edited, doc, 'film-2')).toBe('film-1');
    expect(changedSection(edited, doc, 'film-1')).toBe('film-1');
    // read again from a file, equal films are other objects
    expect(changedSection(JSON.parse(JSON.stringify(edited)) as Project, doc, 'film-2')).toBe('film-1');
  });

  it('stays when nothing in the sections changed, and shows a neighbour when the section is gone', () => {
    expect(changedSection(doc, moveSection(doc, 'film-1', 1), 'film-1')).toBe('film-1');
    const { doc: three, id: third } = addSection(doc, project([film('x', 'x', ['c001'])]), 'Navidad');
    expect(changedSection(three, removeSection(three, third), third)).toBe('film-2');
    expect(changedSection(removeSection(three, third), three, 'film-1')).toBe(third);
    expect(neighbour(three, removeSection(three, 'film-1'), 'film-1')).toBe('film-2');
  });
});

describe('moving scenes to another section', () => {
  it('takes their texts and layers with them, with ids that are free there', () => {
    const doc = two();
    doc.films[0] = {
      ...doc.films[0]!,
      textItems: [{ id: 't001', anchor: 'clip', clipId: 'c002', text: 'hola' }, { id: 't002', anchor: 'clip', clipId: 'c001', text: 'se queda' }] as unknown as Film['textItems'],
      overlays: [{ id: 'o001', anchor: 'clip', clipId: 'c002', track: { clipId: 'c002' } }] as unknown as Film['overlays'],
    };
    const next = moveScenes(doc, 'film-1', ['c002'], 'film-2')!;
    expect(next.films[0]!.tracks.visual.map((c) => c.id)).toEqual(['c001', 'c003']);
    expect(next.films[0]!.textItems!.map((x) => x.id)).toEqual(['t002']);
    expect(next.films[0]!.overlays).toEqual([]);
    const there = next.films[1]!;
    expect(there.tracks.visual.map((c) => c.source)).toEqual(['/El viaje/c001.jpg', '/El viaje/c002.jpg', '/La boda/c002.jpg']);
    const id = there.tracks.visual[2]!.id;
    expect(new Set(there.tracks.visual.map((c) => c.id)).size).toBe(3);
    expect(there.textItems).toMatchObject([{ clipId: id, text: 'hola' }]);
    expect(there.overlays).toMatchObject([{ clipId: id, track: { clipId: id } }]);
    // nothing is lost: every scene is in one section
    expect(next.films.flatMap((f) => f.tracks.visual).length).toBe(5);
  });

  it('never empties a section, nor moves to one that is not there', () => {
    const doc = two();
    expect(moveScenes(doc, 'film-2', ['c001', 'c002'], 'film-1')).toBeNull();
    expect(moveScenes(doc, 'film-1', ['c001'], 'film-9')).toBeNull();
    expect(moveScenes(doc, 'film-1', ['c001'], 'film-1')).toBeNull();
    expect(moveScenes(doc, 'film-1', ['zzz'], 'film-2')).toBeNull();
  });
});
