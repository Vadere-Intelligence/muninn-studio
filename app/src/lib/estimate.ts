import { t } from './i18n';
// How long an export, a disc, a burn or a clean-up will take: a heuristic first, then what this computer measured on its own earlier jobs.

export type JobKind = 'film' | 'disc' | 'burn' | 'clean';

/** What decides the time of a job. `quantity` is film seconds (film, disc, clean) or gigabytes (burn). */
export interface EstimateInput {
  kind: JobKind;
  quantity: number;
  width?: number;
  height?: number;
  fps?: number;
  /** Video format: `h264`, `hevc`, `prores`, `vp9`, `av1`, `mpeg2`, `other` (film); `bd`, `uhd`, `dvd`, `avchd` (disc). */
  codec?: string;
  hdr?: boolean;
  /** A hardware video encoder is used (the server falls back to the CPU on its own: this is what the app asks for). */
  hardware?: boolean;
  /** Scenes and photos the export prepares first (analysis, upscaling): 0.12 s each, 4 s for each upscaled photo. */
  clips?: number;
  upscales?: number;
  /** Burn speed (0 = automatic). */
  speed?: number;
  /** Clean-up: `audio`/`video` file and the options chosen. */
  clean?: { video: boolean; audioNoise: boolean; normalize: boolean; stabilize: boolean; imageNoise: boolean };
}

/** One measured job: `rate` is real seconds per unit of `quantity`, `h` the heuristic rate for the same job (to scale other keys by the same factor). */
export interface Measurement {
  key: string;
  kind: JobKind;
  rate: number;
  h: number;
  at: number;
}

export interface TimeEstimate {
  seconds: number;
  /** True until a job with the same key has been measured. */
  approx: boolean;
  source: 'heuristic' | 'scaled' | 'learned';
}

/** How many measurements of a key are kept and averaged. */
export const KEEP_MEASUREMENTS = 5;
const KEEP_TOTAL = 60;

const FULL_HD = 1920 * 1080;

function sizeName(width?: number, height?: number): string {
  const w = Math.max(width ?? 1920, height ?? 1080);
  const h = Math.min(width ?? 1920, height ?? 1080);
  const vertical = (height ?? 0) > (width ?? 0);
  const tier = h >= 4000 ? '8k' : h >= 2000 || w >= 3600 ? '4k' : h >= 1000 ? '1080' : h >= 700 ? '720' : 'sd';
  return vertical ? `${tier}v` : tier;
}

/** What jobs are grouped by when learning: the same kind, size, frame rate, codec and encoder take the same time per second of film. */
export function keyOf(input: EstimateInput): string {
  const encoder = input.hardware ? 'hw' : 'cpu';
  if (input.kind === 'burn') {
    return `burn|speed${String(input.speed ?? 0)}`;
  }
  if (input.kind === 'clean') {
    const c = input.clean;
    return `clean|${c?.video ? 'v' : 'a'}|${[c?.audioNoise ? 'an' : '', c?.normalize ? 'ln' : '', c?.stabilize ? 'st' : '', c?.imageNoise ? 'dn' : ''].filter(Boolean).join('+')}`;
  }
  return `${input.kind}|${sizeName(input.width, input.height)}|${String(Math.round(input.fps ?? 25))}|${input.codec ?? 'h264'}${input.hdr ? '-hdr' : ''}|${encoder}`;
}

const CODEC_COST: Record<string, number> = { h264: 1, hevc: 2, prores: 0.7, vp9: 3, av1: 6, mpeg2: 0.9, other: 1.2, bd: 1, uhd: 2, dvd: 0.9, avchd: 1 };

/** Heuristic seconds of work per second of film (per GB for a burn), without the fixed part. */
export function heuristicRate(input: EstimateInput): number {
  if (input.kind === 'burn') {
    // Burning at n x of Blu-ray is 4.5 MB/s each, then the read-back check reads at about 40 MB/s.
    const burn = input.speed && input.speed > 0 ? 1000 / (4.5 * input.speed) : 1000 / 18;
    return burn + 1000 / 40;
  }
  if (input.kind === 'clean') {
    const c = input.clean;
    if (!c?.video) {
      return 0.02 + (c?.audioNoise ? 0.06 : 0) + (c?.normalize ? 0.03 : 0);
    }
    return 0.4 + (c.stabilize ? 0.5 : 0) + (c.imageNoise ? 0.25 : 0) + (c.audioNoise ? 0.03 : 0) + (c.normalize ? 0.02 : 0);
  }
  const pixels = Math.max(1, (input.width ?? 1920) * (input.height ?? 1080)) / FULL_HD;
  const fps = Math.max(1, input.fps ?? 25) / 25;
  const codec = input.codec ?? 'h264';
  let codecCost = CODEC_COST[codec] ?? 1;
  if (input.hardware && ['h264', 'hevc', 'bd', 'uhd', 'avchd'].includes(codec)) {
    codecCost *= codec === 'hevc' || codec === 'uhd' ? 0.5 : 0.6;
  }
  const encode = 0.35 * codecCost * (input.hdr ? 1.15 : 1);
  // The WebGL renderer and the picture read-back: the encoder is only part of it.
  const render = 0.2;
  const work = (render + encode) * Math.pow(pixels, 0.9) * fps;
  // A disc makes the film, encodes it for the disc, draws the menus and authors the image.
  return input.kind === 'disc' ? work * 2.2 : work;
}

