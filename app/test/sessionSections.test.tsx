// @vitest-environment happy-dom
import * as React from 'react';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { flushEditor, useSession, type Session } from '../src/lib/session';
import { addSection, moveScenes, moveSection, removeSection, renameSection } from '../src/lib/sections';
import type { Clip, Film, Loaded, Project } from '../src/lib/types';
import { fakeBridge } from './fakeBridge';

const clip = (id: string, source: string): Clip => ({ id, kind: 'photo', source, sourceWidth: 3000, sourceHeight: 2000, in: 0, duration: 4, fit: 'cover' }) as unknown as Clip;
const film = (id: string, name: string, clips: string[], style?: string): Film => ({ id, name, ...(style ? { style } : {}), tracks: { visual: clips.map((c) => clip(c, `/${name}/${c}.jpg`)), audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] });
const project = (films: Film[]): Project => ({ version: films.length > 1 ? 2 : 1, name: 'Nuestro año', seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films });
const two = (): Project => project([film('film-1', 'La boda', ['c001', 'c002', 'c003'], 'soft'), film('film-2', 'El viaje', ['c001', 'c002'], 'energetic')]);

interface Hold {
  method: string;
  project: Project;
  go: () => void;
  fail: (message: string) => void;
}

let session!: Session;
let root: Root | null = null;
/** What was written in the file, in order. */
let saved: { project: Project; history?: { past: Project[]; future: Project[] } }[] = [];
let calls: { method: string; project: Project }[] = [];
/** Calls that wait for the test to answer them (by method and first film of what is sent). */
let held: Hold[] = [];
let holding: (method: string, project: Project) => boolean = () => false;

/** The server fits a film by writing a mark on its scenes: a scene without the mark was never fitted after the change. */
const fit = (p: Project): Project => ({ ...p, films: p.films.map((f) => ({ ...f, tracks: { ...f.tracks, visual: f.tracks.visual.map((c) => ({ ...c, why: ['ajustada'] })) } })) });
const isFitted = (f: Film): boolean => f.tracks.visual.every((c) => (c as { why?: string[] }).why?.[0] === 'ajustada');

function answer(method: string, params: Record<string, unknown>): unknown {
  const p = params.project as Project;
  switch (method) {
    case 'project.update':
    case 'project.retime':
      return { project: fit(p) };
    case 'preview.prepare':
      return { plan: { of: p.films[0]!.id, name: p.name, scenes: p.films[0]!.tracks.visual.length }, audio: `/mix-${p.films[0]!.id}.wav`, thumbnails: {} };
    case 'project.save':
      saved.push(JSON.parse(JSON.stringify({ project: p, history: params.history })) as (typeof saved)[number]);
      return {};
    default:
      return {};
  }
}

async function open(loaded: Partial<Loaded> & { project: Project }): Promise<void> {
  const Holder = (): null => {
    session = useSession({ preview: { plan: { of: loaded.project.films[0]!.id }, audio: null, thumbnails: {} }, path: '/casa/x.muninn', request: null, ...loaded } as unknown as Loaded, () => undefined);
    return null;
  };
  root = createRoot(document.createElement('div'));
  await act(async () => root!.render(<Holder />));
  await rest();
}

const rest = (): Promise<void> => act(async () => void (await new Promise((r) => setTimeout(r, 5))));
const run = async (f: () => unknown): Promise<void> => {
  await act(async () => void f());
  await rest();
};
const onFile = (): Project => saved.at(-1)!.project;
const shown = (): { of: string; scenes: number } => session.preview.plan as unknown as { of: string; scenes: number };
const addChapter = (title: string) => (p: Project): Project => ({ ...p, films: [{ ...p.films[0]!, chapters: [...p.films[0]!.chapters, { title, time: 0 }] }] });
const chapters = (p: Project): string[][] => p.films.map((f) => f.chapters.map((c) => c.title));

