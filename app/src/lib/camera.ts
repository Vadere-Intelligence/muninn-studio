import { cameraPathAt, naturalSeconds } from 'muninn-renderer';
import { t } from './i18n';
import type { KenBurns, Rect } from './types';

export interface CameraPreset {
  id: string;
  label: string;
  /** What the camera does, in one short phrase. */
  hint: string;
  move: KenBurns;
}

const r = (x: number, y: number, w: number): Rect => ({ x, y, w, h: w });

/** Ready-made camera movements for a photo. The windows are in layout space (the film's shape), 1 = the whole picture. */
export const CAMERA_PRESETS: CameraPreset[] = [
  { id: 'in', get label() { return t('misc.camera.preset.in.label'); }, get hint() { return t('misc.camera.preset.in.hint'); }, move: { from: r(0, 0, 1), to: r(0.15, 0.15, 0.7), easing: 'ease-in-out' } },
  { id: 'out', get label() { return t('misc.camera.preset.out.label'); }, get hint() { return t('misc.camera.preset.out.hint'); }, move: { from: r(0.15, 0.15, 0.7), to: r(0, 0, 1), easing: 'ease-in-out' } },
  { id: 'pan-right', get label() { return t('misc.camera.preset.pan-right.label'); }, get hint() { return t('misc.camera.preset.pan-right.hint'); }, move: { from: r(0, 0.15, 0.7), to: r(0.3, 0.15, 0.7), easing: 'linear' } },
  { id: 'pan-left', get label() { return t('misc.camera.preset.pan-left.label'); }, get hint() { return t('misc.camera.preset.pan-left.hint'); }, move: { from: r(0.3, 0.15, 0.7), to: r(0, 0.15, 0.7), easing: 'linear' } },
  { id: 'rise', get label() { return t('misc.camera.preset.rise.label'); }, get hint() { return t('misc.camera.preset.rise.hint'); }, move: { from: r(0.15, 0.3, 0.7), to: r(0.15, 0, 0.7), easing: 'linear' } },
  { id: 'fall', get label() { return t('misc.camera.preset.fall.label'); }, get hint() { return t('misc.camera.preset.fall.hint'); }, move: { from: r(0.15, 0, 0.7), to: r(0.15, 0.3, 0.7), easing: 'linear' } },
  { id: 'pulse', get label() { return t('misc.camera.preset.pulse.label'); }, get hint() { return t('misc.camera.preset.pulse.hint'); }, move: { from: r(0.1, 0.1, 0.8), via: [r(0, 0, 1)], to: r(0.1, 0.1, 0.8), easing: 'ease-in-out' } },
  { id: 'tour', get label() { return t('misc.camera.preset.tour.label'); }, get hint() { return t('misc.camera.preset.tour.hint'); }, move: { from: r(0, 0, 0.6), via: [r(0.4, 0.4, 0.6)], to: r(0, 0, 1), easing: 'ease-in-out' } },
];

/** The move a scene starts with when the person takes the camera. */
export const DEFAULT_MOVE: KenBurns = { from: { x: 0, y: 0, w: 1, h: 1 }, to: { x: 0.15, y: 0.15, w: 0.7, h: 0.7 }, easing: 'ease-in-out' };

/** True when two moves are the same up to a rounding error (the timing is not compared: a preset keeps its look with any pauses). */
export function sameMove(a: KenBurns, b: KenBurns): boolean {
  const close = (p: Rect, q: Rect): boolean => Math.abs(p.x - q.x) + Math.abs(p.y - q.y) + Math.abs(p.w - q.w) < 0.002;
  const av = a.via ?? [];
  const bv = b.via ?? [];
  return close(a.from, b.from) && close(a.to, b.to) && av.length === bv.length && av.every((v, i) => close(v, bv[i] as Rect));
}

/** The preset a move matches, if any (to light up its chip). */
export function presetOf(move: KenBurns): CameraPreset | null {
  return CAMERA_PRESETS.find((p) => sameMove(p.move, move)) ?? null;
}

