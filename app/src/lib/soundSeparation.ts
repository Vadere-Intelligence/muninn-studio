// «Separar sonido»: the levels of the voices, the music and the noise of a video scene's own sound (same rules as `SoundSeparation` and `SoundStems` in Muninn.Core).
import { editOf, rampOf, speedOf } from './clipSpeed';
import { mapClip } from './edit';
import type { Clip, Project, SoundSeparation } from './types';

/** Highest level of a slider (150 %), the same as `SoundSeparationSettings.MaxGain`. */
export const MAX_LEVEL = 1.5;
/** Step of the sliders (1 %). */
export const LEVEL_STEP = 0.01;

export type SeparationPartId = 'voices' | 'music' | 'noise';
export type SeparationPresetId = 'voices-only' | 'no-music' | 'no-noise' | 'original';

export const SEPARATION_PARTS: readonly SeparationPartId[] = ['voices', 'music', 'noise'];

export interface SeparationLevels {
  voices: number;
  music: number;
  noise: number;
}

export const SEPARATION_PRESETS: readonly { id: SeparationPresetId; levels: SeparationLevels }[] = [
  { id: 'voices-only', levels: { voices: 1, music: 0, noise: 0 } },
  { id: 'no-music', levels: { voices: 1, music: 0, noise: 1 } },
  { id: 'no-noise', levels: { voices: 1, music: 1, noise: 0 } },
  { id: 'original', levels: { voices: 1, music: 1, noise: 1 } },
];

const SAME: SeparationLevels = { voices: 1, music: 1, noise: 1 };

/** A level inside 0..150 %, in whole percent points (not a number counts as 100 %). */
export function clampLevel(v: number | null | undefined): number {
  if (typeof v !== 'number' || !Number.isFinite(v)) {
    return 1;
  }
  return Math.round(Math.min(MAX_LEVEL, Math.max(0, v)) / LEVEL_STEP) * LEVEL_STEP;
}

/** The levels of a scene (all 100 % when it has none). */
export function separationOf(clip: Pick<Clip, 'separation'>): SeparationLevels {
  const s = clip.separation;
  return s ? { voices: clampLevel(s.voices), music: clampLevel(s.music), noise: clampLevel(s.noise) } : { ...SAME };
}

export function isIdentity(l: SeparationLevels | SoundSeparation | null | undefined): boolean {
  return !l || (near(l.voices, 1) && near(l.music, 1) && near(l.noise, 1));
}

function near(a: number | undefined, b: number): boolean {
  return Math.abs((a ?? 1) - b) < 0.0005;
}

/** The id of the quick setting that has exactly these levels, or null. */
export function presetOf(l: SeparationLevels): SeparationPresetId | null {
  return SEPARATION_PRESETS.find((p) => near(p.levels.voices, l.voices) && near(p.levels.music, l.music) && near(p.levels.noise, l.noise))?.id ?? null;
}

/** True when the scene has sound of its own that plays (a video with sound that is not frozen, ramped or sped up past 4x: the same cases where the engine drops it). */
export function canSeparate(clip: Pick<Clip, 'kind' | 'hasAudio' | 'volume' | 'video' | 'speed' | 'stabilize' | 'freeze'>): boolean {
  if (clip.kind !== 'video' || !clip.hasAudio || (clip.volume ?? 1) <= 0) {
    return false;
  }
  return !editOf(clip).freeze && !rampOf(clip) && speedOf(clip) <= 4;
}

/** Does the scene ask for processing: it can be separated and its levels are not 100 / 100 / 100. */
export function wantsSeparation(clip: Clip): boolean {
  return canSeparate(clip) && !isIdentity(clip.separation);
}

/** The seconds of the source the scene plays, rounded outwards to a tenth (same as `SoundStems.RequiredRange`). */
export function separationRange(clip: Pick<Clip, 'in' | 'duration' | 'video' | 'speed' | 'stabilize' | 'freeze'>): { start: number; end: number } {
  const start = Math.max(0, clip.in ?? 0);
  const end = (clip.in ?? 0) + clip.duration * speedOf(clip);
  return { start: Math.floor(start * 10 + 1e-9) / 10, end: Math.ceil(end * 10 - 1e-9) / 10 };
}

/** What the separation of a scene depends on: when this changes, the stems have to be looked for again; moving the sliders does not change it. */
export function separationKey(clip: Clip): string {
  const r = separationRange(clip);
  return `${clip.source}|${r.start}|${r.end}`;
}

/** The scene with these levels; 100 / 100 / 100 removes the field, so the scene is exactly as if it never had it. */
export function setSeparation(project: Project, clipId: string, levels: SeparationLevels): Project {
  const next = { voices: clampLevel(levels.voices), music: clampLevel(levels.music), noise: clampLevel(levels.noise) };
  return mapClip(project, clipId, (c) => {
    if (isIdentity(next)) {
      if (!('separation' in c)) {
        return c;
      }
      const { separation: _gone, ...rest } = c;
      return rest;
    }
    return { ...c, separation: next };
  });
}

/** Which of the three levels changed when the person moves one slider. */
export function withLevel(levels: SeparationLevels, part: SeparationPartId, value: number): SeparationLevels {
  return { ...levels, [part]: clampLevel(value) };
}

/**
 * Rough time the separation takes, in seconds of work per second of sound, for the hint under the section. Measured on the RTX 4060 laptop GPU (0.17 to 0.21) and on its
 * 20-thread CPU (1.2); the CPU figure for an ordinary 4 to 8 core processor is an estimate, not a measurement.
 */
export const GPU_SECONDS_PER_SECOND = 0.25;
export const CPU_SECONDS_PER_SECOND = 3;