beforeEach(() => {
  saved = [];
  calls = [];
  held = [];
  holding = () => false;
  fakeBridge({
    call: (method: string, params: Record<string, unknown>) => {
      const p = params?.project as Project;
      if (p) {
        calls.push({ method, project: p });
      }
      if (p && holding(method, p)) {
        return new Promise((resolve, reject) => held.push({ method, project: p, go: () => resolve(answer(method, params)), fail: (m) => reject(new Error(m)) }));
      }
      return Promise.resolve(answer(method, params));
    },
    onEvent: () => () => undefined,
    defaultProjectPath: () => Promise.resolve('/casa/nueva.muninn'),
  });
});

afterEach(async () => {
  await act(async () => root?.unmount());
  root = null;
  vi.unstubAllGlobals();
});

describe('a film with sections', () => {
  it('edits only the section on screen and always writes all of them', async () => {
    await open({ project: two() });
    expect([session.section, session.project.name, session.project.films.length]).toEqual(['film-1', 'La boda', 1]);
    await run(() => session.edit(addChapter('Baile')));
    // the server only ever sees one section, as a film of its own
    expect(calls.filter((c) => c.method !== 'project.save').every((c) => c.project.films.length === 1 && c.project.version === 1)).toBe(true);
    expect(onFile()).toMatchObject({ version: 2, name: 'Nuestro año', films: [{ id: 'film-1', style: 'soft' }, { id: 'film-2', style: 'energetic' }] });
    expect(chapters(onFile())).toEqual([['Baile'], []]);
    expect(isFitted(onFile().films[0]!)).toBe(true);
    expect(onFile().films[1]).toEqual(two().films[1]);
  });

  it('shows another section together with its preview, and only looking writes nothing', async () => {
    await open({ project: two() });
    holding = (m) => m === 'preview.prepare';
    await run(() => session.showSection('film-2'));
    expect([session.section, shown().of, session.opening]).toEqual(['film-1', 'film-1', 'film-2']);
    holding = () => false;
    await run(() => held[0]!.go());
    expect(session.opening).toBeNull();
    expect([session.section, session.project.name, session.project.style, shown().of, session.preview.audio]).toEqual(['film-2', 'El viaje', 'energetic', 'film-2', '/mix-film-2.wav']);
    expect([saved.length, session.saveState, session.canUndo]).toEqual([0, 'saved', false]);
    await run(() => session.edit(addChapter('Lisboa')));
    expect(chapters(onFile())).toEqual([[], ['Lisboa']]);
    expect(onFile().style).toBe('soft');
  });

  it('a section that cannot be opened leaves the other on screen, and nothing changes in the file', async () => {
    await open({ project: two() });
    holding = (m, p) => m === 'preview.prepare' && p.name === 'El viaje';
    await run(() => session.showSection('film-2'));
    await run(() => held[0]!.fail('disco lleno'));
    expect(session.opening).toBeNull();
    expect([session.section, shown().of, saved.length, session.saveState]).toEqual(['film-1', 'film-1', 0, 'saved']);
    holding = () => false;
    await run(() => session.edit(addChapter('Baile')));
    expect(chapters(onFile())).toEqual([['Baile'], []]);
  });

  it('an edit made just before changing section is not lost: the other one waits for it', async () => {
    await open({ project: two() });
    holding = (m) => m === 'project.update';
    await run(() => session.edit(addChapter('Baile')));
    let there = false;
    await run(() => void session.showSection('film-2').then(() => (there = true)));
    expect([session.section, there]).toEqual(['film-1', false]);
    holding = () => false;
    await run(() => held[0]!.go());
    expect([session.section, there]).toEqual(['film-2', true]);
    expect(chapters(onFile())).toEqual([['Baile'], []]);
    expect(isFitted(onFile().films[0]!)).toBe(true);
  });

  it('an edit made while another section is opening stays in its own', async () => {
    await open({ project: two() });
    holding = (m, p) => m === 'preview.prepare' && p.name === 'El viaje';
    await run(() => session.showSection('film-2'));
    await run(() => session.edit(addChapter('Baile')));
    expect([session.section, shown().of]).toEqual(['film-1', 'film-1']);
    expect(chapters(onFile())).toEqual([['Baile'], []]);
  });
});