/** A waypoint halfway between the start and the end of the move. */
export function midpoint(move: KenBurns): Rect {
  const { from, to } = move;
  return { x: (from.x + to.x) / 2, y: (from.y + to.y) / 2, w: (from.w + to.w) / 2, h: (from.h + to.h) / 2 };
}

/** The window of the camera at `t` (0..1) of the move: the renderer's own maths for a move with timing (1000 fps, so `t` is the share of the time), the plain split otherwise. */
export function cameraAt(move: KenBurns, t: number): Rect {
  const at = Math.min(1, Math.max(0, t));
  if (move.timing && move.timing.length > 0) {
    return cameraPathAt(move, at * 1000, 1001, 1000);
  }
  const points = [move.from, ...(move.via ?? []), move.to];
  const scaled = at * (points.length - 1);
  const i = Math.min(points.length - 2, Math.floor(scaled));
  const k = scaled - i;
  const a = points[i] as Rect;
  const b = points[i + 1] as Rect;
  return { x: a.x + (b.x - a.x) * k, y: a.y + (b.y - a.y) * k, w: a.w + (b.w - a.w) * k, h: a.h + (b.h - a.h) * k };
}

// ---- points of a path (the list in the inspector) ----

export type SpeedId = 'slow' | 'normal' | 'fast';

/** Speeds of a stretch, as the multiplier the model stores (see `KenBurns.timing`). */
export const SPEEDS: { id: SpeedId; label: string; value: number }[] = [
  { id: 'slow', get label() { return t('misc.camera.speed.slow'); }, value: 0.5 },
  { id: 'normal', get label() { return t('misc.camera.speed.normal'); }, value: 1 },
  { id: 'fast', get label() { return t('misc.camera.speed.fast'); }, value: 2 },
];

/** Pauses offered on a point, in seconds. */
export const HOLDS = [0, 0.5, 1, 2, 3];

export interface CameraPoint {
  rect: Rect;
  /** Seconds the camera rests here. */
  hold: number;
  /** Speed of the stretch that arrives here (the first point has none). */
  speed: number;
}

/** The points of a move in order: where it starts, the points it passes through and where it ends, each with its pause and speed. */
export function pointsOf(move: KenBurns): CameraPoint[] {
  const rects = [move.from, ...(move.via ?? []), move.to];
  return rects.map((rect, i) => ({ rect, hold: move.timing?.[i]?.hold ?? 0, speed: move.timing?.[i]?.speed ?? 1 }));
}

/** The move for a list of points. It always carries `timing`, so it follows the smooth path. */
export function withPoints(move: KenBurns, points: CameraPoint[]): KenBurns {
  const list = points.length >= 2 ? points : [points[0] as CameraPoint, points[0] as CameraPoint];
  return {
    ...move,
    from: (list[0] as CameraPoint).rect,
    to: (list[list.length - 1] as CameraPoint).rect,
    via: list.length > 2 ? list.slice(1, -1).map((p) => p.rect) : null,
    timing: list.map((p, i) => ({ ...(p.hold > 0 ? { hold: p.hold } : {}), ...(i > 0 && p.speed !== 1 ? { speed: p.speed } : {}) })),
  };
}

/** The same move with the smooth path (a preset, or an old move that had no timing). */
export function smooth(move: KenBurns): KenBurns {
  return move.timing && move.timing.length > 0 ? move : withPoints(move, pointsOf(move));
}

/** Seconds a photo has to be seen for its move to go at its natural pace; `overlap` are those the halves of its transitions add to it. */
export function secondsForMove(move: KenBurns, overlap: number): number {
  return Math.min(60, Math.max(1, Math.round((naturalSeconds(smooth(move)) - overlap) * 10) / 10));
}

export function speedIdOf(speed: number): SpeedId {
  return speed < 0.75 ? 'slow' : speed > 1.4 ? 'fast' : 'normal';
}

/** «Start», «Point 2»..., «End». */
export function pointName(index: number, count: number): string {
  return index === 0 ? t('misc.camera.point.start') : index === count - 1 ? t('misc.camera.point.end') : t('misc.camera.point.n', { number: index + 1 });
}

const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));

