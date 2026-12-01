import { describe, expect, it } from 'vitest';
import { BLUR, kernelSum } from '../src/blur.js';

describe('background blur', () => {
  it('uses a one-texel kernel step and a normalised kernel', () => {
    expect(BLUR.stepTexels).toBe(1);
    expect(kernelSum()).toBeCloseTo(1, 6);
  });

  it('blurs enough: total sigma of the passes is at least ~40 px at 1080p', () => {
    // Each pass has sigma of roughly 1.8 texels in one direction; passes add in quadrature.
    const sigmaTexels = 1.8 * Math.sqrt(BLUR.iterations);
    expect(sigmaTexels * BLUR.divisor).toBeGreaterThan(40);
  });
});