describe('answers that come late', () => {
  it('go to the section they were asked for, as a step to undo, without taking anybody back to it', async () => {
    await open({ project: two() });
    const first = session;
    const base = first.current();
    await run(() => session.showSection('film-2'));
    await run(() => session.edit(addChapter('Lisboa')));
    await run(() => first.adopt({ ...base, films: [{ ...base.films[0]!, tracks: { ...base.films[0]!.tracks, visual: base.films[0]!.tracks.visual.slice(1) } }] }, base));
    expect([session.section, shown().of]).toEqual(['film-2', 'film-2']);
    expect(onFile().films.map((f) => f.tracks.visual.length)).toEqual([2, 2]);
    expect(chapters(onFile())).toEqual([[], ['Lisboa']]);
    // undoing it shows where it was
    await run(() => session.undo());
    expect(session.section).toBe('film-1');
    expect(onFile().films.map((f) => f.tracks.visual.length)).toEqual([3, 2]);
    expect(chapters(onFile())).toEqual([[], ['Lisboa']]);
  });

  it('are left out when their section is gone', async () => {
    await open({ project: two() });
    const first = session;
    const base = first.current();
    await run(() => session.editSections((d) => ({ document: removeSection(d, 'film-1') })));
    expect([session.section, onFile().version, onFile().films.length, onFile().style]).toEqual(['film-2', 1, 1, 'energetic']);
    const before = saved.length;
    await run(() => first.adopt({ ...base, seed: 9 }, base));
    await run(() => first.edit(addChapter('tarde')));
    expect(saved.length).toBe(before);
    expect(chapters(session.document)).toEqual([[]]);
  });

  it('are fitted by the server too, also in the steps made meanwhile', async () => {
    await open({ project: two() });
    const first = session;
    await run(() => session.showSection('film-2'));
    holding = (m, p) => m === 'project.update' && p.name === 'La boda';
    await run(() => first.edit(addChapter('Baile')));
    await run(() => session.edit(addChapter('Lisboa')));
    await run(() => held[0]!.go());
    expect(chapters(onFile())).toEqual([['Baile'], ['Lisboa']]);
    expect(onFile().films.every(isFitted)).toBe(true);
    await run(() => session.undo());
    expect(chapters(onFile())).toEqual([['Baile'], []]);
    expect(isFitted(onFile().films[0]!)).toBe(true);
  });
});

describe('undo goes over the whole film', () => {
  it('and shows the section it changes', async () => {
    await open({ project: two() });
    await run(() => session.edit(addChapter('Baile')));
    await run(() => session.showSection('film-2'));
    await run(() => session.edit(addChapter('Lisboa')));
    await run(() => session.undo());
    expect([session.section, chapters(onFile())]).toEqual(['film-2', [['Baile'], []]]);
    await run(() => session.undo());
    expect([session.section, shown().of, chapters(onFile())]).toEqual(['film-1', 'film-1', [[], []]]);
    await run(() => session.redo());
    await run(() => session.redo());
    expect([session.section, chapters(onFile())]).toEqual(['film-2', [['Baile'], ['Lisboa']]]);
  });

  it('brings back a section taken out, whole', async () => {
    await open({ project: two() });
    await run(() => session.showSection('film-2'));
    await run(() => session.editSections((d) => ({ document: removeSection(d, 'film-2') })));
    expect([session.section, onFile().version]).toEqual(['film-1', 1]);
    await run(() => session.undo());
    expect(onFile()).toEqual(JSON.parse(JSON.stringify(two())));
    expect(session.section).toBe('film-2');
  });

  it('when a change fails, the film goes back to how it was in all its sections', async () => {
    await open({ project: two() });
    const before = session.document;
    holding = (m) => m === 'project.update';
    await run(() => session.edit(addChapter('Baile')));
    await run(() => held[0]!.fail('se fue la luz'));
    expect(session.document).toBe(before);
    expect(session.section).toBe('film-1');
  });
});

