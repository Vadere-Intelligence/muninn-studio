import { describe, expect, it } from 'vitest';
import { pushHistory, startHistory } from '../src/lib/edit';
import { copyName, flushProject, noticeMustStay, packageLines, fullSaveDue, HISTORY_SAVE_EVERY_MS, historyDue, isPackagePath, isProjectFile, restoredHistory, SAVED_HISTORY_STEPS, savedHistory, type SaveRefs, writeProject } from '../src/lib/projectFile';
import type { Project } from '../src/lib/types';

const project = (name: string): Project => ({ name, films: [] }) as unknown as Project;

describe('the .muninn project file', () => {
  it('tells a package from an old project', () => {
    expect(isPackagePath('/home/p/Viaje.muninn')).toBe(true);
    expect(isPackagePath('C:\\films\\Viaje.MUNINN')).toBe(true);
    expect(isPackagePath('/home/p/Viaje.muninn.json')).toBe(false);
    expect(isPackagePath(null)).toBe(false);
    expect(isProjectFile('/home/p/Viaje.muninn')).toBe(true);
    expect(isProjectFile('/home/p/Viaje.muninn.json')).toBe(true);
    expect(isProjectFile('/home/p/foto.jpg')).toBe(false);
  });

  it('saves the nearest undo and redo steps and brings them back around the opened project', () => {
    let h = startHistory(project('0'));
    for (let i = 1; i <= SAVED_HISTORY_STEPS + 10; i++) {
      h = pushHistory(h, project(String(i)));
    }
    const saved = savedHistory(h);
    expect(saved.past).toHaveLength(SAVED_HISTORY_STEPS);
    expect(saved.past.at(-1)?.name).toBe(String(SAVED_HISTORY_STEPS + 9));
    // through JSON, as it goes to disk
    const back = restoredHistory(project('opened'), JSON.parse(JSON.stringify(saved)));
    expect(back.present.name).toBe('opened');
    expect(back.past.map((p) => p.name)).toEqual(saved.past.map((p) => p.name));
    expect(back.future).toEqual([]);
  });

  it('keeps the redo steps too', () => {
    const h = { past: [project('a')], present: project('b'), future: [project('c'), project('d')] };
    const back = restoredHistory(project('b'), savedHistory(h));
    expect(back.past.map((p) => p.name)).toEqual(['a']);
    expect(back.future.map((p) => p.name)).toEqual(['c', 'd']);
  });

  it('leaves out the farthest steps when the history would be too big, nearest undo and redo first', () => {
    const big = (name: string): Project => ({ name, films: [], pad: 'x'.repeat(1000) }) as unknown as Project;
    const h = { past: ['p1', 'p2', 'p3', 'p4'].map(big), present: big('now'), future: ['f1', 'f2', 'f3'].map(big) };
    const size = JSON.stringify(big('p1')).length;
    const saved = savedHistory(h, SAVED_HISTORY_STEPS, size * 3 + 10);
    expect(saved.past.map((p) => p.name)).toEqual(['p3', 'p4']);
    expect(saved.future.map((p) => p.name)).toEqual(['f1']);
    // a budget that fits everything keeps everything
    const all = savedHistory(h, SAVED_HISTORY_STEPS, size * 100);
    expect(all.past).toHaveLength(4);
    expect(all.future).toHaveLength(3);
  });

  it('opens without undo steps when the saved history cannot be read', () => {
    const present = project('p');
    for (const bad of [null, 'x', 42, {}, { version: 2, past: [project('a')] }, { version: 1, past: 'no' }]) {
      const h = restoredHistory(present, bad);
      expect(h).toEqual({ past: [], present, future: [] });
    }
    // steps that are not projects are left out
    expect(restoredHistory(present, { version: 1, past: [project('a'), { nope: true }, null], future: [] }).past.map((p) => p.name)).toEqual(['a']);
  });

  it('sends the history with a save when closing, or once a minute', () => {
    const file = '/p/Viaje.muninn';
    expect(historyDue(file, null, 1000, false)).toBe(true);
    expect(historyDue(file, 1000, 1000 + HISTORY_SAVE_EVERY_MS - 1, false)).toBe(false);
    expect(historyDue(file, 1000, 1000 + HISTORY_SAVE_EVERY_MS, false)).toBe(true);
    expect(historyDue(file, 1000, 1001, true)).toBe(true);
    // an old .muninn.json has no place for it
    expect(historyDue('/p/Viaje.muninn.json', null, 1000, true)).toBe(false);
  });

  it('names a copy after the film', () => {
    expect(copyName('Viaje a Roma', 'copia')).toBe('Viaje a Roma (copia)');
    expect(copyName('  ', 'copy')).toBe('Muninn (copy)');
  });
});

