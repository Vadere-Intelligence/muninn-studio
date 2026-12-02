import { describe, expect, it } from 'vitest';
import { DEFAULT_STYLE_AMOUNT, chooseStyle, loadStylePreviews, previewKey, styleAmountPatch, styleLabel, type StyleChoice } from '../src/lib/artStyle';
import { patchLook, tidyLook } from '../src/lib/look';

const styles: StyleChoice[] = [
  { id: 'mosaic', label: 'Mosaico', hint: 'Teselas', available: true },
  { id: 'candy', label: 'Caramelo', hint: 'Dulce', available: true },
];

describe('art style look fields', () => {
  it('choosing a style resets the strength and removing clears both', () => {
    expect(chooseStyle('candy')).toEqual({ artStyle: 'candy', artStyleAmount: null });
    expect(chooseStyle(null)).toEqual({ artStyle: null, artStyleAmount: null });
  });

  it('the default strength is stored as nothing and others are rounded to steps of 5 %', () => {
    expect(styleAmountPatch(DEFAULT_STYLE_AMOUNT)).toEqual({ artStyleAmount: null });
    expect(styleAmountPatch(0.5)).toEqual({ artStyleAmount: 0.5 });
    expect(styleAmountPatch(0.62)).toEqual({ artStyleAmount: 0.6 });
  });

  it('tidyLook drops the strength when there is no style and an empty look when everything is cleared', () => {
    expect(tidyLook({ artStyleAmount: 0.4 })).toBeNull();
    expect(tidyLook({ artStyle: 'mosaic', artStyleAmount: 0.4 })).toEqual({ artStyle: 'mosaic', artStyleAmount: 0.4 });
    expect(tidyLook({ artStyle: 'mosaic', artStyleAmount: 0.85 })).toEqual({ artStyle: 'mosaic' });
    const styled = patchLook(null, chooseStyle('udnie'));
    expect(styled).toEqual({ artStyle: 'udnie' });
    expect(patchLook(styled, chooseStyle(null))).toBeNull();
  });

  it('names a style by its label and falls back to the id', () => {
    expect(styleLabel(styles, 'candy')).toBe('Caramelo');
    expect(styleLabel(styles, 'cubism')).toBe('cubism');
    expect(styleLabel(styles, null)).toBe('');
  });

  it('keys a preview by photo and style', () => {
    expect(previewKey('/a.jpg', 'mosaic')).not.toBe(previewKey('/a.jpg', 'candy'));
    expect(previewKey('/a.jpg', 'mosaic')).not.toBe(previewKey('/b.jpg', 'mosaic'));
  });

  it('loads previews in order, reporting a failure as null, and stops when asked to', async () => {
    // rpc is not available outside the app: every call fails, which is the "failed" path
    const seen: [string, string | null][] = [];
    await loadStylePreviews('/a.jpg', ['mosaic', 'candy'], (id, path) => seen.push([id, path]), () => true);
    expect(seen).toEqual([
      ['mosaic', null],
      ['candy', null],
    ]);
    const none: string[] = [];
    await loadStylePreviews('/a.jpg', ['mosaic'], (id) => none.push(id), () => false);
    expect(none).toEqual([]);
  });
});
