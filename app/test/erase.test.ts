import { describe, expect, it } from 'vitest';
import { BIG_MASK, buildOp, coverageWarning, DEFAULT_GROW, secondsText } from '../src/components/inspector/EraseEditor';
import { patchLook, tidyLook } from '../src/lib/look';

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
});
