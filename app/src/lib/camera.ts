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
  { id: 'in', label: 'Acercar', hint: 'Se acerca al centro', move: { from: r(0, 0, 1), to: r(0.15, 0.15, 0.7), easing: 'ease-in-out' } },
  { id: 'out', label: 'Alejar', hint: 'Se aleja y enseña todo', move: { from: r(0.15, 0.15, 0.7), to: r(0, 0, 1), easing: 'ease-in-out' } },
  { id: 'pan-right', label: 'Derecha', hint: 'Barrido lento hacia la derecha', move: { from: r(0, 0.15, 0.7), to: r(0.3, 0.15, 0.7), easing: 'linear' } },
  { id: 'pan-left', label: 'Izquierda', hint: 'Barrido lento hacia la izquierda', move: { from: r(0.3, 0.15, 0.7), to: r(0, 0.15, 0.7), easing: 'linear' } },
  { id: 'rise', label: 'Subir', hint: 'La cámara sube', move: { from: r(0.15, 0.3, 0.7), to: r(0.15, 0, 0.7), easing: 'linear' } },
  { id: 'fall', label: 'Bajar', hint: 'La cámara baja', move: { from: r(0.15, 0, 0.7), to: r(0.15, 0.3, 0.7), easing: 'linear' } },
  { id: 'pulse', label: 'Latido', hint: 'Se abre y se cierra', move: { from: r(0.1, 0.1, 0.8), via: [r(0, 0, 1)], to: r(0.1, 0.1, 0.8), easing: 'ease-in-out' } },
  { id: 'tour', label: 'Recorrido', hint: 'De una esquina a la otra y se abre', move: { from: r(0, 0, 0.6), via: [r(0.4, 0.4, 0.6)], to: r(0, 0, 1), easing: 'ease-in-out' } },
];

/** True when two moves are the same up to a rounding error. */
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

/** A waypoint halfway between the start and the end of the move (where "add a point in the middle" puts it). */
export function midpoint(move: KenBurns): Rect {
  const { from, to } = move;
  return { x: (from.x + to.x) / 2, y: (from.y + to.y) / 2, w: (from.w + to.w) / 2, h: (from.h + to.h) / 2 };
}

/** The window of the camera at `t` (0..1) of the move, with the same maths as the renderer (`windowAt`) but without easing. */
export function cameraAt(move: KenBurns, t: number): Rect {
  const points = [move.from, ...(move.via ?? []), move.to];
  const scaled = Math.min(1, Math.max(0, t)) * (points.length - 1);
  const i = Math.min(points.length - 2, Math.floor(scaled));
  const k = scaled - i;
  const a = points[i] as Rect;
  const b = points[i + 1] as Rect;
  return { x: a.x + (b.x - a.x) * k, y: a.y + (b.y - a.y) * k, w: a.w + (b.w - a.w) * k, h: a.h + (b.h - a.h) * k };
}
