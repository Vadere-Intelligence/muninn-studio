import { editOf, isFrozen, MAX_SPEED, meanSpeed, MIN_SPEED, rampOf, speedOf, type SpeedKey } from './clipSpeed';
import { mapClip, MIN_PIECE } from './edit';
import { f, t } from './i18n';
import type { Clip, Project, VideoEdit } from './types';

export { editOf, isFrozen, MAX_SPEED, MIN_SPEED, rampOf, speedOf };
export type { SpeedKey };

/** The speeds the slider steps through (same limits as `VideoEdit` in Muninn.Core: 0.25 to 16). */
export const SPEED_STOPS = [0.25, 0.5, 0.75, 1, 1.5, 2, 4, 8, 16] as const;
/** The sound is only kept between these speeds (Muninn.Core drops it above 4x). */
export const SOUND_SPEEDS = { min: 0.25, max: 4 } as const;

/** Same as `VideoFx.IsEdited` on the server: any field that is not at its default. */
export function isDefaultEdit(edit: VideoEdit | null | undefined): boolean {
  if (!edit) {
    return true;
  }
  return (
    (edit.speed ?? 1) === 1 &&
    !edit.reverse &&
    (edit.slowQuality ?? 'auto') === 'auto' &&
    (edit.stabilize ?? 'off') === 'off' &&
    (edit.rotate ?? 0) === 0 &&
    !edit.flipHorizontal &&
    !edit.flipVertical &&
    (edit.deinterlace ?? true) &&
    (edit.denoise ?? 'off') === 'off' &&
    !edit.freeze &&
    !(edit.ramp && edit.ramp.length >= 2) &&
    !(edit.erase && edit.erase.length > 0)
  );
}

/** Merges a change into the clip's video edit; a clip that goes back to all defaults carries no `video` at all. */
export function setVideoEdit(project: Project, clipId: string, change: Partial<VideoEdit>): Project {
  return mapClip(project, clipId, (c) => withVideoEdit(c, change));
}

export function withVideoEdit(clip: Clip, change: Partial<VideoEdit>): Clip {
  const next = { ...editOf(clip), ...change };
  // The legacy flat fields of lot 6d move into `video` with the first edit.
  return { ...clip, speed: undefined, stabilize: undefined, freeze: undefined, video: isDefaultEdit(next) ? null : next };
}

/** Seconds on screen after a speed change: the same part of the source stays in, as far as the source allows (mirror of `VideoFx.VisibleAfterSpeedChange`). */
export function visibleAfterSpeedChange(visible: number, oldSpeed: number, newSpeed: number, sourceDuration: number, inPoint: number): number {
  const wanted = (visible * oldSpeed) / newSpeed;
  const limit = sourceDuration > 0 ? maxVisible(sourceDuration, inPoint, newSpeed) : Infinity;
  return Math.max(0.5, Math.min(wanted, limit));
}

/** Longest the clip can be on screen before it runs out of source. */
export function maxVisible(sourceDuration: number, inPoint: number, speed: number): number {
  return Math.max(0, sourceDuration - inPoint) / speed;
}

export interface SpeedName {
  /** "Cámara lenta", "Velocidad normal", "Rápida" or "Time-lapse". */
  name: string;
  /** "0,5×" (empty at normal speed). */
  factor: string;
}

export function speedName(speed: number): SpeedName {
  const factor = `${f.number(Number(speed.toFixed(2)), 2)}×`;
  if (speed < 0.995) {
    return { name: t('tools.speed.slow'), factor };
  }
  if (speed <= 1.005) {
    return { name: t('tools.speed.normal'), factor: '' };
  }
  return { name: speed >= 8 ? t('tools.speed.timelapse') : t('tools.speed.fast'), factor };
}

/** True when the sound of the clip is dropped at this speed. */
export function soundDropped(speed: number): boolean {
  return speed < SOUND_SPEEDS.min - 1e-6 || speed > SOUND_SPEEDS.max + 1e-6;
}

/** The analysis wrote that the camera shakes ("shaky" / "slight shake" in the reasons of the clip). */
export function looksShaky(why: string[] | undefined): boolean {
  return (why ?? []).some((w) => /\bshaky\b/i.test(w));
}