describe('the list of sections', () => {
  it('opens on the one just made, and it is in the file at once; undoing takes it out', async () => {
    const alone = project([film('film-1', 'La boda', ['c001'])]);
    const { doc, id } = addSection(alone, { ...project([film('film-1', 'x', ['c001', 'c002'])]), style: 'travel' }, 'El viaje');
    await open({ project: alone, added: { document: doc, section: id } });
    expect(session.section).toBe(id);
    expect([session.project.name, session.project.style, session.canUndo]).toEqual(['El viaje', 'travel', true]);
    expect(onFile()).toMatchObject({ version: 2, name: 'Nuestro año', films: [{ name: 'La boda', style: 'soft' }, { name: 'El viaje', style: 'travel' }] });
    await run(() => session.undo());
    expect(session.section).toBe('film-1');
    expect(onFile()).toEqual(JSON.parse(JSON.stringify(alone)));
  });

  it('is renamed and put in another order without preparing anything again', async () => {
    await open({ project: two() });
    calls = [];
    await run(() => session.editSections((d) => ({ document: renameSection(d, 'film-2', 'Roma') })));
    await run(() => session.editSections((d) => ({ document: moveSection(d, 'film-2', -1) })));
    expect(calls.some((c) => c.method === 'preview.prepare')).toBe(false);
    expect([session.section, onFile().films.map((f) => f.name)]).toEqual(['film-1', ['Roma', 'La boda']]);
    await run(() => session.undo());
    await run(() => session.undo());
    expect(onFile()).toEqual(JSON.parse(JSON.stringify(two())));
  });

  it('scenes moved to another section are fitted in both, in one step to undo', async () => {
    await open({ project: two() });
    await run(() => session.editSections((d) => ({ document: moveScenes(d, 'film-1', ['c002'], 'film-2')!, fit: ['film-2'] })));
    expect([session.section, shown().scenes]).toEqual(['film-1', 2]);
    expect(onFile().films.map((f) => f.tracks.visual.map((c) => c.source))).toEqual([['/La boda/c001.jpg', '/La boda/c003.jpg'], ['/El viaje/c001.jpg', '/El viaje/c002.jpg', '/La boda/c002.jpg']]);
    expect(onFile().films.every(isFitted)).toBe(true);
    await run(() => session.undo());
    expect(onFile()).toEqual(JSON.parse(JSON.stringify(two())));
  });

  it('a section that could not be fitted is fitted when it is shown', async () => {
    await open({ project: two() });
    holding = (m, p) => m === 'project.update' && p.name === 'El viaje';
    await run(() => session.editSections((d) => ({ document: moveScenes(d, 'film-1', ['c002'], 'film-2')!, fit: ['film-2'] })));
    await run(() => held[0]!.fail('se paró el motor'));
    // nothing lost meanwhile: the scene is in the file
    expect(onFile().films.map((f) => f.tracks.visual.length)).toEqual([2, 3]);
    expect(isFitted(onFile().films[1]!)).toBe(false);
    holding = () => false;
    await run(() => session.showSection('film-2'));
    expect(onFile().films.every(isFitted)).toBe(true);
  });
});

describe('closing', () => {
  it('writes every section and the steps of all of them, also with a change still being applied', async () => {
    await open({ project: two() });
    await run(() => session.edit(addChapter('Baile')));
    await run(() => session.showSection('film-2'));
    holding = (m) => m === 'project.update' || m === 'preview.prepare';
    await run(() => session.edit(addChapter('Lisboa')));
    let ok = false;
    await run(() => void flushEditor().then((r) => (ok = r)));
    expect(ok).toBe(true);
    expect(chapters(onFile())).toEqual([['Baile'], ['Lisboa']]);
    expect(saved.at(-1)!.history!.past.map(chapters)).toEqual([[[], []], [['Baile'], []]]);
    expect(saved.at(-1)!.history!.past.every((p) => p.version === 2)).toBe(true);
  });
});

describe('a film of one section', () => {
  it('is the document itself: nothing is wrapped nor changed in the file', async () => {
    const alone = project([film('film-1', 'La boda', ['c001'])]);
    await open({ project: alone });
    expect(session.project).toBe(session.document);
    await run(() => session.edit((p) => ({ ...addChapter('Baile')(p), name: 'Otro' })));
    expect(session.project).toBe(session.document);
    expect(onFile()).toMatchObject({ version: 1, name: 'Otro' });
    expect('style' in onFile().films[0]!).toBe(false);
  });
});
