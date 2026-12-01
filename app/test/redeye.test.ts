import { describe, expect, it } from 'vitest';
import { markAt, markIndexAt, type EyeCandidate } from '../src/components/inspector/RedEyeEditor';
import { tidyLook } from '../src/lib/look';

const eyes: EyeCandidate[] = [
  { x: 0.4, y: 0.4, r: 0.015, red: true },
  { x: 0.6, y: 0.4, r: 0.015, red: false },
];

describe('red-eye marks', () => {
  it('snaps a click near a detected eye to it', () => {
    const m = markAt(0.405, 0.402, 1.5, 0.012, eyes);
    expect(m).toEqual({ x: 0.4, y: 0.4, r: 0.015 });
  });

  it('keeps a free click free, with the chosen radius', () => {
    const m = markAt(0.2, 0.8, 1.5, 0.02, eyes);
    expect(m).toEqual({ x: 0.2, y: 0.8, r: 0.02 });
  });

  it('measures the snap distance with the picture aspect', () => {
    // 0.03 away in x is 0.045 of the height on a 3:2 picture: too far for r 0.015 (limit 0.0375).
    expect(markAt(0.43, 0.4, 1.5, 0.012, eyes).x).toBe(0.43);
  });

  it('finds the mark under a click, or none', () => {
    const spots = [
      { x: 0.4, y: 0.4, r: 0.015 },
      { x: 0.6, y: 0.4, r: 0.004 },
    ];
    expect(markIndexAt(spots, 0.402, 0.401, 1.5)).toBe(0);
    expect(markIndexAt(spots, 0.6, 0.405, 1.5)).toBe(1);
    expect(markIndexAt(spots, 0.1, 0.1, 1.5)).toBe(-1);
  });
});

describe('restore look fields', () => {
  it('drops restore off and the amount that has no restore', () => {
    expect(tidyLook({ restore: 'off', restoreAmount: 0.5 })).toBeNull();
    expect(tidyLook({ restore: 'faces', restoreAmount: 1 })).toEqual({ restore: 'faces' });
    expect(tidyLook({ restore: 'old', restoreAmount: 0.6 })).toEqual({ restore: 'old', restoreAmount: 0.6 });
  });
});