/** Seconds after the scene begins at the playhead, or null when the playhead is outside the scene. `start` is where the scene begins on the film timeline. */
export function offsetInScene(time: number, start: number, duration: number): number | null {
  const at = time - start;
  return at >= -0.05 && at <= duration + 0.05 ? Math.min(duration, Math.max(0, at)) : null;
}

/** Can the scene be cut at this moment (a piece of at least `MIN_PIECE` on each side)? */
export function canSplitAt(at: number | null, duration: number): boolean {
  return at !== null && at >= MIN_PIECE && at <= duration - MIN_PIECE;
}

/** Turns the clip a quarter turn (1 = clockwise, -1 = anticlockwise). */
export function turned(current: number | undefined, quarters: 1 | -1): 0 | 90 | 180 | 270 {
  return ((((current ?? 0) + 90 * quarters) % 360) + 360) % 360 as 0 | 90 | 180 | 270;
}

// ---- speed ramps ----

export const RAMP_PRESETS = [
  { id: 'end', keys: [{ at: 0, speed: 1 }, { at: 0.6, speed: 1 }, { at: 1, speed: 4 }] },
  { id: 'centre', keys: [{ at: 0, speed: 1 }, { at: 0.4, speed: 0.3 }, { at: 0.6, speed: 0.3 }, { at: 1, speed: 1 }] },
  { id: 'smooth', keys: [{ at: 0, speed: 0.5 }, { at: 0.5, speed: 1 }, { at: 1, speed: 2 }] },
] as const satisfies readonly { id: string; keys: SpeedKey[] }[];

/** The name of a ramp preset in the active language. */
export function rampLabel(id: (typeof RAMP_PRESETS)[number]['id']): string {
  return t(id === 'end' ? 'tools.ramp.end' : id === 'centre' ? 'tools.ramp.centre' : 'tools.ramp.smooth');
}

/** Which preset a ramp is (null for a hand-made one). */
export function rampPresetOf(keys: SpeedKey[] | null | undefined): (typeof RAMP_PRESETS)[number]['id'] | null {
  if (!keys) {
    return null;
  }
  const hit = RAMP_PRESETS.find((p) => p.keys.length === keys.length && p.keys.every((k, i) => Math.abs(k.at - keys[i]!.at) < 1e-3 && Math.abs(k.speed - keys[i]!.speed) < 1e-3));
  return hit?.id ?? null;
}

/** Keys from the editor, tidied the way the server does (sorted, ends at 0 and 1, speeds within the limits, at most four for the editor). */
export function tidyRamp(keys: SpeedKey[]): SpeedKey[] | null {
  return rampOf({ video: { ramp: keys.slice(0, 4) } });
}

/** True when the scene's own sound is dropped: frozen picture, a ramp, or faster than 4x. */
export function soundDroppedFor(clip: Parameters<typeof editOf>[0]): boolean {
  return isFrozen(clip) || rampOf(clip) !== null || soundDropped(speedOf(clip));
}

/** An edit of the scene and the length the engine has to give it (what is seen of it, without the halves of its transitions). */
export interface SpeedChange {
  change: (project: Project) => Project;
  durations: Record<string, number>;
}

/** The same part of the source stays on screen, so the scene gets longer or shorter with its speed (never past the end of the file). `visible` is what it shows now. */
function withLength(clip: Clip, patch: Partial<VideoEdit>, next: number, visible: number, sourceDuration: number): SpeedChange {
  const length = visibleAfterSpeedChange(visible, speedOf(clip), next, sourceDuration, clip.in ?? 0);
  return {
    // The clip's own length follows at once (the server confirms it), so a second change right after the first starts from the right numbers.
    change: (p) => mapClip(setVideoEdit(p, clip.id, patch), clip.id, (c) => ({ ...c, durationLocked: true, duration: c.duration - visible + length })),
    durations: { [clip.id]: Math.round(length * 100) / 100 },
  };
}

export function speedChange(clip: Clip, speed: number, visible: number, sourceDuration: number): SpeedChange {
  return withLength(clip, { speed }, speed, visible, sourceDuration);
}

/** A ramp (null takes it away): the length goes by its mean speed. */
export function rampChange(clip: Clip, keys: SpeedKey[] | null, visible: number, sourceDuration: number): SpeedChange {
  const ramp = keys ? tidyRamp(keys) : null;
  return withLength(clip, { ramp }, ramp ? meanSpeed(ramp) : (editOf(clip).speed ?? 1), visible, sourceDuration);
}
