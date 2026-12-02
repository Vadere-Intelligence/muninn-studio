import { describe, expect, it } from 'vitest';
import {
  EMPTY_SELECTION,
  activeFilterCount,
  asSmartFilter,
  cleanFilter,
  clickSelect,
  faceCrop,
  formatBytes,
  formatDay,
  gridLayout,
  parseTags,
  personLabel,
  pruneSelection,
  scanLabel,
  scrollToRow,
  shortPlace,
  visibleRows,
} from '../src/lib/library';

describe('filters', () => {
  it('counts what narrows the grid, not where you are', () => {
    expect(activeFilterCount({})).toBe(0);
    expect(activeFilterCount({ albumId: 3, sort: 'name', folderId: 2 })).toBe(0);
    expect(activeFilterCount({ text: ' playa ', minRating: 3, people: [1, 2], tags: ['a'], kind: 'video', place: 'Lisboa', from: '2024-01-01' })).toBe(8);
    expect(activeFilterCount({ text: '   ', minRating: 0 })).toBe(0);
  });

  it('drops empty fields and keeps a sort', () => {
    expect(cleanFilter({ text: '  ', years: [], minRating: 0, kind: null, albumId: null })).toEqual({ sort: 'date-desc' });
    expect(cleanFilter({ text: ' mar ', tags: ['x'], minRating: 4, sort: 'rating' })).toEqual({ text: 'mar', tags: ['x'], minRating: 4, sort: 'rating' });
  });

  it('a smart album keeps the filters but not the album or the folder', () => {
    expect(asSmartFilter({ text: 'a', albumId: 2, folderId: 1, sort: 'name', minRating: 3 })).toEqual({ text: 'a', minRating: 3 });
  });

  it('writes places and days in Spanish', () => {
    expect(shortPlace('Lisboa, Lisboa, Portugal')).toBe('Lisboa, Portugal');
    expect(shortPlace('Madrid')).toBe('Madrid');
    expect(formatDay(Date.UTC(2024, 7, 3) / 1000)).toBe('3 de agosto de 2024');
    expect(formatDay(Date.UTC(2024, 7, 3) / 1000, false)).toBe('agosto de 2024');
    expect(formatDay(null)).toBe('Sin fecha');
    expect(formatBytes(512)).toBe('512 B');
    expect(formatBytes(1536)).toBe('1,5 KB');
    expect(formatBytes(5 * 1024 * 1024 * 1024)).toBe('5,0 GB');
  });

  it('splits tags typed with commas and hashes', () => {
    expect(parseTags('familia, #playa,\n  verano 24 ,familia,')).toEqual(['familia', 'playa', 'verano 24']);
    expect(parseTags('   ')).toEqual([]);
  });
});

describe('virtual grid', () => {
  it('fills the width with square cells', () => {
    const g = gridLayout(1000, 150, 6);
    expect(g.columns).toBe(6);
    expect(g.cell * g.columns + g.gap * (g.columns - 1)).toBeLessThanOrEqual(1000);
    expect(g.cell * g.columns + g.gap * (g.columns - 1)).toBeGreaterThan(1000 - g.columns);
    expect(gridLayout(100).columns).toBe(2);
    expect(gridLayout(0).cell).toBeGreaterThan(0);
  });

  it('mounts only the rows near the viewport, even with thousands of items', () => {
    const g = gridLayout(1200, 150, 6);
    const count = 20_000;
    const top = visibleRows(0, 700, g.rowHeight, count, g.columns);
    expect(top.start).toBe(0);
    expect((top.end - top.start) * g.columns).toBeLessThan(150);
    expect(top.rows).toBe(Math.ceil(count / g.columns));
    const middle = visibleRows(g.rowHeight * 1000, 700, g.rowHeight, count, g.columns);
    expect(middle.start).toBe(997);
    expect(middle.end - middle.start).toBeLessThan(15);
    const end = visibleRows(1e9, 700, g.rowHeight, count, g.columns);
    expect(end.end).toBe(top.rows);
    expect(visibleRows(0, 700, g.rowHeight, 0, g.columns)).toEqual({ start: 0, end: 0, rows: 0 });
    expect(visibleRows(0, 700, g.rowHeight, 1, g.columns).end).toBe(1);
  });

  it('scrolls only when the row is out of view', () => {
    expect(scrollToRow(2, 0, 500, 100)).toBeNull();
    expect(scrollToRow(8, 0, 500, 100)).toBe(400);
    expect(scrollToRow(1, 300, 500, 100)).toBe(100);
  });
});

describe('selection', () => {
  const order = [10, 11, 12, 13, 14, 15];
  it('a plain click selects one and the same click again clears it', () => {
    const a = clickSelect(EMPTY_SELECTION, order, 12, {});
    expect(a).toEqual({ ids: [12], anchor: 12 });
    expect(clickSelect(a, order, 12, {})).toEqual(EMPTY_SELECTION);
    expect(clickSelect(a, order, 13, {})).toEqual({ ids: [13], anchor: 13 });
  });

  it('ctrl toggles and shift selects a range from the anchor', () => {
    let s = clickSelect(EMPTY_SELECTION, order, 11, {});
    s = clickSelect(s, order, 14, { toggle: true });
    expect(s.ids).toEqual([11, 14]);
    s = clickSelect(s, order, 11, { toggle: true });
    expect(s.ids).toEqual([14]);
    const r = clickSelect({ ids: [11], anchor: 11 }, order, 14, { shift: true });
    expect(r.ids).toEqual([11, 12, 13, 14]);
    expect(clickSelect({ ids: [14], anchor: 14 }, order, 11, { shift: true }).ids).toEqual([11, 12, 13, 14]);
    expect(clickSelect({ ids: [10], anchor: 11 }, order, 13, { shift: true, toggle: true }).ids).toEqual([10, 11, 12, 13]);
  });

  it('forgets what a new filter took out of the grid', () => {
    const s = { ids: [10, 12, 99], anchor: 99 };
    expect(pruneSelection(s, order)).toEqual({ ids: [10, 12], anchor: null });
    const same = { ids: [10], anchor: 10 };
    expect(pruneSelection(same, order)).toBe(same);
  });
});

describe('faces and labels', () => {
  it('centres the face in the window with room around it', () => {
    const c = faceCrop({ x: 0.4, y: 0.3, w: 0.2, h: 0.2 }, 1000, 1000, 64);
    // the face centre (0.5, 0.4) lands in the middle of the 64 px square
    expect(c.left + 0.5 * c.width).toBeCloseTo(32, 5);
    expect(c.top + 0.4 * c.height).toBeCloseTo(32, 5);
    // 200 px of face with 1.7 margin shows 340 px of picture in 64 px
    expect(c.width).toBeCloseTo((1000 * 64) / 340, 5);
    expect(faceCrop({ x: 0, y: 0, w: 0.1, h: 0.1 }, 0, 0, 40).width).toBeGreaterThan(0);
  });

  it('numbers the people nobody named yet', () => {
    expect(personLabel({ name: 'Marta' }, 0)).toBe('Marta');
    expect(personLabel({ name: null }, 2)).toBe('Persona 3');
  });

  it('says what the library is doing, or nothing', () => {
    expect(scanLabel({ running: false, stage: 'idle', done: 0, total: 0 })).toBeNull();
    expect(scanLabel({ running: true, stage: 'analysis', done: 3, total: 10 })).toContain('3 de 10');
    expect(scanLabel({ running: true, stage: 'people', done: 0, total: 0 })).toContain('personas');
  });
});