/** Smallest window the camera may zoom in to (a fraction of the picture). */
export const MIN_WINDOW = 0.15;

/** The same window made `factor` times smaller (> 1 zooms in), around its centre and inside the picture. */
export function zoomRect(rect: Rect, factor: number): Rect {
  const w = clamp(rect.w / factor, MIN_WINDOW, 1);
  const cx = rect.x + rect.w / 2;
  const cy = rect.y + rect.h / 2;
  return { x: clamp(cx - w / 2, 0, 1 - w), y: clamp(cy - w / 2, 0, 1 - w), w, h: w };
}

type Handle = 'move' | 'nw' | 'ne' | 'sw' | 'se';

/** Moves or resizes a window of the output frame (the zoom is the same on both axes, so the window keeps the film's shape). */
export function dragRect(start: Rect, handle: Handle, dx: number, dy: number): Rect {
  if (handle === 'move') {
    return { ...start, x: clamp(start.x + dx, 0, 1 - start.w), y: clamp(start.y + dy, 0, 1 - start.h) };
  }
  // Corner resize: the opposite corner stays where it is.
  const ax = handle.includes('w') ? start.x + start.w : start.x;
  const ay = handle.includes('n') ? start.y + start.h : start.y;
  const grow = handle === 'se' || handle === 'nw' ? (dx + dy) / 2 : (dx - dy) / 2;
  const sign = handle === 'se' || handle === 'ne' ? 1 : -1;
  const maxW = Math.min(handle.includes('w') ? ax : 1 - ax, handle.includes('n') ? ay : 1 - ay);
  const w = clamp(start.w + sign * grow, MIN_WINDOW, Math.max(MIN_WINDOW, maxW));
  return { x: handle.includes('w') ? ax - w : ax, y: handle.includes('n') ? ay - w : ay, w, h: w };
}

/** A new point after `index`: halfway to the next one, or a copy of the last. */
export function insertAfter(points: CameraPoint[], index: number): CameraPoint[] {
  const here = points[index] as CameraPoint;
  const next = points[index + 1];
  const rect = next ? { x: (here.rect.x + next.rect.x) / 2, y: (here.rect.y + next.rect.y) / 2, w: (here.rect.w + next.rect.w) / 2, h: (here.rect.h + next.rect.h) / 2 } : here.rect;
  return [...points.slice(0, index + 1), { rect, hold: 0, speed: 1 }, ...points.slice(index + 1)];
}

/** Moves the point at `from` to the place `to`, keeping the pause and speed with it. */
export function reorder(points: CameraPoint[], from: number, to: number): CameraPoint[] {
  const next = points.slice();
  const [moved] = next.splice(from, 1);
  next.splice(to, 0, moved as CameraPoint);
  return next;
}

/** The window of this size around a point, inside the picture. */
export function windowAt(cx: number, cy: number, size: number): Rect {
  const w = clamp(size, MIN_WINDOW, 1);
  return { x: clamp(cx - w / 2, 0, 1 - w), y: clamp(cy - w / 2, 0, 1 - w), w, h: w };
}

/** A square window around a face box (layout space), with a bit of room, inside the picture. */
export function windowForFace(face: Rect): Rect {
  return windowAt(face.x + face.w / 2, face.y + face.h / 2, Math.max(face.w, face.h) * 1.15);
}

/** «Ir a las caras»: starts on the whole picture, goes to each face (left to right) and rests on it, and ends zooming out. Null without faces. */
export function facesMove(faces: Rect[]): KenBurns | null {
  const list = faces
    .slice(0, 6)
    .sort((a, b) => a.x - b.x)
    .map(windowForFace);
  if (list.length === 0) {
    return null;
  }
  const whole: Rect = { x: 0, y: 0, w: 1, h: 1 };
  const points: CameraPoint[] = [{ rect: whole, hold: 0, speed: 1 }, ...list.map((rect) => ({ rect, hold: 1, speed: 1 })), { rect: whole, hold: 0, speed: 0.5 }];
  return withPoints({ from: whole, to: whole, easing: 'ease-in-out' }, points);
}
