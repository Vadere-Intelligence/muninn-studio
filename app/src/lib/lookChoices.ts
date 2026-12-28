// What each choice of the «Aspecto» panel writes in the look, besides the value itself: a filter keeps the strength it had, «none» in a scene hides the one of
// the film, a turn forgets the crop... Pure patches for `patchLook`, for the panel and for the agent.
import type { LeakStyle, Look, LookFrameStyle, RestoreMode } from 'muninn-renderer';
import type { Rect } from './types';

/** A scene can say «none» over the look of the film; the film only has nothing. */
export type LookScope = 'clip' | 'film';

const nothing = (scope: LookScope): 'none' | null => (scope === 'clip' ? 'none' : null);

export const DEFAULT_LEAK_AMOUNT = 0.6;

export function chooseFilter(look: Look | null, id: string | null, scope: LookScope): Partial<Look> {
  return id ? { preset: id, intensity: look?.intensity ?? null } : { preset: nothing(scope), intensity: null };
}

export function chooseLeak(look: Look | null, id: LeakStyle | null, scope: LookScope): Partial<Look> {
  return id ? { leak: id, leakAmount: look?.leakAmount ?? DEFAULT_LEAK_AMOUNT } : { leak: nothing(scope) };
}

export function chooseEffect(effect: { id: string; amount: number } | null, scope: LookScope): Partial<Look> {
  return effect ? { fx: effect.id, fxAmount: effect.amount } : { fx: nothing(scope), fxAmount: null };
}

export function chooseFrame(look: Look | null, style: LookFrameStyle): Partial<Look> {
  return { frame: style === 'none' ? null : { style, color: look?.frame?.color ?? null, size: look?.frame?.size ?? null } };
}

export function removeLut(scope: LookScope): Partial<Look> {
  return { lut: scope === 'clip' ? '' : null, lutIntensity: null };
}

/** A quarter turn (clockwise degrees) more. The crop goes: it was a rectangle of the picture before it. */
export function turnPicture(look: Look | null, degrees: 90 | 180 | 270): Partial<Look> {
  return { rotate: ((look?.rotate ?? 0) + degrees) % 360, crop: null };
}

/** Width over height of the picture once turned, which is the one the crop is drawn on. `aspect` is that of the picture as it was taken. */
export function turnedAspect(look: Look | null, aspect: number): number {
  const odd = (((look?.rotate ?? 0) % 360) / 90) % 2 !== 0;
  return odd ? 1 / aspect : aspect;
}

/** The smallest side a crop can have. */
export const MIN_CROP = 0.08;

export const CROP_RATIOS: { label: string; value: number }[] = [
  { label: '16:9', value: 16 / 9 },
  { label: '4:3', value: 4 / 3 },
  { label: '3:2', value: 3 / 2 },
  { label: '1:1', value: 1 },
  { label: '9:16', value: 9 / 16 },
];

/** The biggest centred crop with a picture aspect `target`, in a frame of aspect `frame` (both width / height). */
export function aspectCrop(target: number, frame: number): Rect {
  const w = Math.min(1, target / frame);
  const h = Math.min(1, frame / target);
  return { x: (1 - w) / 2, y: (1 - h) / 2, w, h };
}

/** A crop that leaves almost the whole picture is no crop. */
export function cropOrWhole(crop: Rect): Rect | null {
  return crop.w > 0.97 && crop.h > 0.97 ? null : crop;
}

/** The picture as it was taken: no crop, turn, straightening or perspective. */
export const WHOLE_PICTURE: Partial<Look> = { crop: null, rotate: null, straighten: null, perspective: null };

export function chooseRestore(look: Look | null, mode: RestoreMode): Partial<Look> {
  return mode === 'off' ? { restore: null, restoreAmount: null } : { restore: mode, restoreAmount: look?.restoreAmount ?? null };
}

export function chooseColorize(look: Look | null, on: boolean): Partial<Look> {
  return on ? { colorize: true, colorizeAmount: look?.colorizeAmount ?? null } : { colorize: null, colorizeAmount: null };
}

export function chooseUpscale(mode: 'auto' | 'on' | 'off'): Partial<Look> {
  return { upscale: mode === 'auto' ? null : mode };
}

/** «Quitar todos los cambios». */
export function clearLook(look: Look | null): Partial<Look> {
  return Object.fromEntries(Object.keys(look ?? {}).map((k) => [k, null]));
}
