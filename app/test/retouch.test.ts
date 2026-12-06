import { describe, expect, it } from 'vitest';
import { activeSpots, addSpot, alignedSource, DEFAULT_PORTRAIT_AMOUNT, effectiveAmounts, isFaceChosen, isFaceSelected, makeSpot, MAX_SPOTS, offsetBetween, portraitPatch, thinStroke, toggleFace, toggleFaceChoice } from '../src/lib/retouch';
import { patchLook, tidyLook } from '../src/lib/look';

const brush = { kind: 'heal' as const, radius: 0.01, feather: 0.5, opacity: 1 };

describe('spot strokes', () => {
  it('thins a long drag but keeps the ends', () => {
    const dense = Array.from({ length: 200 }, (_, i) => ({ x: 0.1 + i * 0.0005, y: 0.5 }));
    const thin = thinStroke(dense, 0.01, 1.5);
    expect(thin.length).toBeLessThan(60);
    expect(thin[0]).toEqual({ x: 0.1, y: 0.5 });
    expect(thin[thin.length - 1]).toEqual({ x: 0.1995, y: 0.5 });
  });

  it('measures the gap in units of the long side', () => {
    // 0.001 across a wide picture is 0.001 of the long side, but 0.001 down is only 0.00067: both closer than the 0.0025 gap, so the second point is dropped.
    expect(thinStroke([{ x: 0.5, y: 0.5 }, { x: 0.501, y: 0.501 }], 0.01, 1.5)).toHaveLength(1);
    expect(thinStroke([{ x: 0.5, y: 0.5 }, { x: 0.52, y: 0.5 }], 0.01, 1.5)).toHaveLength(2);
  });

  it('clamps points to the picture', () => {
    expect(thinStroke([{ x: -1, y: 2 }], 0.01, 1)).toEqual([{ x: 0, y: 1 }]);
  });

  it('makes a heal stroke with defaults left out', () => {
    const op = makeSpot(brush, [{ x: 0.3, y: 0.4 }], null, 1.5);
    expect(op).toMatchObject({ kind: 'heal', radius: 0.01, source: null, feather: null, opacity: null });
    expect(op?.points).toEqual([{ x: 0.3, y: 0.4 }]);
    expect(makeSpot({ ...brush, feather: 0.2, opacity: 0.6 }, [{ x: 0.1, y: 0.1 }], { x: 0.5, y: 0.5 }, 1)).toMatchObject({ feather: 0.2, opacity: 0.6, source: { x: 0.5, y: 0.5 } });
  });

  it('refuses a clone without a source', () => {
    expect(makeSpot({ ...brush, kind: 'clone' }, [{ x: 0.3, y: 0.4 }], null, 1)).toBeNull();
    expect(makeSpot({ ...brush, kind: 'clone' }, [{ x: 0.3, y: 0.4 }], { x: 0.6, y: 0.4 }, 1)).not.toBeNull();
  });

  it('keeps the clone offset for the next strokes (aligned)', () => {
    const offset = offsetBetween({ x: 0.2, y: 0.2 }, { x: 0.6, y: 0.3 });
    expect(offset.x).toBeCloseTo(0.4, 6);
    expect(offset.y).toBeCloseTo(0.1, 6);
    const next = alignedSource({ x: 0.25, y: 0.5 }, offset);
    expect(next?.x).toBeCloseTo(0.65, 6);
    expect(next?.y).toBeCloseTo(0.6, 6);
    expect(alignedSource({ x: 0.1, y: 0.1 }, null)).toBeNull();
  });

  it('undoes one stroke at a time and stops at the limit', () => {
    const a = makeSpot(brush, [{ x: 0.1, y: 0.1 }], null, 1)!;
    const b = makeSpot(brush, [{ x: 0.2, y: 0.2 }], null, 1)!;
    const list = addSpot(addSpot([], a)!, b)!;
    expect(list.slice(0, -1)).toEqual([a]);
    expect(addSpot(Array.from({ length: MAX_SPOTS }, () => a), b)).toBeNull();
  });

  it('counts only the strokes that do something', () => {
    const heal = makeSpot(brush, [{ x: 0.1, y: 0.1 }], null, 1)!;
    expect(activeSpots([heal, { ...heal, enabled: false }, { ...heal, kind: 'clone', source: null }, { ...heal, points: [] }])).toHaveLength(1);
  });

  it('keeps strokes in the look and drops an empty list', () => {
    const heal = makeSpot(brush, [{ x: 0.1, y: 0.1 }], null, 1)!;
    expect(patchLook(null, { spots: [heal] })?.spots).toHaveLength(1);
    expect(tidyLook({ spots: [] })).toBeNull();
  });
});

describe('portrait settings', () => {
  it('starts at the default amount when switched on and is empty when off', () => {
    const on = portraitPatch(null, { enabled: true });
    expect(on).toEqual({ enabled: true });
    expect(effectiveAmounts(on).skin).toBeCloseTo(DEFAULT_PORTRAIT_AMOUNT, 6);
    expect(portraitPatch(on, { enabled: false })).toBeNull();
    expect(effectiveAmounts(null)).toEqual({ skin: 0, eyes: 0, teeth: 0 });
  });

  it('multiplies the master amount by each tool share', () => {
    const p = portraitPatch(null, { enabled: true, amount: 0.8, skin: 0.5, eyes: 0, teeth: 1 })!;
    expect(effectiveAmounts(p)).toEqual({ skin: 0.4, eyes: 0, teeth: 0.8 });
  });

  it('drops the look field when the switch is off', () => {
    expect(tidyLook({ portrait: { enabled: false, amount: 0.9 } })).toBeNull();
    expect(tidyLook({ portrait: { enabled: true } })?.portrait?.enabled).toBe(true);
  });

  it('chooses faces: all by default, one off, back to all', () => {
    expect(isFaceChosen(null, 2)).toBe(true);
    const two = toggleFace(null, 1, 3);
    expect(two).toEqual([0, 2]);
    expect(isFaceChosen(two, 1)).toBe(false);
    expect(toggleFace(two, 1, 3)).toBeNull();
    expect(toggleFace([2], 2, 3)).toEqual([2]);
    expect(toggleFace(null, 0, 1)).toBeNull();
  });

  it('stores the faces chosen by where they are, so erasing another person does not move the choice', () => {
    const faces = [0, 1, 2].map((i) => ({ index: i, x: 0.1 + i * 0.3, y: 0.3, w: 0.2, h: 0.3 }));
    const patch = toggleFaceChoice(null, faces, faces[0]!);
    expect(patch.faces).toBeNull();
    expect(patch.centers).toHaveLength(2);
    expect(patch.centers![0]!.x).toBeCloseTo(0.5, 6);
    expect(patch.centers![1]!.x).toBeCloseTo(0.8, 6);
    const portrait = portraitPatch({ enabled: true }, patch)!;
    expect(portrait.centers).toHaveLength(2);
    expect(portrait.faces).toBeUndefined();
    // the leftmost is erased: the same two people are still chosen although their indices moved
    const after = faces.slice(1).map((f, i) => ({ ...f, index: i }));
    expect(after.map((f) => isFaceSelected(portrait, f))).toEqual([true, true]);
    // choosing everyone again goes back to "all"
    expect(toggleFaceChoice(portrait, faces, faces[0]!).centers).toBeNull();
    // old projects with indices still read
    expect(isFaceSelected({ enabled: true, faces: [1] }, faces[0]!)).toBe(false);
    expect(isFaceSelected({ enabled: true, faces: [1] }, faces[1]!)).toBe(true);
  });
});
