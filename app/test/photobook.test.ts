import { describe, expect, it } from 'vitest';
import { changeablePages, dpiProblems, familyOf, normalisePages, slotBox, spreadLabel, type BookLayout } from '../src/lib/photobook';

const layout = (patch: Partial<BookLayout> = {}): BookLayout => ({
  format: 'a4-landscape',
  family: 'photobook',
  widthMm: 297,
  heightMm: 210,
  bleedMm: 3,
  dpi: 300,
  title: 'Asturias',
  pages: [
    { index: 1, kind: 'cover', templateId: 'hero', slots: [], alternatives: [] },
    { index: 2, kind: 'photos', templateId: 'two-cols', slots: [], alternatives: ['two-cols', 'two-rows'] },
    { index: 3, kind: 'photos', templateId: 'one-framed', slots: [], alternatives: ['one-framed'] },
  ],
  warnings: [],
  dropped: [],
  ...patch,
});

describe('photobook helpers', () => {
  it('knows the family of a format', () => {
    expect(familyOf('a4-landscape')).toBe('photobook');
    expect(familyOf('booklet-bluray')).toBe('booklet');
  });

  it('keeps the page count even for a photobook and a multiple of 4 for a booklet', () => {
    expect(normalisePages(21, 59, 'photobook')).toEqual({ min: 22, max: 60 });
    expect(normalisePages(9, 13, 'booklet')).toEqual({ min: 12, max: 16 });
    expect(normalisePages(30, 10, 'photobook')).toEqual({ min: 30, max: 30 });
    expect(normalisePages(Number.NaN, 2, 'booklet')).toEqual({ min: 4, max: 4 });
  });

  it('labels the spreads', () => {
    expect(spreadLabel([1])).toEqual({ kind: 'cover' });
    expect(spreadLabel([14])).toEqual({ kind: 'back' });
    expect(spreadLabel([4, 5])).toEqual({ kind: 'pages', from: 4, to: 5 });
  });

  it('places a slot as a percentage of its spread and cuts the bleed off', () => {
    const l = layout();
    const full = slotBox({ photoId: 'a', x: -3, y: -3, w: 303, h: 216, dpi: 300, bleeds: true }, l, 0, 1);
    expect(full).toEqual({ left: '0%', top: '0%', width: '100%', height: '100%' });
    const right = slotBox({ photoId: 'b', x: 148.5, y: 0, w: 148.5, h: 105, dpi: 300, bleeds: false }, l, 1, 2);
    expect(right.left).toBe('75%');
    expect(right.width).toBe('25%');
    expect(right.height).toBe('50%');
  });

  it('lists the low-density pictures, worst first', () => {
    const l = layout({
      warnings: [
        { kind: 'dpi', page: 5, photoId: 'x', value: 180, count: 0 },
        { kind: 'dpi', page: 2, photoId: 'y', value: 90, count: 0 },
        { kind: 'dropped', page: 0, value: 0, count: 3 },
      ],
    });
    expect(dpiProblems(l).map((p) => p.photoId)).toEqual(['y', 'x']);
  });

  it('offers another layout only where the page has alternatives', () => {
    const l = layout();
    expect(changeablePages(l, [2, 3])).toEqual([2]);
    expect(changeablePages(l, [1])).toEqual([]);
  });
});

import { MAX_PAGES, commitPageText, defaultFileName, impositionPairs, overallProgress, parsePageText, popUndo, pushUndo, spreadSignature } from '../src/lib/photobook';

describe('photobook page inputs', () => {
  it('reads typed text without committing half-typed values', () => {
    expect(parsePageText('')).toBeNull();
    expect(parsePageText('  ')).toBeNull();
    expect(parsePageText('32')).toBe(32);
    expect(parsePageText('abc')).toBeNull();
  });

  it('commits the whole number typed, so 32 stays 32 and 12 stays 12', () => {
    expect(commitPageText('min', '32', { min: 24, max: 60 }, 'photobook')).toEqual({ min: 32, max: 60 });
    expect(commitPageText('min', '12', { min: 8, max: 16 }, 'booklet')).toEqual({ min: 12, max: 16 });
  });

  it('leaves the range alone for empty text and drags the other end only on commit', () => {
    expect(commitPageText('min', '', { min: 24, max: 60 }, 'photobook')).toEqual({ min: 24, max: 60 });
    expect(commitPageText('max', '60', { min: 24, max: 40 }, 'photobook')).toEqual({ min: 24, max: 60 });
    expect(commitPageText('max', '10', { min: 24, max: 60 }, 'photobook')).toEqual({ min: 10, max: 10 });
  });

  it('clamps to the declared maximum', () => {
    expect(commitPageText('max', '9999', { min: 24, max: 60 }, 'photobook')).toEqual({ min: 24, max: MAX_PAGES });
    expect(normalisePages(1000, 2000, 'booklet')).toEqual({ min: MAX_PAGES, max: MAX_PAGES });
  });
});

describe('photobook booklet helpers', () => {
  it('computes the imposition pairs for any page count', () => {
    expect(impositionPairs(8)).toBe('8–1, 2–7');
    expect(impositionPairs(12)).toBe('12–1, 2–11');
    expect(impositionPairs(16)).toBe('16–1, 2–15');
    expect(impositionPairs(9)).toBe('12–1, 2–11');
  });

  it('names the file after the title, the project or the kind, without forbidden characters', () => {
    expect(defaultFileName(' Asturias ', 'Trip', 'Libreto')).toBe('Asturias');
    expect(defaultFileName('', 'Trip: 2019', 'Libreto')).toBe('Trip  2019');
    expect(defaultFileName('', '', 'Libreto')).toBe('Libreto');
  });

  it('draws one overall progress that never goes back', () => {
    const a = overallProgress('faces', 5, 10);
    const b = overallProgress('subjects', 0, 10, a);
    expect(a).toBeCloseTo(0.3);
    expect(b).toBeGreaterThan(a);
    expect(overallProgress('stills', 1, 10, 0.5)).toBe(0.5);
    expect(overallProgress('pages', 10, 10)).toBe(0.98);
  });
});

describe('photobook undo and picture keys', () => {
  it('keeps a bounded stack and pops the latest plan', () => {
    let stack: number[] = [];
    for (let i = 0; i < 5; i += 1) {
      stack = pushUndo(stack, i, 3);
    }
    expect(stack).toEqual([2, 3, 4]);
    expect(popUndo(stack)).toEqual({ plan: 4, rest: [2, 3] });
    expect(popUndo([])).toBeNull();
  });

  it('changes the picture key when a photo moves, and keeps it when nothing on the spread changed', () => {
    const slot = (photoId: string) => ({ photoId, x: 0, y: 0, w: 10, h: 10, dpi: 300, bleeds: false });
    const make = (a: string, b: string): BookLayout => layout({ pages: [{ index: 1, kind: 'cover', slots: [], alternatives: [] }, { index: 2, kind: 'photos', slots: [slot(a)], alternatives: [] }, { index: 3, kind: 'photos', slots: [slot(b)], alternatives: [] }] });
    expect(spreadSignature(make('a', 'b'), [2, 3])).not.toBe(spreadSignature(make('b', 'a'), [2, 3]));
    expect(spreadSignature(make('a', 'b'), [1])).toBe(spreadSignature(make('b', 'a'), [1]));
  });
});
