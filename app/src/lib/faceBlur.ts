import { sourceRate } from './clipSpeed';
import { t } from './i18n';
import type { Clip, FaceBlurScope, FaceBlurSpec, FaceBlurStyle, FaceKey, FaceTrackData, Project } from './types';

export const DEFAULT_FACE_BLUR: FaceBlurSpec = { enabled: true, style: 'blur', strength: 0.8, margin: 0.3, scope: 'all', people: [], removed: [], manual: [], analysis: null };

export const STYLE_LABELS: Record<FaceBlurStyle, string> = {
  get blur() {
    return t('tools.faceBlur.styleBlur');
  },
  get pixelate() {
    return t('tools.faceBlur.stylePixelate');
  },
  get block() {
    return t('tools.faceBlur.styleBlock');
  },
};

export const SCOPE_LABELS: Record<FaceBlurScope, string> = {
  get all() {
    return t('tools.faceBlur.scopeAll');
  },
  get only() {
    return t('tools.faceBlur.scopeOnly');
  },
  get except() {
    return t('tools.faceBlur.scopeExcept');
  },
};

/** The spec a scene has, or the defaults for a scene that has none yet. */
export function specOf(clip: Pick<Clip, 'faceBlur'>): FaceBlurSpec {
  return { ...DEFAULT_FACE_BLUR, ...(clip.faceBlur ?? {}) };
}

/** Does the scene hide faces right now? */
export function hidesFaces(clip: Pick<Clip, 'faceBlur'>): boolean {
  return !!clip.faceBlur && clip.faceBlur.enabled;
}

/** Does the track get hidden with these choices? (same rule as `FaceMaskBaker.SelectedTracks`) */
export function isHidden(spec: FaceBlurSpec, track: FaceTrackData): boolean {
  if (spec.removed.includes(track.id)) {
    return false;
  }
  if (track.manual) {
    return true;
  }
  const listed = spec.people.includes(track.personId);
  return spec.scope === 'only' ? listed : spec.scope === 'except' ? !listed : true;
}

/** Every track the scene knows: those the finder found and the ones added by hand. */
export function allTracks(spec: FaceBlurSpec): FaceTrackData[] {
  return [...(spec.analysis?.tracks ?? []), ...spec.manual];
}

/** The face of a track at a source second (linear between keys); null outside its first and last key (a little slack at both ends). */
export function faceAt(track: FaceTrackData, t: number, slack = 0.1): FaceKey | null {
  const keys = track.keys;
  if (keys.length === 0) {
    return null;
  }
  const first = keys[0] as FaceKey;
  const last = keys[keys.length - 1] as FaceKey;
  if (t < first.t - slack || t > last.t + slack) {
    return null;
  }
  if (t <= first.t) {
    return first;
  }
  if (t >= last.t) {
    return last;
  }
  let lo = 0;
  let hi = keys.length - 1;
  while (hi - lo > 1) {
    const mid = (lo + hi) >> 1;
    if ((keys[mid] as FaceKey).t <= t) {
      lo = mid;
    } else {
      hi = mid;
    }
  }
  const a = keys[lo] as FaceKey;
  const b = keys[hi] as FaceKey;
  const k = b.t - a.t <= 1e-9 ? 0 : (t - a.t) / (b.t - a.t);
  return { t, x: a.x + (b.x - a.x) * k, y: a.y + (b.y - a.y) * k, w: a.w + (b.w - a.w) * k, h: a.h + (b.h - a.h) * k, held: a.held && b.held };
}

export interface ShownFace {
  track: FaceTrackData;
  face: FaceKey;
  hidden: boolean;
}

/** The faces the scene knows at a source second, each with whether it is hidden: what the correction dialog draws. */
export function facesAtSecond(spec: FaceBlurSpec, t: number): ShownFace[] {
  const found: ShownFace[] = [];
  for (const track of allTracks(spec)) {
    const face = faceAt(track, t);
    if (face) {
      found.push({ track, face, hidden: isHidden(spec, track) });
    }
  }
  return found;
}

/** Index of the face that holds the point (x, y), the smallest first so a face inside a group can still be picked; -1 for none. */
export function pickFace(shown: readonly ShownFace[], x: number, y: number): number {
  let best = -1;
  let area = Infinity;
  shown.forEach((s, i) => {
    const inside = Math.abs(x - s.face.x) <= s.face.w / 2 && Math.abs(y - s.face.y) <= s.face.h / 2;
    if (inside && s.face.w * s.face.h < area) {
      best = i;
      area = s.face.w * s.face.h;
    }
  });
  return best;
}

/** Toggles a track in the removed list (a false alarm the user took out, or put back). */
export function toggleRemoved(spec: FaceBlurSpec, trackId: string): FaceBlurSpec {
  const removed = spec.removed.includes(trackId) ? spec.removed.filter((id) => id !== trackId) : [...spec.removed, trackId];
  return { ...spec, removed };
}

/** Toggles a person in the list of the scope («solo estas» / «todas menos estas»). */
export function togglePerson(spec: FaceBlurSpec, personId: string): FaceBlurSpec {
  const people = spec.people.includes(personId) ? spec.people.filter((id) => id !== personId) : [...spec.people, personId];
  return { ...spec, people };
}

/** Without a face the person added by hand. */
export function withoutManual(spec: FaceBlurSpec, trackId: string): FaceBlurSpec {
  return { ...spec, manual: spec.manual.filter((t) => t.id !== trackId), removed: spec.removed.filter((id) => id !== trackId) };
}

/** Changing the scope keeps the list but starts it with everybody when it was empty, so «solo estas» does not begin by hiding nobody. */
export function withScope(spec: FaceBlurSpec, scope: FaceBlurScope): FaceBlurSpec {
  if (scope === spec.scope) {
    return spec;
  }
  const everybody = (spec.analysis?.persons ?? []).map((p) => p.id);
  return { ...spec, scope, people: scope === 'all' ? spec.people : spec.people.length > 0 ? spec.people : scope === 'only' ? everybody : [] };
}

/** How many faces end up hidden at some moment of the scene. */
export function hiddenCount(spec: FaceBlurSpec): number {
  return allTracks(spec).filter((t) => isHidden(spec, t)).length;
}

/** Does what was found cover what the scene shows? (a scene trimmed longer than it was searched needs a new search) */
export function needsSearch(clip: Clip, visibleSourceSeconds: number): boolean {
  const spec = clip.faceBlur;
  if (!spec || !spec.enabled) {
    return false;
  }
  if (!spec.analysis) {
    return true;
  }
  if (clip.kind !== 'video') {
    return false;
  }
  const from = clip.in ?? 0;
  return from < spec.analysis.from - 0.05 || from + visibleSourceSeconds > spec.analysis.from + spec.analysis.seconds + 0.05;
}

/** Source seconds a scene shows for `visible` seconds on the film. */
export function sourceSecondsOf(clip: Clip, visible: number): number {
  return clip.kind === 'video' ? Math.max(0.4, visible * sourceRate(clip)) : 0;
}

/** The project with the scene's face blur replaced. */
export function setFaceBlur(project: Project, clipId: string, spec: FaceBlurSpec | null): Project {
  return {
    ...project,
    films: project.films.map((film, i) => (i === 0 ? { ...film, tracks: { ...film.tracks, visual: film.tracks.visual.map((c) => (c.id === clipId ? { ...c, faceBlur: spec } : c)) } } : film)),
  };
}
