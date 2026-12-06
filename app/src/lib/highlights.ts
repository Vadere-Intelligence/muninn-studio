// «Mejores momentos»: the best seconds of a long video. The engine measures the video and picks the ranges (`video.highlights`); this file asks for them,
// turns a choice into an ordinary trim (`in`, `duration`, `durationLocked`, the same fields a hand trim writes) or into several scenes of one source, and
// decides which videos are trimmed on their own when they are added.
import { toast } from 'sonner';
import { nextSceneId } from './edit';
import { mediaInfo } from './hooks';
import { f, t } from './i18n';
import { baseName } from './format';
import { errorMessage, rpc } from './rpc';
import type { Session } from './session';
import type { Clip, Film, HighlightSettings, Project } from './types';
import { sourceRate } from './clipSpeed';
import { isFrozen } from './video';

/** A video shorter than this is never trimmed on its own (the same number the engine's `HighlightSettings.MinSourceSeconds` has). */
export const AUTO_MIN_SOURCE_SECONDS = 30;
export const MIN_TARGET_SECONDS = 3;
export const MAX_TARGET_SECONDS = 20;
export const DEFAULT_TARGET_SECONDS = 6;

export interface HighlightRange {
  start: number;
  end: number;
  score: number;
  /** Codes of what made it good: `faces`, `motion`, `sound`, `picture`, `look`. */
  reasons: string[];
}

export interface HighlightReply {
  duration: number;
  /** Score of every second of the video, 0 to 1. */
  scores: number[];
  segments: HighlightRange[];
  bestFrame: number;
  cached: boolean;
  signals: { look: boolean; faces: boolean; sound: boolean; voice: boolean };
}

export function highlightSettings(film: Film | undefined): Required<HighlightSettings> {
  const h = film?.highlights;
  return {
    auto: h?.auto ?? true,
    seconds: Math.min(MAX_TARGET_SECONDS, Math.max(MIN_TARGET_SECONDS, h?.seconds ?? DEFAULT_TARGET_SECONDS)),
    pieces: Math.min(3, Math.max(1, Math.round(h?.pieces ?? 1))),
  };
}

export function setHighlightSettings(project: Project, change: Partial<HighlightSettings>): Project {
  const film = project.films[0];
  if (!film) {
    return project;
  }
  return { ...project, films: [{ ...film, highlights: { ...highlightSettings(film), ...change } }, ...project.films.slice(1)] };
}

/** Asks the engine for the best moments of a video. The measures are cached by the file's hash: only the first call for a file takes a while. */
export function findHighlights(path: string, seconds: number, pieces: number, signal?: { cancelled: boolean }): Promise<HighlightReply> {
  const call = rpc<HighlightReply>('video.highlights', { path, seconds, pieces });
  return call.promise.then((reply) => {
    if (signal?.cancelled) {
      throw new Error('cancelled');
    }
    return reply;
  });
}

/** The scores as 0 to 1 heat values, stretched over what this video has (a flat video still shows where its best part is), at most `columns` of them. */
export function heatOf(scores: readonly number[], columns = 160): number[] {
  if (scores.length === 0) {
    return [];
  }
  const lo = Math.min(...scores);
  const hi = Math.max(...scores);
  const spread = Math.max(0.08, hi - lo);
  const heat = scores.map((s) => Math.min(1, Math.max(0, (s - lo) / spread)));
  if (heat.length <= columns) {
    return heat;
  }
  return Array.from({ length: columns }, (_, i) => {
    const from = Math.floor((i * heat.length) / columns);
    const to = Math.max(from + 1, Math.floor(((i + 1) * heat.length) / columns));
    return Math.max(...heat.slice(from, to));
  });
}

/** A video that is not trimmed yet and was never touched by hand: it starts at the beginning of the file and its length is not fixed. */
export function isUntouched(clip: Clip): boolean {
  return clip.kind === 'video' && (clip.in ?? 0) === 0 && !clip.durationLocked && !isFrozen(clip);
}

/** Scene ids a trim to these ranges would use: the clip's own for the first piece, new ones for the rest. */
export interface TrimResult {
  project: Project;
  ids: string[];
  /** Visible seconds of every piece for `project.update`. */
  durations: Record<string, number>;
}

/**
 * Cuts a video scene down to the ranges (seconds of the source). One range is a plain trim of the scene; several are separate scenes of the same source,
 * in order, joined by cuts (the last one keeps the scene's own transition). Pieces are fixed in length so a later «Ajustar a la música» leaves them alone.
 */
