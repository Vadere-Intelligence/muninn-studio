/** Levels at or above this in any channel count as clipped highlights; luminance at or below SHADOW_LEVEL counts as clipped shadows. */
export const HIGHLIGHT_LEVEL = 254;
export const SHADOW_LEVEL = 3;

export interface Histogram {
  red: Uint32Array;
  green: Uint32Array;
  blue: Uint32Array;
  luma: Uint32Array;
  pixels: number;
  /** Share of the pixels (0..1) with a clipped highlight in some channel / clipped shadows in luminance. */
  highlights: number;
  shadows: number;
}

export const lumaOf = (r: number, g: number, b: number): number => Math.round(0.2126 * r + 0.7152 * g + 0.0722 * b);

/** Histograms of RGBA pixel data (256 bins each) and the share of clipped pixels. */
export function computeHistogram(rgba: ArrayLike<number>): Histogram {
  const h: Histogram = { red: new Uint32Array(256), green: new Uint32Array(256), blue: new Uint32Array(256), luma: new Uint32Array(256), pixels: Math.floor(rgba.length / 4), highlights: 0, shadows: 0 };
  let hi = 0;
  let lo = 0;
  for (let i = 0; i + 3 < rgba.length; i += 4) {
    const r = rgba[i] as number;
    const g = rgba[i + 1] as number;
    const b = rgba[i + 2] as number;
    const y = lumaOf(r, g, b);
    h.red[r]!++;
    h.green[g]!++;
    h.blue[b]!++;
    h.luma[y]!++;
    if (r >= HIGHLIGHT_LEVEL || g >= HIGHLIGHT_LEVEL || b >= HIGHLIGHT_LEVEL) {
      hi++;
    }
    if (y <= SHADOW_LEVEL) {
      lo++;
    }
  }
  h.highlights = h.pixels > 0 ? hi / h.pixels : 0;
  h.shadows = h.pixels > 0 ? lo / h.pixels : 0;
  return h;
}

/** Copy of RGBA pixels with clipped highlights painted red and clipped shadows blue (the warning view of the picture). */
export function clippingView(rgba: ArrayLike<number>): Uint8ClampedArray<ArrayBuffer> {
  const out = new Uint8ClampedArray(rgba.length);
  for (let i = 0; i + 3 < rgba.length; i += 4) {
    const r = rgba[i] as number;
    const g = rgba[i + 1] as number;
    const b = rgba[i + 2] as number;
    const hot = r >= HIGHLIGHT_LEVEL || g >= HIGHLIGHT_LEVEL || b >= HIGHLIGHT_LEVEL;
    const cold = !hot && lumaOf(r, g, b) <= SHADOW_LEVEL;
    const grey = lumaOf(r, g, b) * 0.55 + 20;
    out[i] = hot ? 255 : cold ? 30 : grey;
    out[i + 1] = hot ? 40 : cold ? 90 : grey;
    out[i + 2] = hot ? 60 : cold ? 255 : grey;
    out[i + 3] = 255;
  }
  return out;
}

/** Heights (0..1) of the bins of a channel for drawing, scaled to the tallest bin that is not an end bin (the ends often hold a spike of clipped pixels). */
export function plotHeights(bins: Uint32Array): number[] {
  let peak = 1;
  for (let i = 1; i < 255; i++) {
    peak = Math.max(peak, bins[i] as number);
  }
  return Array.from(bins, (v) => Math.min(1, v / peak));
}


/** Pixel size of the small copy the histogram is measured on: the whole picture (its own shape, not a 16:9 crop of it), `width` px wide. */
export function histogramSize(aspect: number, width = 312): { width: number; height: number } {
  const a = Number.isFinite(aspect) && aspect > 0 ? aspect : 16 / 9;
  return { width, height: Math.min(416, Math.max(56, Math.round(width / a))) };
}
