import { describe, expect, it } from 'vitest';
import { maskLabel, selectionFor, smartMask } from '../src/lib/develop';

describe('smart masks', () => {
  const raster = { width: 4, height: 2, data: 'HwIAAh8CAAI=' };
  it('keeps the baked selection and starts with a visible adjustment', () => {
    const m = smartMask('sky', [], raster);
    expect(m).toMatchObject({ kind: 'sky', id: 'm1', enabled: true, raster });
    expect(m.adjust?.exposure).toBeLessThan(0);
    expect(smartMask('background', [m], raster).id).toBe('m2');
  });
  it('asks the server for the subject when the background is wanted', () => {
    expect(selectionFor('background')).toBe('subject');
    expect(selectionFor('subject')).toBe('subject');
    expect(selectionFor('sky')).toBe('sky');
  });
  it('names the new kinds', () => {
    expect(maskLabel(smartMask('sky', [], raster), 0)).toBe('1. Cielo');
    expect(maskLabel(smartMask('background', [], raster), 1)).toBe('2. Fondo');
  });
});
