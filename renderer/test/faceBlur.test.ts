import { describe, expect, it } from 'vitest';
import { facesAt, MAX_FACES, reframeCenterAt, sampleKeys, styleCode, type PlanFaceBlur } from '../src/faceBlur.js';

const blur = (masks: number[][][], style: PlanFaceBlur['style'] = 'blur'): PlanFaceBlur => ({ style, strength: 0.8, masks: masks.map((keys) => ({ keys })) });

describe('sampleKeys', () => {
  it('interpolates linearly and holds at both ends', () => {
    const keys = [
      [1, 0.2, 0.4],
      [3, 0.6, 0.8],
    ];
    expect(sampleKeys(keys, 2)).toEqual([expect.closeTo(0.4, 9), expect.closeTo(0.6, 9)]);
    expect(sampleKeys(keys, 0)).toEqual([0.2, 0.4]);
    expect(sampleKeys(keys, 9)).toEqual([0.6, 0.8]);
    expect(sampleKeys([], 1)).toBeNull();
  });
});

describe('facesAt', () => {
  const moving = [
    [0, 0.2, 0.5, 0.05, 0.08],
    [2, 0.6, 0.5, 0.05, 0.08],
  ];

  it('moves the face with the key path', () => {
    const f = facesAt(blur([moving]), 1);
    expect(f).toHaveLength(4);
    expect(f[0]).toBeCloseTo(0.4, 9);
    expect(f[2]).toBeCloseTo(0.05, 9);
  });

  it('a face exists only between its first and last key', () => {
    const late = [
      [1, 0.5, 0.5, 0.05, 0.08],
      [2, 0.5, 0.5, 0.05, 0.08],
    ];
    expect(facesAt(blur([late]), 0.5)).toEqual([]);
    expect(facesAt(blur([late]), 2.5)).toEqual([]);
    expect(facesAt(blur([late]), 1.5)).toHaveLength(4);
  });

  it('sorts the biggest first and never gives more than the shader takes', () => {
    const small = [[0, 0.1, 0.1, 0.02, 0.03]];
    const big = [[0, 0.5, 0.5, 0.1, 0.16]];
    expect(facesAt(blur([small, big]), 0)[0]).toBeCloseTo(0.5, 9);
    const many = Array.from({ length: MAX_FACES + 5 }, (_, i) => [[0, i / 40, 0.5, 0.03, 0.04]]);
    expect(facesAt(blur(many), 0)).toHaveLength(MAX_FACES * 4);
  });

  it('has nothing without a plan', () => {
    expect(facesAt(null, 1)).toEqual([]);
    expect(facesAt(undefined, 1)).toEqual([]);
  });

  it('maps the styles to the shader codes', () => {
    expect([styleCode('blur'), styleCode('pixelate'), styleCode('block'), styleCode(undefined)]).toEqual([0, 1, 2, 0]);
  });
});

describe('reframeCenterAt', () => {
  const path = { keys: [[0, 0.3, 0.5], [4, 0.7, 0.5]] };

  it('follows the path along the axis the crop moves on', () => {
    // 16:9 source cropped for 9:16: the window is 31.6 % of the width.
    const [x, y] = reframeCenterAt(path, 2, 16 / 9, 9 / 16);
    expect(x).toBeCloseTo(0.5, 9);
    expect(y).toBe(0.5);
  });

  it('keeps the crop inside the picture', () => {
    const edge = { keys: [[0, 0.01, 0.5]] };
    const half = 9 / 16 / (16 / 9) / 2;
    expect(reframeCenterAt(edge, 0, 16 / 9, 9 / 16)[0]).toBeCloseTo(half, 9);
    expect(reframeCenterAt({ keys: [[0, 0.99, 0.5]] }, 0, 16 / 9, 9 / 16)[0]).toBeCloseTo(1 - half, 9);
  });

  it('moves vertically for a picture taller than the frame', () => {
    const [x, y] = reframeCenterAt({ keys: [[0, 0.5, 0.2]] }, 0, 9 / 16, 16 / 9);
    expect(x).toBe(0.5);
    expect(y).toBeGreaterThan(0.1);
  });

  it('is the middle without a path', () => {
    expect(reframeCenterAt(null, 3, 16 / 9, 9 / 16)).toEqual([0.5, 0.5]);
  });
});
