// Fonts of the opening slide and of the text layer through the real exporter (Electron + WebGL2): every intro style draws its place in its own font, at the width it was
// fitted to, and the letters of Central European, Turkish and Romanian names come from the chosen font (bundled Latin Extended subsets), not from a system font.
// Skipped when no GL context can be created.
import { mkdirSync, rmSync } from 'node:fs';
import path from 'node:path';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { exporterReady, renderFrames, workDir, writePng } from './exporterFrames.js';

const work = workDir('text-fonts-pixels');
const W = 640;
const H = 360;

const plan = (clips: unknown[], total: number, texts: unknown[] = []): { width: number; height: number } => ({
  version: 1, filmId: 'fonts', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: total, duration: total / 25, fadeInFrames: 0, fadeOutFrames: 0, clips, transitions: [], titles: [], texts,
}) as { width: number; height: number };

/** The lit pixels of a frame (white text on black). */
const mask = (frame: Uint8Array): boolean[] => Array.from(frame, (v) => v > 150);

/** Share of the lit pixels of `a` that are also lit in `b`. */
function covered(a: boolean[], b: boolean[]): number {
  let n = 0;
  let both = 0;
  for (let i = 0; i < a.length; i++) {
    if (a[i]) {
      n++;
      if (b[i]) {
        both++;
      }
    }
  }
  return n === 0 ? 0 : both / n;
}

/** Share of pixels lit in exactly one of the two masks, over the pixels lit in either. */
function difference(a: boolean[], b: boolean[]): number {
  let either = 0;
  let one = 0;
  for (let i = 0; i < a.length; i++) {
    if (a[i] || b[i]) {
      either++;
      if (a[i] !== b[i]) {
        one++;
      }
    }
  }
  return either === 0 ? 0 : one / either;
}

/** Left-most and right-most lit column (fractions of the width). */
function extent(frame: Uint8Array): [number, number] {
  let left = W;
  let right = -1;
  for (let y = 0; y < H; y++) {
    for (let x = 0; x < W; x++) {
      if ((frame[y * W + x] as number) > 150) {
        left = Math.min(left, x);
        right = Math.max(right, x);
      }
    }
  }
  return [left / W, (right + 1) / W];
}

const STYLES = ['classic', 'serif', 'script', 'cinema', 'typewriter', 'bold'];
const LONG = 'Parque Nacional de los Picos de Europa';

// Text items on a black scene, one per stretch of 10 frames, all at the same place and size so masks can be compared letter for letter.
const GLYPHS: { font: string; text: string }[] = [
  { font: 'Dancing Script', text: 'Ł' },
  { font: 'Dancing Script', text: 'L' },
  { font: 'Plus Jakarta Sans', text: 'Ł' },
  { font: 'Special Elite', text: 'ș' },
  { font: 'Plus Jakarta Sans', text: 'ș' },
  { font: 'Oswald', text: 'İ' },
  { font: 'Plus Jakarta Sans', text: 'İ' },
];
const glyphItem = (i: number, g: { font: string; text: string }): unknown => ({
  id: `g${i}`,
  startFrame: i * 10,
  frames: 10,
  item: {
    id: `g${i}`, text: g.text, anchor: 'time', start: i * 0.4, duration: 0.4, font: g.font, weight: 400, italic: false, size: 0.5, color: '#ffffff', opacity: 1, uppercase: false, tracking: 0,
    lineHeight: 1.2, align: 'left', outline: 0, outlineColor: '#000000', shadow: 0, boxOpacity: 0, boxPadding: 0, boxRadius: 0, scrim: 0, x: 0.3, y: 0.5, maxWidth: 1,
    animation: { in: 'none', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none', easing: 'linear' },
  },
});

let gl = false;
const short: Record<string, Uint8Array> = {};
const long: Record<string, Uint8Array> = {};
let glyphs: Uint8Array[] | null = null;

beforeAll(async () => {
  if (!exporterReady()) {
    return;
  }
  mkdirSync(work, { recursive: true });
  writePng(path.join(work, 'black.png'), W, H, () => [0, 0, 0, 255]);
  // All the slides in one film (no photo behind them: white text on a dark backdrop), 50 frames each.
  const slides: { key: string; place: string; style: string }[] = STYLES.flatMap((style) => [
    { key: `short-${style}`, place: 'Santander', style },
    { key: `long-${style}`, place: LONG, style },
  ]);
  const clips = slides.map((s, i) => ({ id: `i${i}`, kind: 'photo', asset: '', assetWidth: W, assetHeight: H, startFrame: i * 50, frames: 50, fit: 'cover', kenBurns: null, intro: { place: s.place, date: '2026', style: s.style } }));
  const out = await renderFrames(work, 'slides', plan(clips, slides.length * 50), slides.map((_, i) => i * 50 + 45), 'gray');
  if (!out) {
    return;
  }
  slides.forEach((s, i) => {
    (s.key.startsWith('short') ? short : long)[s.style] = out.frames[i] as Uint8Array;
  });
  const black = { id: 'b', kind: 'photo', asset: path.join(work, 'black.png'), assetWidth: W, assetHeight: H, startFrame: 0, frames: GLYPHS.length * 10, fit: 'cover', kenBurns: null };
  glyphs = (await renderFrames(work, 'glyphs', plan([black], GLYPHS.length * 10, GLYPHS.map((g, i) => glyphItem(i, g))), GLYPHS.map((_, i) => i * 10 + 5), 'gray'))?.frames ?? null;
  gl = glyphs !== null;
}, 600000);

afterAll(() => {
  rmSync(work, { recursive: true, force: true });
});

describe('the exporter', () => {
  it('renders the slides (set MUNINN_PX_STRICT=1 to fail instead of skipping when it cannot)', () => {
    if (process.env.MUNINN_PX_STRICT === '1') {
      expect(gl).toBe(true);
    }
  });

  it('draws the place of every style in its own font, not in the date font', () => {
    if (!gl) {
      return;
    }
    // Same text, same date: with the place drawn in the date's font, script and bold looked like classic.
    const classic = mask(short.classic as Uint8Array);
    for (const style of ['serif', 'script', 'bold']) {
      expect(difference(mask(short[style] as Uint8Array), classic), style).toBeGreaterThan(0.4);
    }
  });

  it('keeps a long place inside the width it was fitted to (78 % of the frame) in every style', () => {
    if (!gl) {
      return;
    }
    for (const style of STYLES) {
      const [left, right] = extent(long[style] as Uint8Array);
      expect(right - left, style).toBeLessThan(0.8);
      expect(right - left, style).toBeGreaterThan(0.6);
    }
  });

  it('draws Ł, ș and İ with the chosen font, not with a fallback', () => {
    if (!gl || !glyphs) {
      return;
    }
    const [dancingL1, dancingL, jakartaL1, eliteS, jakartaS, oswaldI, jakartaI] = glyphs.map(mask) as boolean[][];
    // the stem of Dancing Script's L is inside its Ł
    expect(covered(dancingL as boolean[], dancingL1 as boolean[])).toBeGreaterThan(0.6);
    // and the letters differ from the sans-serif ones (they were the same system glyph when the subset was missing)
    expect(difference(dancingL1 as boolean[], jakartaL1 as boolean[])).toBeGreaterThan(0.4);
    expect(difference(eliteS as boolean[], jakartaS as boolean[])).toBeGreaterThan(0.3);
    expect(difference(oswaldI as boolean[], jakartaI as boolean[])).toBeGreaterThan(0.3);
  });
});