/** Fixed seconds on top of the per-second rate: opening the renderer, preparing photos and videos, menus, loading the disc. */
export function overheadSeconds(input: EstimateInput): number {
  switch (input.kind) {
    case 'burn':
      return 60;
    case 'clean':
      return 3 + (input.clean?.stabilize ? 2 : 0);
    case 'disc':
      return 40 + (input.clips ?? 0) * 0.12 + (input.upscales ?? 0) * 4;
    default:
      return 10 + (input.clips ?? 0) * 0.12 + (input.upscales ?? 0) * 4;
  }
}

function median(values: number[]): number {
  const sorted = [...values].sort((a, b) => a - b);
  const mid = Math.floor(sorted.length / 2);
  return sorted.length % 2 === 1 ? sorted[mid]! : (sorted[mid - 1]! + sorted[mid]!) / 2;
}

/** The measurements of a key, newest `KEEP_MEASUREMENTS`. */
function lastOf(measurements: Measurement[], pick: (m: Measurement) => boolean): Measurement[] {
  return measurements
    .filter(pick)
    .sort((a, b) => a.at - b.at)
    .slice(-KEEP_MEASUREMENTS);
}

/**
 * Seconds a job will take. With measurements of the same key: their median rate. With measurements of other jobs of the same kind: the heuristic
 * scaled by how much faster or slower this computer was than the heuristic. Otherwise the plain heuristic.
 */
export function estimate(input: EstimateInput, measurements: Measurement[]): TimeEstimate {
  const quantity = Math.max(0, input.quantity);
  const h = heuristicRate(input);
  const key = keyOf(input);
  const same = lastOf(measurements, (m) => m.key === key);
  if (same.length > 0) {
    return { seconds: Math.max(1, median(same.map((m) => m.rate)) * quantity), approx: false, source: 'learned' };
  }
  const kind = lastOf(measurements, (m) => m.kind === input.kind && m.h > 0);
  const factor = kind.length > 0 ? median(kind.map((m) => m.rate / m.h)) : 1;
  return { seconds: Math.max(1, (h * quantity + overheadSeconds(input)) * factor), approx: true, source: kind.length > 0 ? 'scaled' : 'heuristic' };
}

/** Adds a finished job to the list (nothing for a job too short to tell or one that was cut short). */
export function addMeasurement(measurements: Measurement[], input: EstimateInput, elapsedSeconds: number, now = Date.now()): Measurement[] {
  if (input.quantity <= 0 || elapsedSeconds <= 0 || !Number.isFinite(elapsedSeconds)) {
    return measurements;
  }
  const entry: Measurement = { key: keyOf(input), kind: input.kind, rate: elapsedSeconds / input.quantity, h: heuristicRate(input) + overheadSeconds(input) / input.quantity, at: now };
  return [...measurements, entry].sort((a, b) => a.at - b.at).slice(-KEEP_TOTAL);
}

/** «25 min», «1 h 20 min», «menos de un minuto». */
export function durationText(seconds: number): string {
  if (seconds < 45) {
    return t('tools.estimate.underMinute');
  }
  let minutes = Math.round(seconds / 60);
  if (minutes >= 10) {
    minutes = Math.round(minutes / 5) * 5;
  }
  if (minutes < 60) {
    return `${String(minutes)} min`;
  }
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  return rest > 0 ? `${String(hours)} h ${String(rest)} min` : `${String(hours)} h`;
}

/** «Tardará aprox. 25 min» until this computer has measured a job like it, «Tardará unos 25 min» after. */
export function timeText(e: TimeEstimate): string {
  const text = durationText(e.seconds);
  if (e.seconds < 45) {
    return t('tools.estimate.lessThanMinute');
  }
  return t(e.approx ? 'tools.estimate.approx' : 'tools.estimate.about', { time: text });
}

/** The sum of several estimates, «aprox.» when any of them is. */
export function totalEstimate(estimates: TimeEstimate[]): TimeEstimate {
  return { seconds: estimates.reduce((s, e) => s + e.seconds, 0), approx: estimates.some((e) => e.approx), source: estimates.every((e) => e.source === 'learned') ? 'learned' : 'scaled' };
}
