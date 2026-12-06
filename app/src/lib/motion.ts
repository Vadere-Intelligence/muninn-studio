import { withTrack } from './audio';
import { mapClip } from './edit';
import type { Clip, Film, MotionMode, MotionSpec, Project } from './types';

export const MOTION_MODES: MotionMode[] = ['still', 'motion', 'motion-still'];

/** Longest part of the clip that plays, in seconds (`MotionScenes.MaxClipSeconds`). */
export const MAX_CLIP_SECONDS = 3;
/** Shortest key moment that lets `motion-still` end the clip on the still frame (`MotionScenes.MinClipSeconds`). */
export const MIN_CLIP_SECONDS = 1;
/** Seconds the scene holds on the still after the clip, at the very least (`MotionScenes.MinStillSeconds`). */
export const MIN_STILL_SECONDS = 0.8;

/** A photo that carries a clip: it can be shown as anything other than a still. */
export function isMotionPhoto(clip: Clip): boolean {
  return clip.kind === 'photo' && !!clip.motion;
}

function normalise(mode: string | null | undefined): MotionMode {
  return mode === 'motion' || mode === 'motion-still' ? mode : 'still';
}

/** Why a photo cannot play its clip: the edit that only lives on the still frame (mirror of `MotionScenes.StillReason`). */
export type MotionStillReason = 'faceBlur' | 'erase' | 'spots' | 'portrait' | 'backgroundBlur' | 'aiMask';

function unit(value: number | null | undefined, fallback: number): number {
  return Math.min(1, Math.max(0, value ?? fallback));
}

/**
 * What keeps a photo with a clip a still, or null. Hidden faces, removed objects, healed spots and retouched portraits are made on the still frame and the
 * blur of the background and the AI selections are rasters of it; the clip is the raw video and cannot carry them, and a hidden face must never show.
 */
export function motionStillReason(clip: Clip): MotionStillReason | null {
  if (!isMotionPhoto(clip)) {
    return null;
  }
  const look = clip.look;
  if (clip.faceBlur?.enabled) {
    return 'faceBlur';
  }
  if (look?.erase?.some((o) => o.enabled !== false && o.maskWidth > 0 && o.maskHeight > 0 && o.mask.length > 0)) {
    return 'erase';
  }
  if (look?.spots?.some((o) => o.enabled !== false && o.points.length > 0 && o.radius > 0 && (o.kind === 'heal' || (o.kind === 'clone' && !!o.source)))) {
    return 'spots';
  }
  const portrait = look?.portrait;
  if (portrait?.enabled === true) {
    const master = unit(portrait.amount, 0.6);
    if (master * (unit(portrait.skin, 1) + unit(portrait.eyes, 1) + unit(portrait.teeth, 1)) > 0.001) {
      return 'portrait';
    }
  }
  if (look?.backgroundBlur?.enabled === true) {
    return 'backgroundBlur';
  }
  if (look?.masks?.some((m) => m.enabled !== false && !!m.raster)) {
    return 'aiMask';
  }
  return null;
}

/** What the scene really does: its own choice, else the film's, else a still. Always a still for a photo without a clip or with edits the clip cannot carry. */
export function motionModeOf(film: Film, clip: Clip): MotionMode {
  if (!isMotionPhoto(clip) || motionStillReason(clip) !== null) {
    return 'still';
  }
  return normalise(clip.motion?.mode ?? film.motionPhotos);
}

/** The scene plays its clip. */
export function playsMotion(film: Film, clip: Clip): boolean {
  return motionModeOf(film, clip) !== 'still';
}

/** The film has at least one motion photo. */
export function hasMotionPhotos(film: Film): boolean {
  return film.tracks.visual.some(isMotionPhoto);
}

function round2(value: number): number {
  return Math.round(value * 100) / 100;
}

/** Seconds of the clip that play in a mode (mirror of `MotionScenes.WindowFor`; 0 for a still). */
export function clipSeconds(spec: MotionSpec, mode: MotionMode): number {
  if (mode === 'still') {
    return 0;
  }
  const total = Math.max(0, spec.seconds);
  const key = spec.keyTime;
  const keyKnown = key >= 0 && key <= total + 0.001;
  if (mode === 'motion-still' && keyKnown && key >= MIN_CLIP_SECONDS) {
    return round2(Math.min(key, MAX_CLIP_SECONDS));
  }
  return round2(Math.min(total, MAX_CLIP_SECONDS));
}

/** The shortest the scene can be on screen: the clip in `motion`, the clip and a short hold in `motion-still`, nothing for a still. */
export function minVisibleSeconds(film: Film, clip: Clip): number {
  const mode = motionModeOf(film, clip);
  if (mode === 'still' || !clip.motion) {
    return 0;
  }
  const seconds = clipSeconds(clip.motion, mode);
  return mode === 'motion' ? seconds : seconds + MIN_STILL_SECONDS;
}

function mapMotion(project: Project, ids: string[], change: (motion: MotionSpec) => MotionSpec): Project {
  return ids.reduce((acc, id) => mapClip(acc, id, (c) => (isMotionPhoto(c) && c.motion ? { ...c, motion: change(c.motion) } : c)), project);
}

/** Sets the mode of the scenes; null hands the choice back to the film. Photos without a clip are left alone. */
export function setMotionMode(project: Project, clipIds: string[], mode: MotionMode | null): Project {
  return mapMotion(project, clipIds, (m) => ({ ...m, mode }));
}

/** Sets the mode of the whole film (the scenes without a choice of their own follow it). `still` is stored as null. */
export function setFilmMotionMode(project: Project, mode: MotionMode | null): Project {
  const film = project.films[0];
  if (!film) {
    return project;
  }
  const next = mode === 'still' ? null : mode;
  return { ...project, films: [{ ...film, motionPhotos: next }, ...project.films.slice(1)] };
}

/** The film gets its «original» track when it has none (`{ id: 'original', kind: 'original', volume: 1 }`, as the server's editor adds it). */
function withOriginalTrack(project: Project): Project {
  const film = project.films[0];
  if (!film || film.tracks.audio.some((a) => a.kind === 'original')) {
    return project;
  }
  return withTrack(project, 'original', (track) => track);
}

/** Keeps the sound of the clip (or not) and sets its level. Switching the sound on gives the film its «original» track when it has none. */
export function setMotionSound(project: Project, clipIds: string[], change: { sound?: boolean; volume?: number }): Project {
  const next = mapMotion(project, clipIds, (m) => ({
    ...m,
    ...(change.sound !== undefined ? { sound: change.sound } : {}),
    ...(change.volume !== undefined ? { volume: Math.min(1, Math.max(0, change.volume)) } : {}),
  }));
  return change.sound ? withOriginalTrack(next) : next;
}

/** Turns the stabiliser of the clip on or off. */
export function setMotionStabilize(project: Project, clipIds: string[], on: boolean): Project {
  return mapMotion(project, clipIds, (m) => ({ ...m, stabilize: on }));
}
