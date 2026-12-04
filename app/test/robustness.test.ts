import { mkdirSync, mkdtempSync, realpathSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { afterAll, describe, expect, it, vi } from 'vitest';

vi.mock('sonner', () => ({ toast: Object.assign(() => undefined, { error: () => undefined }) }));

import { cacheFileFor, OutputGuard } from '../electron/guards';
import { busyLabel, markBusy } from '../src/lib/busy';
import { mediaFolderOf } from '../src/lib/folders';
import { isTyping, ownsKey, type KeyTarget } from '../src/lib/keys';
import { deepEqual, merge3 } from '../src/lib/merge';
import { hasOptions, mergeSteps, saveErrorText } from '../src/lib/session';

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
  const root = realpathSync(mkdtempSync(path.join(os.tmpdir(), 'muninn-guards-')));
  afterAll(() => rmSync(root, { recursive: true, force: true }));

  it('the server only writes where the user chose', () => {
    const g = new OutputGuard();
    expect(g.check('project.save', { path: '/home/ana/.bashrc.json' })).toMatch(/may not write/);
    expect(g.check('project.open', { path: '/anything.json' })).toBeNull();
    g.allowFile('/home/ana/Vídeos/peli.mp4');
    expect(g.check('render.start', { out: '/home/ana/Vídeos/peli.mp4' })).toBeNull();
    expect(g.check('disc.artwork', { outDir: '/home/ana/Vídeos' }), 'next to a chosen file').toBeNull();
    expect(g.check('render.start', { out: '/home/ana/.config/autostart/x.desktop' })).toMatch(/may not write/);
    expect(g.check('render.start', { out: 'relative.mp4' })).toMatch(/may not write/);
    expect(g.check('render.start', { out: '/home/ana/Vídeos/../.ssh/x' })).toMatch(/may not write/);
    g.allowFolder('/home/ana/Muninn');
    expect(g.check('project.save', { path: '/home/ana/Muninn/Roma.muninn.json' })).toBeNull();
    expect(g.check('project.save', { path: '/home/ana/Muninn/evil.sh' }), 'project files only').toMatch(/\.json/);
    g.allowExact('/data/old/viaje.muninn.json');
    expect(g.check('project.save', { path: '/data/old/viaje.muninn.json' })).toBeNull();
    expect(g.check('export.frame', { out: '/data/old/other.png' }), 'an opened project does not open its folder').toMatch(/may not write/);
  });

  it('muninn-file:// serves files of the cache only: no links out of it, no folders, no malformed addresses', () => {
    const cache = path.join(root, 'cache');
    mkdirSync(path.join(cache, 'thumbs'), { recursive: true });
    const inside = path.join(cache, 'thumbs', 'a b.jpg');
    writeFileSync(inside, 'x');
    const outside = path.join(root, 'secret.txt');
    writeFileSync(outside, 'secret');
    symlinkSync(outside, path.join(cache, 'link.txt'));
    expect(cacheFileFor(encodeURI(inside), cache)).toBe(inside);
    expect(cacheFileFor(encodeURI(path.join(cache, 'link.txt')), cache)).toBeNull();
    expect(cacheFileFor(encodeURI(path.join(cache, 'thumbs')), cache)).toBeNull();
    expect(cacheFileFor(encodeURI(outside), cache)).toBeNull();
    // an extra root (the folder of imported shaders and their mask pictures) is served too, with the same symlink and traversal rules
    expect(cacheFileFor(encodeURI(outside), cache, [root])).toBe(outside);
    expect(cacheFileFor(encodeURI(outside), cache, [path.join(root, 'no-such-folder')])).toBeNull();
    expect(cacheFileFor(`${encodeURI(cache)}/%2e%2e/secret.txt`, cache)).toBeNull();
    expect(cacheFileFor('%E0%A4%A', cache)).toBeNull();
    expect(cacheFileFor(encodeURI(path.join(cache, 'missing.jpg')), cache)).toBeNull();
  });
});
