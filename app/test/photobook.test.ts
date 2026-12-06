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
