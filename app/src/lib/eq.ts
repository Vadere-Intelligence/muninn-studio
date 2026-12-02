import type { AudioEq, EqBand } from './types';

/** Pure parts of the free equaliser: the curve the editor draws, the handles and their limits. */

export const EQ_MIN_FREQ = 20;
export const EQ_MAX_FREQ = 20000;
export const EQ_RANGE_DB = 12;

/** A flat curve with the three bands where the ear works most (bass, voice, presence). */
export const FLAT_EQ: AudioEq = {
  lowGain: 0,
  lowFreq: 100,
  bands: [
    { freq: 300, gain: 0, q: 1 },
    { freq: 1200, gain: 0, q: 1 },
    { freq: 4000, gain: 0, q: 1 },
  ],
  highGain: 0,
  highFreq: 8000,
};

/** An equaliser as the editor draws it: always with the three bands. */
export function fullEq(eq: AudioEq | null | undefined): AudioEq {
  if (!eq) {
    return FLAT_EQ;
  }
  const bands = [0, 1, 2].map((i) => eq.bands?.[i] ?? FLAT_EQ.bands[i]!);
  return { ...FLAT_EQ, ...eq, bands };
}

/** True when no band changes the sound. */
export function eqIsFlat(eq: AudioEq | null | undefined): boolean {
  return !eq || (Math.abs(eq.lowGain) < 0.05 && Math.abs(eq.highGain) < 0.05 && (eq.bands ?? []).every((b) => Math.abs(b.gain) < 0.05));
}

/** Frequency to position (0..1) on the logarithmic axis of the curve, and back. */
export function freqToX(freq: number): number {
  return Math.log(freq / EQ_MIN_FREQ) / Math.log(EQ_MAX_FREQ / EQ_MIN_FREQ);
}

export function xToFreq(x: number): number {
  return EQ_MIN_FREQ * Math.pow(EQ_MAX_FREQ / EQ_MIN_FREQ, Math.min(1, Math.max(0, x)));
}

// RBJ biquad coefficients [b0, b1, b2, a0, a1, a2]: the same filters ffmpeg's bass, treble and equalizer use.
type Biquad = [number, number, number, number, number, number];

function peaking(freq: number, gain: number, q: number, rate: number): Biquad {
  const a = Math.pow(10, gain / 40);
  const w = (2 * Math.PI * freq) / rate;
  const alpha = Math.sin(w) / (2 * q);
  return [1 + alpha * a, -2 * Math.cos(w), 1 - alpha * a, 1 + alpha / a, -2 * Math.cos(w), 1 - alpha / a];
}

function shelf(kind: 'low' | 'high', freq: number, gain: number, rate: number): Biquad {
  const a = Math.pow(10, gain / 40);
  const w = (2 * Math.PI * freq) / rate;
  const cos = Math.cos(w);
  const alpha = (Math.sin(w) / 2) * Math.SQRT2;
  const beta = 2 * Math.sqrt(a) * alpha;
  if (kind === 'low') {
    return [a * (a + 1 - (a - 1) * cos + beta), 2 * a * (a - 1 - (a + 1) * cos), a * (a + 1 - (a - 1) * cos - beta), a + 1 + (a - 1) * cos + beta, -2 * (a - 1 + (a + 1) * cos), a + 1 + (a - 1) * cos - beta];
  }
  return [a * (a + 1 + (a - 1) * cos + beta), -2 * a * (a - 1 + (a + 1) * cos), a * (a + 1 + (a - 1) * cos - beta), a + 1 - (a - 1) * cos + beta, 2 * (a - 1 - (a + 1) * cos), a + 1 - (a - 1) * cos - beta];
}

function magnitudeDb(c: Biquad, freq: number, rate: number): number {
  const w = (2 * Math.PI * freq) / rate;
  const [b0, b1, b2, a0, a1, a2] = c;
  const nr = b0 + b1 * Math.cos(w) + b2 * Math.cos(2 * w);
  const ni = -(b1 * Math.sin(w) + b2 * Math.sin(2 * w));
  const dr = a0 + a1 * Math.cos(w) + a2 * Math.cos(2 * w);
  const di = -(a1 * Math.sin(w) + a2 * Math.sin(2 * w));
  return 10 * Math.log10((nr * nr + ni * ni) / (dr * dr + di * di));
}

/** Total gain in dB of the equaliser at a frequency (what the drawn curve shows). */
export function eqGainAt(eq: AudioEq, freq: number, rate = 48000): number {
  let db = 0;
  if (Math.abs(eq.lowGain) >= 0.05) {
    db += magnitudeDb(shelf('low', eq.lowFreq, eq.lowGain, rate), freq, rate);
  }
  for (const b of eq.bands) {
    if (Math.abs(b.gain) >= 0.05) {
      db += magnitudeDb(peaking(b.freq, b.gain, b.q, rate), freq, rate);
    }
  }
  if (Math.abs(eq.highGain) >= 0.05) {
    db += magnitudeDb(shelf('high', eq.highFreq, eq.highGain, rate), freq, rate);
  }
  return db;
}

export type EqHandle = 'low' | 0 | 1 | 2 | 'high';

/** Moves one handle of the curve to a frequency and a gain (kept to what the filter accepts). */
export function moveEqHandle(eq: AudioEq, handle: EqHandle, freq: number, gain: number): AudioEq {
  const g = Math.round(Math.min(EQ_RANGE_DB, Math.max(-EQ_RANGE_DB, gain)) * 10) / 10;
  const f = (lo: number, hi: number): number => Math.round(Math.min(hi, Math.max(lo, freq)));
  const full = fullEq(eq);
  if (handle === 'low') {
    return { ...full, lowGain: g, lowFreq: f(40, 600) };
  }
  if (handle === 'high') {
    return { ...full, highGain: g, highFreq: f(2000, 16000) };
  }
  const bands = full.bands.map((b, i): EqBand => (i === handle ? { ...b, freq: f(60, 16000), gain: g } : b));
  return { ...full, bands };
}

/** Changes the Q of a band (0.3..4). */
export function setBandQ(eq: AudioEq, index: 0 | 1 | 2, q: number): AudioEq {
  const full = fullEq(eq);
  return { ...full, bands: full.bands.map((b, i) => (i === index ? { ...b, q: Math.min(4, Math.max(0.3, q)) } : b)) };
}