describe('closing a film writes what automatic saves left out (R2-6)', () => {
  it('a full save when the history or the objects removed from videos are not in the file yet', () => {
    expect(fullSaveDue('/a/Viaje.muninn', false, false, true)).toBe(true);
    expect(fullSaveDue('/a/Viaje.muninn', false, true, false)).toBe(true);
    expect(fullSaveDue('/a/Viaje.muninn', false, false, false)).toBe(false);
    // a dirty project is saved whole anyway; an old .muninn.json has neither
    expect(fullSaveDue('/a/Viaje.muninn', true, true, true)).toBe(false);
    expect(fullSaveDue('/a/Viaje.muninn.json', false, true, true)).toBe(false);
    expect(fullSaveDue(null, false, true, true)).toBe(false);
  });
});

describe('the session’s saves as the editor runs them (R2-6, R3-4, R3-6)', () => {
  function session(path: string | null, replies: Array<{ resultsLeftOut?: boolean }> = []) {
    const calls: Array<Record<string, unknown>> = [];
    const present = project('Viaje');
    const refs: SaveRefs = {
      path: { current: path },
      savedTo: { current: path },
      history: { current: pushHistory(startHistory(project('antes')), present) },
      historySentAt: { current: null },
      historyStale: { current: false },
      resultsLeftOut: { current: false },
      dirty: { current: true },
    };
    const io = {
      save: (params: Record<string, unknown>) => {
        calls.push(params);
        return Promise.resolve(replies.shift() ?? { resultsLeftOut: false });
      },
      defaultPath: (name: string) => Promise.resolve(`/films/${name}.muninn`),
      pathChosen: () => undefined,
    };
    const persist = (full: boolean, now = 0) => writeProject(io, refs, refs.history.current.present, full, now, 'Muninn').then(() => undefined);
    return { refs, calls, persist };
  }

  it('an automatic save that leaves results out makes closing write the whole file, with them', async () => {
    const s = session('/films/Viaje.muninn', [{ resultsLeftOut: false }, { resultsLeftOut: true }]);
    await s.persist(false);
    await s.persist(false, HISTORY_SAVE_EVERY_MS / 2);
    expect(s.calls.map((c) => c.autosave)).toEqual([true, true]);
    expect(s.refs.resultsLeftOut.current).toBe(true);
    expect(s.refs.dirty.current).toBe(false);

    const failed: unknown[] = [];
    expect(await flushProject(s.refs, () => s.persist(true), (e) => failed.push(e))).toBe(true);
    expect(failed).toEqual([]);
    // closing: one full save, with the history and the results
    expect(s.calls).toHaveLength(3);
    expect(s.calls[2]).toMatchObject({ autosave: false });
    expect(s.calls[2]!.history).toBeTruthy();
    expect(s.refs.resultsLeftOut.current).toBe(false);
  });

  it('nothing left out and nothing unsaved: closing writes nothing more', async () => {
    const s = session('/films/Viaje.muninn');
    await s.persist(true);
    expect(await flushProject(s.refs, () => s.persist(true), () => undefined)).toBe(true);
    expect(s.calls).toHaveLength(1);
  });

  it('a full save that fails is said, and closing does not go on as if it were saved', async () => {
    const s = session('/films/Viaje.muninn', [{ resultsLeftOut: true }]);
    await s.persist(false);
    const failed: unknown[] = [];
    expect(await flushProject(s.refs, () => Promise.reject(new Error('disk full')), (e) => failed.push(e))).toBe(false);
    expect(failed).toHaveLength(1);
  });

  it('«Guardar en otro sitio» tells the server the file it comes from, once (R3-4)', async () => {
    const s = session('/usb/Viaje.muninn');
    await s.persist(false);
    expect(s.calls[0]!.source).toBeUndefined();
    s.refs.path.current = '/home/Viaje.muninn';
    await s.persist(false);
    expect(s.calls[1]).toMatchObject({ path: '/home/Viaje.muninn', source: '/usb/Viaje.muninn' });
    await s.persist(false);
    expect(s.calls[2]!.source).toBeUndefined();
  });

  it('a new film gets its file on its first save', async () => {
    const s = session(null);
    await s.persist(false);
    expect(s.calls[0]).toMatchObject({ path: '/films/Viaje.muninn' });
    expect(s.refs.path.current).toBe('/films/Viaje.muninn');
    expect(s.calls[0]!.source).toBeUndefined();
  });
});

describe('what opening a `.muninn` says about its photos stays in sight (R3-5)', () => {
  it('a file that stops carrying its photos, or keeps some only inside, waits for «Entendido»', () => {
    expect(noticeMustStay({ keptInside: 0, includedMedia: true, mediaFolders: [] })).toBe(true);
    expect(noticeMustStay({ keptInside: 3, includedMedia: false, mediaFolders: [] })).toBe(true);
    expect(noticeMustStay({ keptInside: 0, includedMedia: false, mediaFolders: [] })).toBe(false);
    expect(noticeMustStay(null)).toBe(false);
  });

  it('«Fichero del proyecto» keeps a line of it', () => {
    expect(packageLines({ keptInside: 3, includedMedia: true, mediaFolders: ['/a'] })).toEqual([{ key: 'editor.projectFile.keptInside', count: 3 }, { key: 'editor.projectFile.mediaNotInside' }]);
    expect(packageLines({ keptInside: 0, includedMedia: false, mediaFolders: [] })).toEqual([]);
    expect(packageLines(undefined)).toEqual([]);
  });
});
