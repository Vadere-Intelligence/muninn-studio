import { describe, expect, it } from 'vitest';
import { coverageWarning, percentText, secondsText, suggestHigh } from '../src/components/inspector/EraseEditor';
import { BIG_MASK, buildOp, DEFAULT_GROW } from '../src/lib/erase';
import { patchLook, tidyLook } from '../src/lib/look';
import { erasePicture } from '../src/lib/eraseChain';

describe('erase editor helpers', () => {
  it('warns only for a mask over 35 % of the photo', () => {
    expect(coverageWarning(BIG_MASK)).toBeNull();
    expect(coverageWarning(0.1)).toBeNull();
    expect(coverageWarning(0.4)).toBe('Es una zona grande; puede que no quede natural.');
  });

  it('shows seconds with a decimal comma', () => {
    expect(secondsText(3.44)).toBe('3,4 s');
    expect(secondsText(12)).toBe('12 s');
  });

  it('builds a removal that keeps the mask and the way it was made', () => {
    const sel = { points: [{ x: 0.5, y: 0.5, add: true }], box: null, strokes: [] };
    const op = buildOp(sel, { width: 100, height: 50, mask: '10,5,4985' }, DEFAULT_GROW);
    expect(op).toMatchObject({ maskWidth: 100, maskHeight: 50, mask: '10,5,4985', grow: null, box: null, strokes: null });
    expect(op.points).toHaveLength(1);
    expect(op.id).toMatch(/^[a-z0-9]+$/);
    expect(buildOp(sel, { width: 1, height: 1, mask: '0,1' }, 12).grow).toBe(12);
  });

  it('keeps removals in the look and drops an empty list', () => {
    const op = buildOp({ points: [], box: null, strokes: [] }, { width: 4, height: 4, mask: '0,16' }, DEFAULT_GROW);
    expect(patchLook(null, { erase: [op] })?.erase).toHaveLength(1);
    expect(tidyLook({ erase: [] })).toBeNull();
    expect(patchLook({ erase: [op] }, { erase: null })).toBeNull();
  });

  it('suggests the high quality engine only for big areas and only when it is installed', () => {
    expect(suggestHigh(0.5, true)).toBe(true);
    expect(suggestHigh(0.5, false)).toBe(false);
    expect(suggestHigh(0.5, undefined)).toBe(false);
    expect(suggestHigh(BIG_MASK, true)).toBe(false);
    expect(suggestHigh(0.05, true)).toBe(false);
  });

  it('marks a high quality removal with its picked variant and leaves standard ones unmarked', () => {
    const sel = { points: [], box: null, strokes: [] };
    const high = buildOp(sel, { width: 4, height: 4, mask: '0,16' }, DEFAULT_GROW, 'high', 2);
    expect(high).toMatchObject({ quality: 'high', seed: 2 });
    const plain = buildOp(sel, { width: 4, height: 4, mask: '0,16' }, DEFAULT_GROW);
    expect(plain).toMatchObject({ quality: null, seed: null });
  });

  it('shows progress as a whole percentage', () => {
    expect(percentText(0.347)).toBe('35\u00a0%');
    expect(percentText(2)).toBe('100\u00a0%');
    expect(percentText(-1)).toBe('0\u00a0%');
  });
});

describe('«Borrar objetos» works only on a picture that is on screen (R2-10)', () => {
  it('while the result of the photo’s removals loads there is no picture to click on', () => {
    expect(erasePicture(null, { status: 'loading' }, 'photo.jpg')).toBeNull();
    expect(erasePicture(null, { status: 'ready', after: 'after.jpg' }, 'photo.jpg')).toBe('after.jpg');
    // it failed: the original, and the person is told why
    expect(erasePicture(null, { status: 'failed' }, 'photo.jpg')).toBe('photo.jpg');
    expect(erasePicture(null, { status: 'none' }, null)).toBeNull();
    // a removal kept in the dialog is what the next one is chosen on
    expect(erasePicture('chained.jpg', { status: 'loading' }, 'photo.jpg')).toBe('chained.jpg');
  });
});
