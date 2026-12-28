// @vitest-environment happy-dom
import * as React from 'react';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { musicSongs } from '../src/lib/edit';
import { arrangeSongs, NEW_MUSIC, withAdded } from '../src/lib/musicEdit';
import { flushEditor, useSession, type Session } from '../src/lib/session';
import { moveScenes } from '../src/lib/sections';
import { moveSong } from '../src/lib/timeline';
import type { Film, Loaded, Project, Song } from '../src/lib/types';
import { fakeBridge } from './fakeBridge';

// Leaving, closing or changing section while the engine puts the film together on its new songs: what reaches the file is always a film that is made.

const song = (name: string, duration = 20): Song => ({ file: `/${name}.mp3`, in: 0, duration });
const film = (id: string, songs: Song[]): Film => ({ id, name: id, tracks: { visual: [], audio: [{ id: 'music', kind: 'music', volume: 1, songs }] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }) as unknown as Film;
const project = (...films: Film[]): Project => ({ version: films.length > 1 ? 2 : 1, name: 'Navidad', seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films }) as unknown as Project;
/** The last song is cut short, as the automatic edit does. */
const one = (): Project => project(film('f1', [song('a'), song('b'), song('c', 9)]));

interface Call {
  method: string;
  params: Record<string, unknown>;
  go: () => void;
  fail: (message: string) => void;
}
let session!: Session;
let root: Root | null = null;
let held: Call[] = [];
let holding: (method: string) => boolean = () => false;
let calls: { method: string; params: Record<string, unknown> }[] = [];
let saved: { project: Project; history?: { past: Project[] } }[] = [];

/** The engine reads the songs that come without a length. */
const make = (p: Project): Project => ({ ...p, films: p.films.map((f) => ({ ...f, tracks: { ...f.tracks, audio: f.tracks.audio.map((a) => ({ ...a, songs: a.songs.map((s) => ({ ...s, duration: s.duration || 20 })) })) } })) });
function answer(method: string, params: Record<string, unknown>): unknown {
  if (method === 'project.update') {
    return { project: make(params.project as Project) };
  }
  if (method === 'project.save') {
    saved.push(JSON.parse(JSON.stringify(params)) as (typeof saved)[number]);
    return {};
  }
  return method === 'preview.prepare' ? { plan: {}, audio: null, thumbnails: {} } : {};
}
const rest = (): Promise<void> => act(async () => void (await new Promise((r) => setTimeout(r, 5))));
const run = async (f: () => unknown): Promise<void> => {
  await act(async () => void f());
  await rest();
};
const lengths = (p: Project, i = 0): [string, number][] => musicSongs(p.films[i]!).map((s) => [s.file, s.duration]);
const music = (change: (songs: Song[]) => Song[]): void => session.edit((p) => arrangeSongs(p, change), NEW_MUSIC);
/** Asks for everything to be saved and says what came of it, without waiting for it. */
const asking = (save: () => Promise<boolean>): { done: boolean | null } => {
  const reply: { done: boolean | null } = { done: null };
  void save().then((ok) => (reply.done = ok));
  return reply;
};

async function open(p: Project, extra: Partial<Loaded> = {}): Promise<void> {
  const Holder = (): null => {
    session = useSession({ project: p, preview: { plan: {}, audio: null, thumbnails: {} }, path: '/casa/x.muninn', request: null, ...extra } as unknown as Loaded, () => undefined);
    return null;
  };
  root = createRoot(document.createElement('div'));
  await act(async () => root!.render(<Holder />));
  await rest();
}

beforeEach(() => {
  held = [];
  holding = () => false;
  calls = [];
  saved = [];
  fakeBridge({
    call: (method: string, params: Record<string, unknown>) => {
      calls.push({ method, params });
      return holding(method) ? new Promise((resolve, reject) => held.push({ method, params, go: () => resolve(answer(method, params)), fail: (m) => reject(new Error(m)) })) : Promise.resolve(answer(method, params));
    },
    onEvent: () => () => undefined,
  });
});
afterEach(async () => {
  await act(async () => root?.unmount());
  root = null;
  vi.unstubAllGlobals();
});

describe('leaving while the film is put together on its new songs', () => {
  it('waits for the engine, not for the preview, and writes the film it made', async () => {
    await open(one());
    holding = (m) => m === 'project.update' || m === 'preview.prepare';
    await run(() => music((s) => moveSong(s, 2, 0)));
    const leaving = asking(flushEditor);
    await rest();
    expect(saved, 'nothing half made is written meanwhile').toEqual([]);
    expect(leaving.done).toBeNull();
    await run(() => held[0]!.go());
    expect(leaving.done).toBe(true);
    expect(held.at(-1)!.method, 'the preview is still being prepared').toBe('preview.prepare');
    expect(lengths(saved.at(-1)!.project)).toEqual([['/c.mp3', 20], ['/a.mp3', 20], ['/b.mp3', 20]]);
  });

  it('Ctrl+S waits for it too', async () => {
    await open(one());
    holding = (m) => m === 'project.update';
    await run(() => music((s) => moveSong(s, 2, 0)));
    const saving = asking(() => session.saveNow());
    await rest();
    expect(saved).toEqual([]);
    await run(() => held[0]!.go());
    expect(saving.done).toBe(true);
    saved.forEach((w) => expect(lengths(w.project)[0]).toEqual(['/c.mp3', 20]));
  });

  it('writes the film as it was when the new songs cannot be used', async () => {
    await open(one());
    holding = (m) => m === 'project.update';
    await run(() => music((s) => withAdded(s, [song('rota', 0)])));
    const leaving = asking(flushEditor);
    await run(() => held[0]!.fail('damaged file'));
    expect(leaving.done).toBe(true);
    expect(lengths(saved.at(-1)!.project)).toEqual([['/a.mp3', 20], ['/b.mp3', 20], ['/c.mp3', 9]]);
  });

  it('writes the film as it is on screen when the preview fails after leaving was called off', async () => {
    // (a `.muninn` is written again anyway, for its undo steps)
    await open(one(), { path: '/casa/x.muninn.json' });
    holding = (m) => m === 'preview.prepare';
    await run(() => music((s) => moveSong(s, 2, 0)));
    await run(flushEditor);
    await run(() => held[0]!.fail('disco lleno'));
    expect(lengths(session.project)[2]).toEqual(['/c.mp3', 9]);
    await run(flushEditor);
    expect(lengths(saved.at(-1)!.project)[2]).toEqual(['/c.mp3', 9]);
  });

  it('an editor that goes away without asking still leaves a film that is made', async () => {
    await open(one());
    holding = (m) => m === 'project.update';
    await run(() => music((s) => moveSong(s, 2, 0)));
    await act(async () => root!.unmount());
    root = null;
    await rest();
    expect(saved).toEqual([]);
    held.forEach((h) => h.go());
    await rest();
    expect(lengths(saved.at(-1)!.project)[0]).toEqual(['/c.mp3', 20]);
  });

  it('any other edit is still written at once', async () => {
    await open(one());
    holding = (m) => m === 'project.update';
    await run(() => session.edit((p) => ({ ...p, name: 'Reyes' })));
    await run(flushEditor);
    expect(saved.at(-1)!.project.name).toBe('Reyes');
  });
});

describe('songs that arrive for a section that is no longer on screen', () => {
  const two = (): Project => project(film('f1', [song('a'), song('b', 9)]), film('f2', [song('z')]));

  it('leaving waits for the engine to put them in', async () => {
    await open(two());
    const first = session;
    await run(() => session.showSection('f2'));
    holding = (m) => m === 'project.update';
    await run(() => first.edit((p) => arrangeSongs(p, (s) => withAdded(s, [song('c', 0)])), NEW_MUSIC));
    const leaving = asking(flushEditor);
    await rest();
    expect(saved).toEqual([]);
    await run(() => held[0]!.go());
    expect(leaving.done).toBe(true);
    expect(lengths(saved.at(-1)!.project)).toEqual([['/a.mp3', 20], ['/b.mp3', 20], ['/c.mp3', 20]]);
  });

  it('a song that cannot be used leaves that section as it was', async () => {
    await open(two());
    const first = session;
    await run(() => session.showSection('f2'));
    holding = (m) => m === 'project.update';
    await run(() => first.edit((p) => arrangeSongs(p, (s) => withAdded(s, [song('rota', 0)])), NEW_MUSIC));
    await run(() => held[0]!.fail('damaged file'));
    await run(flushEditor);
    expect(lengths(session.document)).toEqual([['/a.mp3', 20], ['/b.mp3', 9]]);
    expect(lengths(saved.at(-1)!.project)).toEqual([['/a.mp3', 20], ['/b.mp3', 9]]);
  });
});

describe('a change of music that does not go ahead', () => {
  it('is told apart from one that does', async () => {
    await open(one());
    await run(() => music((s) => moveSong(s, 2, 0)));
    expect(session.wentBack).toBe(0);
    holding = (m) => m === 'project.update';
    await run(() => music((s) => withAdded(s, [song('rota', 0)])));
    await run(() => held[0]!.fail('damaged file'));
    expect(session.wentBack).toBe(1);
  });
});

describe('an undo step kept in the file from before the engine had answered', () => {
  it('is put together when the person goes back to it', async () => {
    const quick = project(film('f1', [song('c', 0), song('a'), song('b')]));
    await open(one(), { history: { version: 1, past: [quick], future: [] } } as unknown as Partial<Loaded>);
    await run(() => session.undo());
    const update = calls.find((c) => c.method === 'project.update');
    expect(update?.params).toMatchObject({ newMusic: true });
    expect(lengths(session.project)[0]).toEqual(['/c.mp3', 20]);
  });
});

describe('a film whose songs were changed, left right after an edit of its scenes', () => {
  const scenes = (ids: string[]): Film['tracks']['visual'] => ids.map((id) => ({ id, kind: 'photo', source: `/${id}.jpg`, duration: 4 })) as unknown as Film['tracks']['visual'];
  const laid = (f: Film): Film => ({ ...f, timedTo: { songs: [], arranged: true, scenes: f.tracks.visual.map((c, i) => ({ id: c.id, start: i * 4, seconds: 4 })) } });
  const arranged = (id = 'f1', ids = ['a', 'b', 'c', 'd']): Film => laid({ ...film(id, [song('x')]), tracks: { ...film(id, [song('x')]).tracks, visual: scenes(ids) } } as Film);
  const without = (...ids: string[]) => (p: Project): Project => ({ ...p, films: p.films.map((f, i) => (i === 0 ? { ...f, tracks: { ...f.tracks, visual: f.tracks.visual.filter((c) => !ids.includes(c.id)) } } : f)) });
  /** The scenes a film has and the ones the engine wrote down. */
  const both = (p: Project, i = 0): string[] => [p.films[i]!.tracks.visual.map((c) => c.id).join(''), p.films[i]!.timedTo!.scenes!.map((s) => s.id).join('')];
  beforeEach(() => {
    const plain = make;
    fakeBridge({
      call: (method: string, params: Record<string, unknown>) => {
        calls.push({ method, params });
        const reply = (): unknown => (method === 'project.update' ? { project: { ...plain(params.project as Project), films: plain(params.project as Project).films.map(laid) } } : answer(method, params));
        return holding(method) ? new Promise((resolve, reject) => held.push({ method, params, go: () => resolve(reply()), fail: (m) => reject(new Error(m)) })) : Promise.resolve(reply());
      },
      onEvent: () => () => undefined,
    });
  });

  it('is written once the engine has put what is over the scenes on them, and not before', async () => {
    await open(project(arranged()));
    holding = (m) => m === 'project.update' || m === 'preview.prepare';
    await run(() => session.edit(without('b', 'c')));
    const leaving = asking(flushEditor);
    await rest();
    expect(saved).toEqual([]);
    expect(leaving.done).toBeNull();
    await run(() => held[0]!.go());
    expect(leaving.done).toBe(true);
    expect(both(saved.at(-1)!.project)).toEqual(['ad', 'ad']);
  });

  it('with Ctrl+S, a second edit meanwhile, and an editor that goes away without asking', async () => {
    await open(project(arranged()));
    holding = (m) => m === 'project.update';
    await run(() => session.edit(without('b')));
    const saving = asking(() => session.saveNow());
    await run(() => session.edit(without('c')));
    expect(saved).toEqual([]);
    // (the first question was called off: its answer comes to nothing)
    await run(() => held[0]!.fail('cancelled'));
    expect(saved).toEqual([]);
    await run(() => held.at(-1)!.go());
    expect(saving.done).toBe(true);
    saved.forEach((w) => expect(both(w.project)).toEqual(['ad', 'ad']));

    await run(() => session.edit(without('d')));
    const before = saved.length;
    await act(async () => root!.unmount());
    root = null;
    await rest();
    expect(saved).toHaveLength(before);
    held.forEach((h) => h.go());
    await rest();
    expect(both(saved.at(-1)!.project)).toEqual(['a', 'a']);
  });

  it('keeps the edit when the engine cannot fit it and the editor is gone', async () => {
    await open(project(arranged()));
    holding = (m) => m === 'project.update';
    await run(() => session.edit(without('b')));
    await act(async () => root!.unmount());
    root = null;
    await rest();
    held.forEach((h) => h.fail('the engine stopped'));
    await rest();
    expect(both(saved.at(-1)!.project)[0]).toBe('acd');
  });

  it('also when the scenes went to a section that is not on screen', async () => {
    await open(project(arranged(), arranged('f2', ['e', 'g'])));
    const doc = session.document;
    holding = (m) => m === 'project.update';
    const next = moveScenes(doc, 'f1', ['b'], 'f2')!;
    await run(() => session.editSections(() => ({ document: next, fit: ['f2'] })));
    const leaving = asking(flushEditor);
    await rest();
    expect(leaving.done).toBeNull();
    held.forEach((h) => h.go());
    await rest();
    expect(leaving.done).toBe(true);
    const last = saved.at(-1)!.project;
    [0, 1].forEach((i) => expect(both(last, i)[0]).toBe(both(last, i)[1]));
    expect(both(last)[0]).toBe('acd');
    expect(last.films[1]!.tracks.visual).toHaveLength(3);
  });

  it('undo and redo give the film the engine had made, with nothing asked of it again', async () => {
    await open(project(arranged()));
    await run(() => session.edit(without('b', 'c')));
    const asked = calls.filter((c) => c.method === 'project.update').length;
    await run(() => session.undo());
    expect(both(session.project)).toEqual(['abcd', 'abcd']);
    await run(() => session.redo());
    expect(both(session.project)).toEqual(['ad', 'ad']);
    expect(calls.filter((c) => c.method === 'project.update')).toHaveLength(asked);
  });

  it('a step of the file from before the engine had answered is put together when the person goes back or forward to it', async () => {
    const half = without('b')(project(arranged()));
    await open(project(arranged()), { history: { version: 1, past: [half], future: [half] } } as unknown as Partial<Loaded>);
    await run(() => session.undo());
    expect(both(session.project)).toEqual(['acd', 'acd']);
    await run(() => session.redo());
    await run(() => session.redo());
    expect(both(session.project)).toEqual(['acd', 'acd']);
  });
});
