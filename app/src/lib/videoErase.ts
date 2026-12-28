import { editOf, speedOf } from './clipSpeed';
import { t } from './i18n';
import type { Clip, VideoEraseKey, VideoEraseOp } from './types';

/** Share of the frame above which the object is "large" (same number as `VideoEraseSettings.LargeCoverage` on the server). */
export const LARGE_COVERAGE = 0.3;
/** The share of the frames that must be large for the warning (same rule as the server's `warning`). */
export const LARGE_SHARE = 0.5;
/** The licence line shown wherever the feature is offered: `t('tools.videoErase.licenceNote')`; the warning for a large object: `t('tools.videoErase.largeWarning')`. */

/** The part of the source file a clip shows, in source seconds. */
export function clipWindow(clip: Pick<Clip, 'in' | 'duration' | 'video' | 'speed' | 'freeze' | 'stabilize'>): { start: number; end: number } {
  const start = clip.in ?? 0;
  return { start, end: start + clip.duration * speedOf(clip) };
}

/** The removals of a clip (all of them, switched on or off). */
export function erasesOf(clip: Pick<Clip, 'video' | 'speed' | 'freeze' | 'stabilize'>): VideoEraseOp[] {
  return editOf(clip).erase ?? [];
}

/** The ones that are switched on and have something marked. */
export function activeErases(ops: VideoEraseOp[]): VideoEraseOp[] {
  return ops.filter((o) => o.enabled !== false && o.keys.length > 0 && o.end > o.start);
}

/** Does the filled file of these removals cover what the clip shows now? (Same rule as `VideoEraseResult.Find`.) */
export function coversClip(ops: VideoEraseOp[], clip: Pick<Clip, 'in' | 'duration' | 'video' | 'speed' | 'freeze' | 'stabilize'>): boolean {
  const active = activeErases(ops);
  if (active.length === 0) {
    return true;
  }
  const w = clipWindow(clip);
  const start = Math.min(...active.map((o) => o.start));
  const end = Math.max(...active.map((o) => o.end));
  return w.start >= start - 0.001 && w.end <= end + 0.25;
}

/** What the server says about the result of a clip's removals (`videoErase.status`). */
export type EraseState = 'none' | 'ready' | 'missing' | 'outOfDate';

/** Same limit as `VideoEraseSettings.MaxSeconds` on the server (the server's `videoErase.info` also reports it). */
export const MAX_SECONDS = 15;

/** The removals refitted to what the clip shows now: the filled stretch is always the whole clip window. */
export function refitToClip(ops: VideoEraseOp[], clip: Pick<Clip, 'in' | 'duration' | 'video' | 'speed' | 'freeze' | 'stabilize'>): VideoEraseOp[] {
  const w = clipWindow(clip);
  return ops.map((o) => ({ ...o, start: w.start, end: w.end }));
}

/** Does the removal's result need running again, by the server's word or because the clip left the filled stretch? */
export function needsRun(state: EraseState, ops: VideoEraseOp[], clip: Pick<Clip, 'in' | 'duration' | 'video' | 'speed' | 'freeze' | 'stabilize'>): 'missing' | 'stale' | null {
  if (activeErases(ops).length === 0) {
    return null;
  }
  if (!coversClip(ops, clip)) {
    return 'stale';
  }
  return state === 'missing' || state === 'outOfDate' ? 'missing' : null;
}

/** Adds or replaces the marked frame at (almost) the same moment. Keys stay sorted by time. */
export function withKey(keys: VideoEraseKey[], key: VideoEraseKey, epsilon = 0.04): VideoEraseKey[] {
  return [...keys.filter((k) => Math.abs(k.t - key.t) > epsilon), key].sort((a, b) => a.t - b.t);
}

/** The marked frame closest to `t`, when one is within `epsilon` seconds. */
export function keyNear(keys: VideoEraseKey[], t: number, epsilon = 0.04): VideoEraseKey | null {
  return keys.find((k) => Math.abs(k.t - t) <= epsilon) ?? null;
}

/** "1 min 5 s", "42 s", "unos segundos"; for the time left of a long job. */
export function etaText(seconds: number | null | undefined): string {
  if (seconds === null || seconds === undefined || !Number.isFinite(seconds)) {
    return '';
  }
  const s = Math.max(0, Math.round(seconds));
  if (s < 5) {
    return t('tools.videoErase.fewSeconds');
  }
  if (s < 60) {
    return `${s} s`;
  }
  const m = Math.floor(s / 60);
  return `${m} min ${s % 60} s`;
}

/** Warning for the followed object: it covers a large part of the frame for most of the clip, so there is no background to recover. */
export function trackWarning(largeShare: number): string | null {
  return largeShare >= LARGE_SHARE ? t('tools.videoErase.largeWarning') : null;
}

/** Short name of a removal for the list: "Objeto 2 · 0:03 a 0:07". */
export function removalLabel(op: VideoEraseOp, index: number): string {
  const clock = (s: number): string => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, '0')}`;
  return t('tools.videoErase.label', { n: index + 1, from: clock(op.start), to: clock(op.end) });
}

/** Pixels the mask grows before filling, unless the person says another number (same as `VideoEraseSettings.DefaultGrow`). */
export const DEFAULT_GROW = 18;

/** A removal of what is marked in some frames, over all that the scene shows: a shorter stretch would leave the object in the rest. */
export function newRemoval(clip: Parameters<typeof clipWindow>[0], keys: VideoEraseKey[], grow: number): VideoEraseOp {
  return { id: newVideoEraseId(), ...clipWindow(clip), keys, grow: grow === DEFAULT_GROW ? null : grow };
}

export function newVideoEraseId(): string {
  return Math.random().toString(36).slice(2, 10);
}
