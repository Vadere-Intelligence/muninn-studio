import type { Clip, VideoEdit } from './types';

export const MIN_SPEED = 0.25;
export const MAX_SPEED = 16;

type Legacy = Pick<Clip, 'video' | 'speed' | 'stabilize' | 'freeze'>;

/** The video edits of a clip, with the legacy flat fields of lot 6d projects read through (same rule as `VideoFx.EditOf` in Muninn.Core). */
export function editOf(clip: Legacy): VideoEdit {
  let edit: VideoEdit = { ...(clip.video ?? {}) };
  if (clip.speed !== undefined && clip.speed !== null && Math.abs(clip.speed - 1) > 1e-3 && clip.speed > 0 && (edit.speed ?? 1) === 1) {
    edit = { ...edit, speed: Math.min(MAX_SPEED, Math.max(MIN_SPEED, clip.speed)) };
  }
  if (clip.stabilize && (edit.stabilize ?? 'off') === 'off') {
    edit = { ...edit, stabilize: 'normal' };
  }
  if (clip.freeze && !edit.freeze) {
    edit = { ...edit, freeze: true };
  }
  return edit;
}

/** The speed of a scene: the constant one, or the mean of its ramp (what decides how much of the source it uses). */
export function speedOf(clip: Legacy): number {
  const ramp = rampOf(clip);
  return Math.min(MAX_SPEED, Math.max(MIN_SPEED, ramp ? meanSpeed(ramp) : (editOf(clip).speed ?? 1)));
}

export function isFrozen(clip: Legacy): boolean {
  return !!editOf(clip).freeze;
}

/** Seconds of source that go by per second of film: 0 while the picture is frozen. */
export function sourceRate(clip: Legacy): number {
  return isFrozen(clip) ? 0 : speedOf(clip);
}

// ---- speed ramps (same maths as `VideoFx` in Muninn.Core) ----

export interface SpeedKey {
  at: number;
  speed: number;
}

export const MAX_RAMP_KEYS = 8;

/** The ramp of a clip cleaned like the server does: at least two keys, times in 0..1 and increasing, first at 0 and last at 1, speeds within the limits. Null without a usable ramp or when frozen. */
export function rampOf(clip: Legacy): SpeedKey[] | null {
  const edit = editOf(clip);
  const raw = edit.ramp;
  if (edit.freeze || !raw || raw.length < 2) {
    return null;
  }
  const keys: SpeedKey[] = [];
  const sorted = raw
    .slice(0, MAX_RAMP_KEYS)
    .map((k) => ({ at: Math.min(1, Math.max(0, k.at)), speed: Math.min(MAX_SPEED, Math.max(MIN_SPEED, k.speed)) }))
    .sort((a, b) => a.at - b.at);
  for (const k of sorted) {
    const last = keys[keys.length - 1];
    if (last && k.at - last.at < 1e-3) {
      keys[keys.length - 1] = { at: last.at, speed: k.speed };
      continue;
    }
    keys.push(k);
  }
  if (keys.length < 2) {
    return null;
  }
  keys[0] = { ...keys[0]!, at: 0 };
  keys[keys.length - 1] = { ...keys[keys.length - 1]!, at: 1 };
  return keys;
}

export function rampSpeedAt(keys: SpeedKey[], u: number): number {
  const x = Math.min(1, Math.max(0, u));
  for (let i = 1; i < keys.length; i++) {
    const b = keys[i]!;
    if (x <= b.at) {
      const a = keys[i - 1]!;
      const span = b.at - a.at;
      const k = span <= 1e-9 ? 1 : (x - a.at) / span;
      return a.speed + (b.speed - a.speed) * k;
    }
  }
  return keys[keys.length - 1]!.speed;
}

/** Area under the speed curve from the start to `u`: how far the picture has advanced, in scene durations of source. */
export function rampIntegral(keys: SpeedKey[], u: number): number {
  const x = Math.min(1, Math.max(0, u));
  let area = 0;
  for (let i = 1; i < keys.length && keys[i - 1]!.at < x; i++) {
    const end = Math.min(x, keys[i]!.at);
    area += ((keys[i - 1]!.speed + rampSpeedAt(keys, end)) / 2) * (end - keys[i - 1]!.at);
  }
  return area;
}

export function meanSpeed(keys: SpeedKey[]): number {
  return rampIntegral(keys, 1);
}

/** The part of a ramp between `a` and `b` (0..1) as a ramp of its own (times stretched back to 0..1). Used when a scene is cut in two. */
export function sliceRamp(keys: SpeedKey[], a: number, b: number): SpeedKey[] {
  const span = Math.max(1e-6, b - a);
  const inner = keys.filter((k) => k.at > a + 1e-3 && k.at < b - 1e-3).map((k) => ({ at: (k.at - a) / span, speed: k.speed }));
  return [{ at: 0, speed: rampSpeedAt(keys, a) }, ...inner, { at: 1, speed: rampSpeedAt(keys, b) }].slice(0, MAX_RAMP_KEYS);
}
