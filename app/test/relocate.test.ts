import { describe, expect, it } from 'vitest';
import { folderName } from '../src/lib/format';
import { relocateHistory, relocatePaths } from '../src/lib/relocate';

describe('files found in another place (#46)', () => {
  const found = { '/old/a.jpg': '/new/a.jpg' };

  it('changes the old path wherever it is, and only when it is the whole text', () => {
    expect(relocatePaths({ clips: [{ source: '/old/a.jpg', why: 'from /old/a.jpg' }], cover: '/old/a.jpg', n: 1, none: null }, found)).toEqual({
      clips: [{ source: '/new/a.jpg', why: 'from /old/a.jpg' }],
      cover: '/new/a.jpg',
      n: 1,
      none: null,
    });
    expect(relocatePaths({ name: 'constructor' }, found)).toEqual({ name: 'constructor' });
  });

  it('keeps the same object where nothing moved', () => {
    const value = { a: { source: '/old/b.jpg' }, b: [{ source: '/old/a.jpg' }] };
    const next = relocatePaths(value, found);
    expect(next.a).toBe(value.a);
    expect(relocatePaths(value.a, found)).toBe(value.a);
  });

  it('reaches the steps to undo and to redo', () => {
    const at = (source: string) => ({ source });
    expect(relocateHistory({ past: [at('/old/a.jpg')], present: at('/old/a.jpg'), future: [at('/old/a.jpg')] }, found)).toEqual({ past: [at('/new/a.jpg')], present: at('/new/a.jpg'), future: [at('/new/a.jpg')] });
  });

  it('the folder of a file, on any system', () => {
    expect(folderName('/fotos/viaje/a.jpg')).toBe('/fotos/viaje');
    expect(folderName('/a.jpg')).toBe('/');
    expect(folderName('C:\\fotos\\a.jpg')).toBe('C:\\fotos');
  });
});
