/**
 * Background blur settings for the contain-blur layout. The kernel step MUST stay at one texel: a wider step skips texels
 * and lets texel-scale noise through, which showed as horizontal banding and a grid/comb pattern on photos.
 */
export const BLUR = {
  /** The blur targets are the output size divided by this. */
  divisor: 16,
  iterations: 4,
  /** The opening slide's backdrop is blurred much more, and darkened (gain on the blurred colour). */
  introIterations: 14,
  introGain: 0.42,
  /** Distance between kernel taps, in texels of the blur target. */
  stepTexels: 1,
  /** 5-tap linear-sampling Gaussian: offsets (texels) and weights, as used by the shader. */
  offsets: [0, 1.3846153846, 3.2307692308],
  weights: [0.227027027, 0.3162162162, 0.0702702703],
} as const;

/** Sum of all taps (centre + two sides of each pair); must be 1 so the blur does not change brightness. */
export function kernelSum(): number {
  const [c, a, b] = BLUR.weights;
  return c + 2 * a + 2 * b;
}
