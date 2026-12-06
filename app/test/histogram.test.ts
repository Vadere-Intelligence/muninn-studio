import { describe, expect, it } from 'vitest';
import { clippingView, computeHistogram, histogramSize, plotHeights } from '../src/lib/histogram';

const px = (...p: number[][]): number[] => p.flatMap(([r, g, b]) => [r as number, g as number, b as number, 255]);

describe('histogram', () => {
  it('counts channels and luminance', () => {
    const h = computeHistogram(px([0, 0, 0], [128, 128, 128], [255, 255, 255], [255, 0, 0]));
    expect(h.pixels).toBe(4);
    expect(h.red[255]).toBe(2);
    expect(h.green[0]).toBe(2);
    expect(h.luma[128]).toBe(1);
    expect(h.luma[255]).toBe(1);
  });
  it('measures clipped highlights in any channel and clipped shadows in luminance', () => {
    const h = computeHistogram(px([0, 0, 0], [1, 2, 1], [128, 128, 128], [255, 120, 120]));
    expect(h.highlights).toBeCloseTo(0.25, 6);
    expect(h.shadows).toBeCloseTo(0.5, 6);
    expect(computeHistogram([]).highlights).toBe(0);
  });
  it('paints clipped highlights red and shadows blue and the rest grey', () => {
    const v = clippingView(px([255, 255, 255], [0, 0, 0], [100, 100, 100]));
    expect(Array.from(v.slice(0, 3))).toEqual([255, 40, 60]);
    expect(Array.from(v.slice(4, 7))).toEqual([30, 90, 255]);
    expect(v[8]).toBe(v[9]);
  });
  it('scales the plot to the tallest bin that is not an end bin', () => {
    const bins = new Uint32Array(256);
    bins[0] = 1000;
    bins[100] = 10;
    bins[101] = 5;
    const heights = plotHeights(bins);
    expect(heights[100]).toBe(1);
    expect(heights[101]).toBe(0.5);
    expect(heights[0]).toBe(1);
  });
});

describe('histogram picture', () => {
  it('is measured on the whole picture in its own shape, not a 16:9 crop', () => {
    expect(histogramSize(16 / 9).height).toBe(176);
    expect(histogramSize(3 / 4).height).toBe(416);
    expect(histogramSize(3 / 2).height).toBe(208);
    expect(histogramSize(40).height).toBe(56);
    expect(histogramSize(Number.NaN)).toEqual({ width: 312, height: 176 });
  });
});
