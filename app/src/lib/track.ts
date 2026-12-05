import { sourceRate } from './clipSpeed';
import type { TrackKeyframe, TrackPoint, TrackSpec } from 'muninn-renderer';
import type { Clip } from './types';
import { f, t as tr } from './i18n';

export type { TrackKeyframe, TrackPoint, TrackSpec };

/** Keyframes closer than this (source seconds) to a hand-placed one are replaced by it. */
export const MANUAL_REACH = 0.12;

/** Where the tracked object is at a source offset (seconds after `sourceIn`): linear between keyframes, held at both ends. */
export function sampleKeyframes(keyframes: readonly TrackKeyframe[], t: number): { x: number; y: number } | null {
  if (keyframes.length === 0) {
    return null;
  }
  const first = keyframes[0] as TrackKeyframe;
  const last = keyframes[keyframes.length - 1] as TrackKeyframe;
  if (t <= first.t) {
    return { x: first.x, y: first.y };
  }
  if (t >= last.t) {
    return { x: last.x, y: last.y };
  }
  let lo = 0;
  let hi = keyframes.length - 1;
  while (hi - lo > 1) {
    const mid = (lo + hi) >> 1;
    if ((keyframes[mid] as TrackKeyframe).t <= t) {
      lo = mid;
    } else {
      hi = mid;
    }
  }
  const a = keyframes[lo] as TrackKeyframe;
  const b = keyframes[hi] as TrackKeyframe;
  const k = b.t - a.t <= 1e-9 ? 0 : (t - a.t) / (b.t - a.t);
  return { x: a.x + (b.x - a.x) * k, y: a.y + (b.y - a.y) * k };
}

/** Seconds of the source (counted from the track's `sourceIn`) that the film shows `local` seconds after the scene starts. */
export function sourceOffset(clip: Pick<Clip, 'in' | 'video' | 'speed' | 'stabilize' | 'freeze'>, track: Pick<TrackSpec, 'sourceIn'>, local: number): number {
  const speed = sourceRate(clip);
  return (clip.in ?? 0) - track.sourceIn + Math.max(0, local) * speed;
}

/** Second of the source file that is on screen `local` seconds after the scene starts (for asking for a still frame). */
export function sourceSecond(clip: Pick<Clip, 'in' | 'video' | 'speed' | 'stabilize' | 'freeze'>, local: number): number {
  const speed = sourceRate(clip);
  return Math.max(0, (clip.in ?? 0) + Math.max(0, local) * speed);
}

/** Puts the object at (x, y) at a source offset by hand: the nearby automatic points go away so the correction is not pulled back. */
export function withManualKeyframe(track: TrackSpec, t: number, x: number, y: number): TrackSpec {
  const kept = track.keyframes.filter((k) => k.manual || Math.abs(k.t - t) > MANUAL_REACH);
  const same = kept.filter((k) => !(k.manual && Math.abs(k.t - t) <= MANUAL_REACH));
  const next = [...same, { t: Math.round(t * 1000) / 1000, x: clamp01(x), y: clamp01(y), manual: true }].sort((a, b) => a.t - b.t);
  return { ...track, keyframes: next };
}

/** The hand-placed points (for listing and removing them). */
export function manualKeyframes(track: TrackSpec): TrackKeyframe[] {
  return track.keyframes.filter((k) => k.manual);
}

/** Back to what the tracker found: drops the corrections of one point (the line closes up on its own, it is interpolated). */
export function withoutKeyframe(track: TrackSpec, t: number): TrackSpec {
  return { ...track, keyframes: track.keyframes.filter((k) => Math.abs(k.t - t) > 1e-6) };
}

/** Moves a tracked item by dragging it: only the offset changes (the object stays where the tracker saw it). `x`, `y` are where the item ended up. */
export function offsetFor(track: TrackSpec, tracked: { x: number; y: number }, x: number, y: number): TrackSpec {
  return { ...track, offsetX: Math.round((x - (tracked.x - track.offsetX)) * 10000) / 10000, offsetY: Math.round((y - (tracked.y - track.offsetY)) * 10000) / 10000 };
}

/** The baked path moved by a change of the offset, so the preview follows the drag before the server bakes it again. */
export function shiftPath(path: readonly TrackPoint[], dx: number, dy: number): TrackPoint[] {
  return path.map((p) => ({ ...p, x: p.x + dx, y: p.y + dy }));
}

/** The scene the object is in is still there and is a video. */
export function trackIsValid(track: TrackSpec | null | undefined, clips: readonly Clip[]): boolean {
  return !!track && clips.some((c) => c.id === track.clipId && c.kind === 'video') && track.keyframes.length > 0;
}

function clamp01(v: number): number {
  return Math.min(1, Math.max(0, v));
}

/** A line for people: how long the object was followed, and where it was lost. */
export function describeTrack(track: TrackSpec): string {
  const last = track.keyframes[track.keyframes.length - 1];
  const seconds = last ? Math.round(last.t * 10) / 10 : 0;
  return track.lostAt != null ? tr('tools.track.followingLost', { seconds: f.number(seconds, 1), lost: f.number(Math.round(track.lostAt * 10) / 10, 1) }) : tr('tools.track.following', { seconds: f.number(seconds, 1) });
}
