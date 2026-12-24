import { PAIR_SUFFIX } from 'muninn-renderer';
import { rpc } from './rpc';
import type { Clip, Film, PairSpec, Progress, Project } from './types';

export { PAIR_SUFFIX };

/** A photo is portrait for pairing when it is at most this wide for its height (the same limit as `PortraitPairs.MaxAspect` in the engine). */
export const PAIR_MAX_ASPECT = 0.85;

/** The id of the right photo of a diptych when it is edited or looked up as a scene of its own. */
export const companionId = (hostId: string): string => hostId + PAIR_SUFFIX;

export const isCompanionId = (id: string): boolean => id.endsWith(PAIR_SUFFIX);

export const hostIdOf = (id: string): string => (isCompanionId(id) ? id.slice(0, -PAIR_SUFFIX.length) : id);

/** The right photo of a diptych as a photo scene of its own, so the editors of a single photo (framing, look) work on it unchanged. Null for a scene without a companion. */
export function companionClip(host: Clip): Clip | null {
  const pair = host.pair;
  if (!pair) {
    return null;
  }
  return {
    id: companionId(host.id),
    kind: 'photo',
    source: pair.source,
    sourceWidth: pair.sourceWidth,
    sourceHeight: pair.sourceHeight,
    duration: host.duration,
    fit: pair.fit,
    kenBurns: pair.kenBurns ?? null,
    look: pair.look ?? null,
    retouches: pair.retouches ?? null,
    faceBlur: pair.faceBlur ?? null,
    reframe: pair.reframe ?? null,
    place: pair.place ?? null,
    takenAt: pair.takenAt ?? null,
    why: pair.why ?? [],
  };
}

/** The scene with the picture fields of a companion-as-clip written back into its pair record. */
export function withCompanion(host: Clip, edited: Clip): Clip {
  if (!host.pair) {
    return host;
  }
  const pair: PairSpec = {
    ...host.pair,
    source: edited.source,
    sourceWidth: edited.sourceWidth,
    sourceHeight: edited.sourceHeight,
    kenBurns: edited.kenBurns ?? null,
    look: edited.look ?? null,
    retouches: edited.retouches ?? null,
    fit: edited.fit,
    faceBlur: edited.faceBlur ?? null,
    reframe: edited.reframe ?? null,
  };
  return { ...host, pair };
}

/** Every scene of the film, with the right photo of each diptych right after it as a scene of its own (what the look editors list). */
export function sceneClips(film: Film): Clip[] {
  return film.tracks.visual.flatMap((c) => {
    const second = companionClip(c);
    return second ? [c, second] : [c];
  });
}

/** Whether the canvas of the project can show diptychs at all (landscape only: 16:9, 21:9, 4:3). */
export const canvasAllowsPairs = (project: Project): boolean => project.output.width >= project.output.height * 1.25;

/** Whether the scene and the one after it can be joined: two photos of portrait shape on a landscape canvas (the engine checks again). */
export function canJoinNext(project: Project, index: number): boolean {
  if (!canvasAllowsPairs(project)) {
    return false;
  }
  const clips = project.films[0]?.tracks.visual ?? [];
  const a = clips[index];
  const b = clips[index + 1];
  const portrait = (c: Clip): boolean =>
    c.kind === 'photo' && !c.pair && !(c.motion?.mode ?? '').startsWith('motion') && c.panorama !== 'pan' && c.panorama !== 'sweep' && c.sourceHeight > 0 && c.sourceWidth / c.sourceHeight <= PAIR_MAX_ASPECT;
  return !!a && !!b && portrait(a) && portrait(b);
}

export const pairsOn = (film: Film | undefined): boolean => film?.pairPortraits === true;

/** Photos taken further apart than this are two different moments (the same limit as `PortraitPairs.MaxGap` in the engine). */
export const PAIR_MAX_GAP_MINUTES = 15;

/** Width over height of what a photo shows after its own quarter turn and crop (as `PortraitPairs.EffectiveAspect`). */
function shownAspect(c: Clip): number {
  const turns = ((((c.look?.rotate ?? 0) / 90) % 4) + 4) % 4;
  const w = turns % 2 === 1 ? c.sourceHeight : c.sourceWidth;
  const h = turns % 2 === 1 ? c.sourceWidth : c.sourceHeight;
  const crop = c.look?.crop;
  const cw = crop && crop.w > 0.01 ? crop.w : 1;
  const ch = crop && crop.h > 0.01 ? crop.h : 1;
  return (cw * w) / Math.max(1e-6, ch * h);
}

/**
 * Consecutive single portrait photos taken less than `PAIR_MAX_GAP_MINUTES` apart: the part of the engine's rule that can be checked here. When «Juntar fotos verticales»
 * pairs none although there are some, it is because they do not show the same thing (the engine compares what the photos show), which the app then says.
 */
export function closePortraitNeighbours(film: Film | undefined): number {
  const clips = film?.tracks.visual ?? [];
  const portrait = (c: Clip): boolean => c.kind === 'photo' && !c.pair && c.sourceHeight > 0 && shownAspect(c) <= PAIR_MAX_ASPECT;
  let count = 0;
  for (let i = 0; i + 1 < clips.length; i++) {
    const a = clips[i]!;
    const b = clips[i + 1]!;
    if (!portrait(a) || !portrait(b)) {
      continue;
    }
    const ta = a.takenAt ? Date.parse(a.takenAt) : NaN;
    const tb = b.takenAt ? Date.parse(b.takenAt) : NaN;
    // both times unknown counts as close (nothing tells them apart), as in the engine
    if ((Number.isNaN(ta) && Number.isNaN(tb)) || Math.abs(ta - tb) <= PAIR_MAX_GAP_MINUTES * 60000) {
      count++;
    }
  }
  return count;
}

type PairReply = { project: Project };

/** «Juntar fotos verticales» on or off for the whole film: pairs the scenes that belong together, or splits every pair. Returns the new project (the caller adopts it). */
export async function applyPairs(project: Project, enabled: boolean, onProgress?: (p: Progress) => void): Promise<Project> {
  return (await rpc<PairReply>('pair.apply', { project, enabled }, onProgress).promise).project;
}

export async function joinWithNext(project: Project, clipId: string): Promise<Project> {
  return (await rpc<PairReply>('pair.join', { project, clipId }).promise).project;
}

export async function splitPair(project: Project, clipId: string): Promise<Project> {
  return (await rpc<PairReply>('pair.split', { project, clipId }).promise).project;
}

export async function swapPair(project: Project, clipId: string): Promise<Project> {
  return (await rpc<PairReply>('pair.swap', { project, clipId }).promise).project;
}