export function trimToRanges(project: Project, clipId: string, ranges: readonly { start: number; end: number }[]): TrimResult | null {
  const film = project.films[0];
  const index = film?.tracks.visual.findIndex((c) => c.id === clipId) ?? -1;
  const clip = film?.tracks.visual[index];
  if (!film || !clip || clip.kind !== 'video' || ranges.length === 0) {
    return null;
  }
  const rate = sourceRate(clip) || 1;
  const used = new Set(film.tracks.visual.map((c) => c.id));
  const pieces: Clip[] = [];
  const durations: Record<string, number> = {};
  ranges.forEach((r, i) => {
    const seconds = Math.max(0.5, Math.round((r.end - r.start) * 100) / 100);
    const id = i === 0 ? clip.id : nextSceneId(used);
    used.add(id);
    const last = i === ranges.length - 1;
    const piece: Clip = {
      ...clip,
      id,
      in: Math.round(r.start * 100) / 100,
      duration: Math.round((seconds / rate) * 100) / 100,
      durationLocked: true,
      // a piece that is not the last one goes straight to the next with a cut
      transition: last ? clip.transition : { name: clip.transition?.name ?? 'fade', duration: 0, locked: true },
    };
    pieces.push(piece);
    durations[id] = Math.round((seconds / rate) * 100) / 100;
  });
  const visual = [...film.tracks.visual.slice(0, index), ...pieces, ...film.tracks.visual.slice(index + 1)];
  return {
    project: { ...project, films: [{ ...film, tracks: { ...film.tracks, visual } }, ...project.films.slice(1)] },
    ids: pieces.map((p) => p.id),
    durations,
  };
}

/** Ids of the videos that came in with an add: in `after`, not in `before`. */
export function addedVideos(before: Project, after: Project): Clip[] {
  const known = new Set((before.films[0]?.tracks.visual ?? []).map((c) => c.id));
  return (after.films[0]?.tracks.visual ?? []).filter((c) => c.kind === 'video' && !known.has(c.id));
}

/**
 * After media were added: the long videos among them are trimmed to their best moments (once, in a single edit) when the project asks for it, and a short
 * notice with «Deshacer» says so. A scene the person has changed while the search ran is left alone, and so is a video that is not long enough to need it.
 */
export async function autoTrimAdded(session: Session, before: Project, after: Project): Promise<void> {
  const settings = highlightSettings(after.films[0]);
  if (!settings.auto) {
    return;
  }
  const candidates = addedVideos(before, after).filter(isUntouched);
  if (candidates.length === 0) {
    return;
  }
  const long: { clip: Clip; duration: number }[] = [];
  for (const clip of candidates) {
    try {
      const info = await mediaInfo(clip.source);
      if (info.duration > AUTO_MIN_SOURCE_SECONDS) {
        long.push({ clip, duration: info.duration });
      }
    } catch {
      // a video that cannot be read keeps the length it was added with
    }
  }
  if (long.length === 0) {
    return;
  }
  const toastId = toast.loading(long.length === 1 ? t('highlights.auto.working', { name: baseName(long[0]!.clip.source) }) : t('highlights.auto.workingMany', { count: long.length }));
  const found: { id: string; ranges: HighlightRange[] }[] = [];
  for (const { clip } of long) {
    try {
      const reply = await findHighlights(clip.source, settings.seconds, settings.pieces);
      if (reply.segments.length > 0) {
        found.push({ id: clip.id, ranges: reply.segments });
      }
    } catch (e) {
      toast.error(t('highlights.auto.failed', { name: baseName(clip.source) }), { id: toastId, description: errorMessage(e) });
      return;
    }
  }
  // Applied to what is on screen now: a video the person trimmed, split or removed meanwhile is skipped.
  const applyAll = (p: Project): { project: Project; applied: number; durations: Record<string, number> } => {
    let next = p;
    let applied = 0;
    const durations: Record<string, number> = {};
    for (const { id, ranges } of found) {
      const now = next.films[0]?.tracks.visual.find((c) => c.id === id);
      if (!now || !isUntouched(now)) {
        continue;
      }
      const done = trimToRanges(next, id, ranges);
      if (done) {
        next = done.project;
        Object.assign(durations, done.durations);
        applied++;
      }
    }
    return { project: next, applied, durations };
  };
  const plan = applyAll(session.current());
  const applied = plan.applied;
  if (applied === 0) {
    toast.dismiss(toastId);
    return;
  }
  session.edit((p) => applyAll(p).project, { kind: 'update', options: { durations: plan.durations } });
  const undo = session.undoAction();
  const single = found.length === 1 ? found[0]! : null;
  toast(single ? t('highlights.auto.done', { name: baseName(long.find((l) => l.clip.id === single.id)!.clip.source), seconds: f.number(single.ranges.reduce((a, r) => a + r.end - r.start, 0), 1) }) : t('highlights.auto.doneMany', { count: applied }), {
    id: toastId,
    description: t('highlights.auto.hint'),
    duration: 12000,
    action: { label: t('common.undo'), onClick: undo },
  });
}
