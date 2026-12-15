import { mkdirSync, mkdtempSync, realpathSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { afterAll, describe, expect, it, vi } from 'vitest';

vi.mock('sonner', () => ({ toast: Object.assign(() => undefined, { error: () => undefined }) }));

import { closeQuestion, FLUSH_IDLE_MS, FLUSH_MAX_MS, flushWaitLeft } from '../electron/closing';
import { FLUSH_ALIVE_EVERY_MS } from '../shared/api';
import { cacheFileFor, OutputGuard, trustedQueueOutputs } from '../electron/guards';
import { setMainLocale } from '../electron/language';
import { busyLabel, markBusy } from '../src/lib/busy';
import { mediaFolderOf } from '../src/lib/folders';
import { isTyping, ownsKey, type KeyTarget } from '../src/lib/keys';
import { deepEqual, merge3 } from '../src/lib/merge';
import { flushPresent, hasOptions, mergeSteps, saveErrorText } from '../src/lib/session';

describe('quick edits one after the other (FE-01)', () => {
  it('an update wins over nothing and over a retime, and keeps every option', () => {
    expect(mergeSteps(null, { kind: 'none' })).toEqual({ kind: 'none' });
    expect(mergeSteps({ kind: 'update', options: { durations: { a: 2 } } }, { kind: 'none' })).toEqual({ kind: 'update', options: { durations: { a: 2 } } });
    expect(mergeSteps({ kind: 'none' }, { kind: 'update' })).toEqual({ kind: 'update' });
    const timing = { photoSeconds: 3, snapToBeat: true, transitionSeconds: 'auto' } as const;
    expect(mergeSteps({ kind: 'retime', timing }, { kind: 'update', options: { style: 'soft' } })).toEqual({ kind: 'update', options: { style: 'soft' } });
    expect(mergeSteps({ kind: 'update', options: { theme: 'x' } }, { kind: 'retime', timing })).toEqual({ kind: 'update', options: { theme: 'x' } });
  });

  it('durations merge per clip (the later one wins) and the other options keep the latest value', () => {
    const merged = mergeSteps({ kind: 'update', options: { durations: { a: 2, b: 3 }, theme: 'old', shuffleTransitions: 1 } }, { kind: 'update', options: { durations: { b: null, c: 4 }, theme: 'new' } });
    expect(merged).toEqual({ kind: 'update', options: { durations: { a: 2, b: null, c: 4 }, theme: 'new', shuffleTransitions: 1 } });
  });

  it('an edit with options is a change even when the project itself does not change (FE-09)', () => {
    expect(hasOptions({ shuffleTransitions: 5 })).toBe(true);
    expect(hasOptions({})).toBe(false);
    expect(hasOptions(undefined)).toBe(false);
  });
});

describe('save errors in plain Spanish (FE-11)', () => {
  it('translates the usual reasons', () => {
    expect(saveErrorText(new Error("Access to the path '/x/y.json' is denied."))).toBe('No hay permiso para escribir en esa carpeta.');
    expect(saveErrorText(new Error('Could not find a part of the path /x'))).toBe('La carpeta del proyecto ya no existe.');
    expect(saveErrorText(new Error('No space left on device'))).toBe('El disco está lleno.');
    expect(saveErrorText(new Error('something else'))).toBe('something else');
  });
});

describe('three-way merge of a long operation with the edits made meanwhile (FE-03)', () => {
  const clip = (id: string, extra: Record<string, unknown> = {}) => ({ id, source: `/f/${id}.jpg`, duration: 3, ...extra });
  const base = { name: 'Viaje', films: [{ id: 'f', tracks: { visual: [clip('a'), clip('b'), clip('c')] } }] };

  it('keeps the rename made while photos were added', () => {
    const ours = { ...base, name: 'Viaje a Roma' };
    const theirs = { ...base, films: [{ id: 'f', tracks: { visual: [clip('a'), clip('b'), clip('c'), clip('d')] } }] };
    const r = merge3(base, ours, theirs);
    expect(r.name).toBe('Viaje a Roma');
    expect(r.films[0]!.tracks.visual.map((c) => c.id)).toEqual(['a', 'b', 'c', 'd']);
  });

  it('a scene the user removed stays removed; one the server removed (panorama) too', () => {
    const ours = { ...base, films: [{ id: 'f', tracks: { visual: [clip('a'), clip('c')] } }] };
    const theirs = { ...base, films: [{ id: 'f', tracks: { visual: [clip('pano'), clip('b')] } }] };
    expect(merge3(base, ours, theirs).films[0]!.tracks.visual.map((c) => c.id)).toEqual(['pano']);
  });

  it('the user reordering wins, and the new items go after their neighbour', () => {
    const ours = { ...base, films: [{ id: 'f', tracks: { visual: [clip('c'), clip('a'), clip('b')] } }] };
    const theirs = { ...base, films: [{ id: 'f', tracks: { visual: [clip('a'), clip('x'), clip('b'), clip('c')] } }] };
    expect(merge3(base, ours, theirs).films[0]!.tracks.visual.map((c) => c.id)).toEqual(['c', 'a', 'x', 'b']);
  });

  it('per field: both sides keep what only they changed; where both changed, the user wins', () => {
    const ours = { ...base, films: [{ id: 'f', tracks: { visual: [clip('a', { duration: 5 }), clip('b'), clip('c', { look: 'mine' })] } }] };
    const theirs = { ...base, films: [{ id: 'f', tracks: { visual: [clip('a', { look: 'auto' }), clip('b', { look: 'auto' }), clip('c', { look: 'auto' })] } }] };
    const v = merge3(base, ours, theirs).films[0]!.tracks.visual;
    expect(v[0]).toEqual(clip('a', { duration: 5, look: 'auto' }));
    expect(v[1]).toEqual(clip('b', { look: 'auto' }));
    expect(v[2]).toEqual(clip('c', { look: 'mine' }));
  });

  it('nothing edited meanwhile: the server answer as it is', () => {
    const theirs = { ...base, name: 'x' };
    expect(merge3(base, base, theirs)).toBe(theirs);
    expect(merge3(base, structuredClone(base), theirs)).toBe(theirs);
    expect(deepEqual({ a: 1, b: undefined }, { a: 1 })).toBe(true);
  });
});

describe('shortcuts and focused controls (FE-08)', () => {
  const el = (tagName: string, role: string | null = null, editable = false): KeyTarget => ({ tagName, isContentEditable: editable, getAttribute: (n) => (n === 'role' ? role : null) });
  it('text fields and selects take every key', () => {
    for (const k of ['s', 'ArrowRight', 'Delete', ' ']) {
      expect(ownsKey(el('SELECT'), k)).toBe(true);
      expect(ownsKey(el('INPUT'), k)).toBe(true);
      expect(ownsKey(el('DIV', null, true), k)).toBe(true);
    }
    expect(isTyping(el('TEXTAREA'))).toBe(true);
    expect(isTyping(el('SELECT'))).toBe(false);
  });
  it('widgets with a role take their keys; buttons only Space and Enter', () => {
    expect(ownsKey(el('SPAN', 'slider'), 'ArrowLeft')).toBe(true);
    expect(ownsKey(el('BUTTON', 'tab'), 'ArrowRight')).toBe(true);
    expect(ownsKey(el('BUTTON', 'menuitem'), 's')).toBe(true);
    expect(ownsKey(el('BUTTON'), ' ')).toBe(true);
    expect(ownsKey(el('BUTTON'), 'Enter')).toBe(true);
    expect(ownsKey(el('BUTTON'), 'Delete'), 'a scene card (a button) still deletes with Delete').toBe(false);
    expect(ownsKey(el('BUTTON'), 's')).toBe(false);
    expect(ownsKey(el('BODY'), ' ')).toBe(false);
    expect(ownsKey(null, ' ')).toBe(false);
    expect(ownsKey(el('SPAN', 'slider'), 'Escape'), 'Escape closes the panel from a slider').toBe(false);
    expect(ownsKey(el('BUTTON', 'radio'), 'Escape')).toBe(false);
    expect(ownsKey(el('INPUT'), 'Escape'), 'but ends the typing in a field').toBe(true);
  });
});

describe('"Otra versión" never analyses the home folder or the disk (FE-14)', () => {
  const home = '/home/ana';
  it('the folder all clips share', () => {
    expect(mediaFolderOf(['/home/ana/Fotos/Roma/a.jpg', '/home/ana/Fotos/Roma/dia2/b.jpg'], home)).toBe('/home/ana/Fotos/Roma');
  });
  it('one photo from elsewhere: the folder most clips come from', () => {
    expect(mediaFolderOf(['/home/ana/Fotos/Roma/a.jpg', '/home/ana/Fotos/Roma/b.jpg', '/home/ana/Descargas/c.jpg'], home)).toBe('/home/ana/Fotos/Roma');
  });
  it('never the home folder, a folder above it or a shallow folder', () => {
    expect(mediaFolderOf(['/home/ana/a.jpg', '/home/ana/b.jpg'], home)).toBeNull();
    expect(mediaFolderOf(['/home/ana/Fotos/a.jpg', '/media/usb/b.jpg'], home)).toBeNull();
    expect(mediaFolderOf(['/srv/a.jpg'], home)).toBeNull();
    expect(mediaFolderOf([], home)).toBeNull();
  });
  it('Windows paths', () => {
    expect(mediaFolderOf(['C:\\Users\\Ana\\Fotos\\Roma\\a.jpg', 'C:\\Users\\Ana\\Fotos\\Roma\\b.jpg'], 'C:\\Users\\Ana')).toBe('C:\\Users\\Ana\\Fotos\\Roma');
    expect(mediaFolderOf(['C:\\Users\\Ana\\a.jpg'], 'C:\\Users\\Ana')).toBeNull();
  });
});

describe('long work in progress (FE-17)', () => {
  it('is reported until it is cleared', () => {
    expect(busyLabel()).toBeNull();
    markBusy('export', 'Se está creando un vídeo');
    expect(busyLabel()).toBe('Se está creando un vídeo');
    markBusy('export', null);
    expect(busyLabel()).toBeNull();
  });
});

describe('main process guards (SE-1, SE-4)', () => {
  // realpath: on macOS the temp folder sits behind the /var -> /private/var link
  // the native one, as `fs.promises.realpath` in the guard: on Windows the other keeps short names («RUNNER~1»)
  const root = realpathSync.native(mkdtempSync(path.join(os.tmpdir(), 'muninn-guards-')));
  afterAll(() => rmSync(root, { recursive: true, force: true }));

  it('the server only writes where the user chose', () => {
    setMainLocale('en');
    const g = new OutputGuard();
    expect(g.check('project.save', { path: '/home/ana/.bashrc.json' })).toMatch(/can’t save to/);
    expect(g.check('project.open', { path: '/anything.json' })).toBeNull();
    g.allowFile('/home/ana/Vídeos/peli.mp4');
    expect(g.check('render.start', { out: '/home/ana/Vídeos/peli.mp4' })).toBeNull();
    expect(g.check('disc.artwork', { outDir: '/home/ana/Vídeos' }), 'next to a chosen file').toBeNull();
    expect(g.check('render.start', { out: '/home/ana/.config/autostart/x.desktop' })).toMatch(/can’t save to/);
    expect(g.check('render.start', { out: 'relative.mp4' })).toMatch(/can’t save to/);
    expect(g.check('render.start', { out: '/home/ana/Vídeos/../.ssh/x' })).toMatch(/can’t save to/);
    g.allowFolder('/home/ana/Muninn');
    expect(g.check('project.save', { path: '/home/ana/Muninn/Roma.muninn.json' })).toBeNull();
    expect(g.check('project.save', { path: '/home/ana/Muninn/Roma.muninn' }), 'the project file of 1.1').toBeNull();
    expect(g.check('project.save', { path: '/home/ana/Muninn/Roma.MUNINN' })).toBeNull();
    expect(g.check('project.save', { path: '/home/ana/Muninn/evil.sh' }), 'project files only').toMatch(/\.json/);
    g.allowExact('/data/old/viaje.muninn.json');
    expect(g.check('project.save', { path: '/data/old/viaje.muninn.json' })).toBeNull();
    expect(g.check('export.frame', { out: '/data/old/other.png' }), 'an opened project does not open its folder').toMatch(/can’t save to/);
  });

  it('every method that writes where the call says is checked (video stills, camera import, scanning)', () => {
    setMainLocale('en');
    const g = new OutputGuard();
    const project = { films: [] };
    expect(g.check('video.still', { project, clipId: 'c1', at: 1, out: '/home/u/.bashrc' })).toMatch(/can’t save/);
    expect(g.check('import.start', { deviceId: 'd', destination: '/home/u/.config/autostart' })).toMatch(/can’t save/);
    expect(g.check('import.destination', { path: '/home/u/.ssh' })).toMatch(/can’t save/);
    expect(g.check('scan.start', { destination: '/etc' })).toMatch(/can’t save/);
    // Without a place the server uses its own folders, which the page cannot pick.
    expect(g.check('video.still', { project, clipId: 'c1', at: 1 })).toBeNull();
    expect(g.check('video.still', { project, clipId: 'c1', at: 1, forFilm: true })).toBeNull();
    expect(g.check('import.start', { deviceId: 'd' })).toBeNull();
    expect(g.check('scan.start', {})).toBeNull();
    g.allowFolder('/home/u/Pictures/Imports');
    expect(g.check('import.destination', { path: '/home/u/Pictures/Imports' })).toBeNull();
    expect(g.check('import.start', { deviceId: 'd', destination: '/home/u/Pictures/Imports' })).toBeNull();
    expect(g.check('render.start', { out: '' })).toMatch(/doesn’t know where/);
    setMainLocale('es');
    expect(g.check('scan.start', { destination: '/etc' })).toMatch(/no puede guardar en \/etc/);
  });

  it('only films, pictures, sound and logs the app wrote or the user chose are opened; nothing that runs', () => {
    const g = new OutputGuard();
    g.allowFolder('/cache');
    g.allowFile('/home/u/Videos/film.mp4');
    expect(g.mayOpen('/home/u/Videos/film.mp4')).toBe(true);
    expect(g.mayOpen('/cache/logs/server.log')).toBe(true);
    // A text file of any extension can be written into the cache (subtitles.save): it must never be started.
    expect(g.mayOpen('/cache/evil.bat')).toBe(false);
    expect(g.mayOpen('/cache/evil.cmd')).toBe(false);
    expect(g.mayOpen('/home/u/Videos/film.exe')).toBe(false);
    expect(g.mayOpen('/home/u/Documents/letter.pdf')).toBe(false);
    expect(g.mayOpen('relative.mp4')).toBe(false);
    expect(g.mayOpen(42)).toBe(false);
    expect(g.mayReveal('/home/u/Videos/film.mp4')).toBe(true);
    expect(g.mayReveal('/home/u/.ssh/id_ed25519')).toBe(false);
  });

  it('a saved queue only opens places the main process itself saw chosen', () => {
    const queue = { jobs: [{ allow: ['/home/u/Videos/film.mp4', '/home/u/Videos/film.chapters.json', '/home/u/.bashrc', 7, 'relative.mp4'] }, { allow: ['/media/disc/out/x.iso'] }, { nothing: true }] };
    expect(trustedQueueOutputs(queue, { files: ['/home/u/Videos/film.mp4'], folders: ['/media/disc/out'] })).toEqual(['/home/u/Videos/film.mp4', '/home/u/Videos/film.chapters.json', '/media/disc/out/x.iso']);
    expect(trustedQueueOutputs(queue, { files: [], folders: [] })).toEqual([]);
    expect(trustedQueueOutputs('garbage', { files: ['/x'], folders: [] })).toEqual([]);
  });

  it('closing asks when the page saves too slowly or work is running, and never closes silently over them', () => {
    setMainLocale('en');
    expect(closeQuestion('late')?.message).toMatch(/still saving/);
    expect(closeQuestion({ unsaved: false, busy: 'Exporting the film' })?.message).toMatch(/^Exporting the film\./);
    expect(closeQuestion({ unsaved: true, busy: null })?.message).toMatch(/couldn’t be saved/);
    expect(closeQuestion({ unsaved: false, busy: null })).toBeNull();
    expect(closeQuestion('crashed')).toBeNull();
    setMainLocale('es');
    expect(closeQuestion('late')?.message).toMatch(/todavía está guardando/);
  });

  it('a last save that takes long but is alive is waited for, a page that stops answering is not, and nothing waits for ever (R3-7)', () => {
    // a page that hangs: asked after ten seconds, as before
    expect(flushWaitLeft(10_000, 0, 0)).toBe(0);
    // still saving (it said so two seconds ago) after thirty seconds: the wait goes on
    expect(flushWaitLeft(30_000, 0, 28_000)).toBe(8_000);
    // silent for ten seconds: asked
    expect(flushWaitLeft(40_000, 0, 30_000)).toBe(0);
    // alive, but three minutes have gone by: asked anyway
    expect(flushWaitLeft(FLUSH_MAX_MS, 0, FLUSH_MAX_MS - 1_000)).toBe(0);
    expect(FLUSH_ALIVE_EVERY_MS * 3).toBeLessThan(FLUSH_IDLE_MS);
  });

  it('muninn-file:// serves files of the cache only: no links out of it, no folders, no malformed addresses', async () => {
    const cache = path.join(root, 'cache');
    mkdirSync(path.join(cache, 'thumbs'), { recursive: true });
    const inside = path.join(cache, 'thumbs', 'a b.jpg');
    writeFileSync(inside, 'x');
    const outside = path.join(root, 'secret.txt');
    writeFileSync(outside, 'secret');
    symlinkSync(outside, path.join(cache, 'link.txt'));
    expect((await cacheFileFor(encodeURI(inside), cache))?.path).toBe(inside);
    expect(await cacheFileFor(encodeURI(path.join(cache, 'link.txt')), cache)).toBeNull();
    expect(await cacheFileFor(encodeURI(path.join(cache, 'thumbs')), cache)).toBeNull();
    expect(await cacheFileFor(encodeURI(outside), cache)).toBeNull();
    // an extra root (the folder of imported shaders and their mask pictures) is served too, with the same symlink and traversal rules
    expect((await cacheFileFor(encodeURI(outside), cache, [root]))?.path).toBe(outside);
    expect(await cacheFileFor(encodeURI(outside), cache, [path.join(root, 'no-such-folder')])).toBeNull();
    expect(await cacheFileFor(`${encodeURI(cache)}/%2e%2e/secret.txt`, cache)).toBeNull();
    expect(await cacheFileFor('%E0%A4%A', cache)).toBeNull();
    expect(await cacheFileFor(encodeURI(path.join(cache, 'missing.jpg')), cache)).toBeNull();
  });
});

describe('closing the window saves the edits at once (review #3)', () => {
  it('writes the present without waiting, and writes again when it changed meanwhile', async () => {
    const dirty = { current: true };
    const saves: number[] = [];
    let n = 0;
    // The first save lands while the server's fitted copy replaced the present: still dirty, so it is written again.
    const ok = await flushPresent(dirty, async () => {
      saves.push(++n);
      dirty.current = n < 2;
    }, () => undefined);
    expect(ok).toBe(true);
    expect(saves).toEqual([1, 2]);
  });

  it('does nothing when everything is on disk, and reports a failed save', async () => {
    let called = false;
    expect(await flushPresent({ current: false }, async () => {
      called = true;
    }, () => undefined)).toBe(true);
    expect(called).toBe(false);
    const failures: unknown[] = [];
    expect(await flushPresent({ current: true }, () => Promise.reject(new Error('disk full')), (e) => failures.push(e))).toBe(false);
    expect(failures).toHaveLength(1);
  });
});
