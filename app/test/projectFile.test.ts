import { describe, expect, it } from 'vitest';
import { pushHistory, startHistory } from '../src/lib/edit';
import { copyName, HISTORY_SAVE_EVERY_MS, historyDue, isPackagePath, isProjectFile, restoredHistory, SAVED_HISTORY_STEPS, savedHistory } from '../src/lib/projectFile';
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
