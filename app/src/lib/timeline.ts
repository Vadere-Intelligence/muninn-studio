// Pure maths of the multitrack timeline (lot 6d): zoom, snapping, ripple, trimming, reordering and what is on screen. No React in here.
import { mapClip, removeClips, type TimedEdit, visibleSeconds } from './edit';
import type { Film, Project } from './types';

// ---- view: pixels per second and scroll ----

export const MIN_PPS = 1.5;
export const MAX_PPS = 480;

export interface View {
  /** Pixels per second. */
  pps: number;
  /** Pixels scrolled from the start of the film. */
  scroll: number;
}

export function clampPps(pps: number): number {
  return Math.min(MAX_PPS, Math.max(MIN_PPS, pps));
}

export function timeToX(t: number, view: View): number {
  return t * view.pps - view.scroll;
}

export function xToTime(x: number, view: View): number {
  return (x + view.scroll) / view.pps;
}

/** Scale that makes the whole film fit in `width` pixels. */
export function fitPps(duration: number, width: number): number {
  return clampPps(width / Math.max(1, duration));
}

/** Zooms by `factor` keeping the moment under `anchorX` (pixels from the left of the visible area) where it is. */
export function zoomAround(view: View, factor: number, anchorX: number): View {
  const pps = clampPps(view.pps * factor);
  const t = xToTime(anchorX, view);
  return { pps, scroll: Math.max(0, t * pps - anchorX) };
}

/** Scroll that keeps the playhead visible while playing (returns the same scroll when it already is). */
export function followScroll(scroll: number, width: number, playheadX: number): number {
  const margin = Math.min(120, width * 0.15);
  if (playheadX < scroll + margin) {
    return Math.max(0, playheadX - margin);
  }
  if (playheadX > scroll + width - margin) {
    return playheadX - width + margin * 2;
  }
  return scroll;
}

const STEPS = [0.04, 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600];

/** Spacing of the ruler: a labelled mark about every 90 px and four quiet ones between. */
export function rulerStep(pps: number): { major: number; minor: number } {
  const major = STEPS.find((s) => s * pps >= 90) ?? 3600;
  return { major, minor: major / 5 };
}

// ---- what is on screen ----

export interface Spanned {
  start: number;
  end: number;
}

/** Items (sorted by start) that touch [t0, t1]. Stops scanning as soon as the rest start later. */
export function inWindow<T extends Spanned>(items: readonly T[], t0: number, t1: number): T[] {
  const out: T[] = [];
  for (const it of items) {
    if (it.start > t1) {
      break;
    }
    if (it.end >= t0) {
      out.push(it);
    }
  }
  return out;
}

/** Index of the first span whose end is not before `t0` (sorted, non-overlapping spans: a 1-hour film skips to its window at once). */
export function firstVisible<T extends Spanned>(items: readonly T[], t0: number): number {
  let lo = 0;
  let hi = items.length;
  while (lo < hi) {
    const mid = (lo + hi) >> 1;
    if (items[mid]!.end < t0) {
      lo = mid + 1;
    } else {
      hi = mid;
    }
  }
  return lo;
}

/** Same as `inWindow` for sorted spans that only overlap their neighbours (scenes), but binary-searches where to begin. */
export function sceneWindow<T extends Spanned>(items: readonly T[], t0: number, t1: number): T[] {
  const out: T[] = [];
  for (let i = Math.max(0, firstVisible(items, t0) - 1); i < items.length; i++) {
    const it = items[i]!;
    if (it.start > t1) {
      break;
    }
    if (it.end >= t0) {
      out.push(it);
    }
  }
  return out;
}

/** Puts overlapping items on separate rows (greedy, first row that is free; the last row takes the overflow). */
export function packRows<T extends Spanned>(items: readonly T[], maxRows = 3): { item: T; row: number }[] {
  const ends: number[] = [];
  return [...items]
    .sort((a, b) => a.start - b.start)
    .map((item) => {
      let row = ends.findIndex((e) => e <= item.start + 1e-6);
      if (row < 0) {
        row = ends.length < maxRows ? ends.length : ends.indexOf(Math.min(...ends));
      }
      ends[row] = item.end;
      return { item, row };
    });
}

// ---- snapping ----

export type GuideKind = 'playhead' | 'cut' | 'edge' | 'beat';

export interface Guide {
  t: number;
  kind: GuideKind;
}

const PRIORITY: Record<GuideKind, number> = { playhead: 0, cut: 1, edge: 2, beat: 3 };

/** Moves `value` onto the nearest guide closer than `thresholdPx` (a closer kind wins ties). `null` guide = no snap. */
export function snap(value: number, guides: readonly Guide[], thresholdPx: number, pps: number): { value: number; guide: Guide | null } {
  const limit = thresholdPx / pps;
  let best: Guide | null = null;
  let bestD = limit;
  for (const g of guides) {
    const d = Math.abs(g.t - value);
    if (d < bestD - 1e-9 || (best && Math.abs(d - bestD) < 1e-9 && PRIORITY[g.kind] < PRIORITY[best.kind])) {
      best = g;
      bestD = d;
    }
  }
  return best ? { value: best.t, guide: best } : { value, guide: null };
}

/** Snaps a moving block by its start or its end, whichever lands on a guide; returns the (possibly shifted) start. */
export function snapBlock(start: number, length: number, guides: readonly Guide[], thresholdPx: number, pps: number): { start: number; guide: Guide | null } {
  const a = snap(start, guides, thresholdPx, pps);
  const b = snap(start + length, guides, thresholdPx, pps);
  if (a.guide && (!b.guide || Math.abs(a.value - start) <= Math.abs(b.value - (start + length)))) {
    return { start: a.value, guide: a.guide };
  }
  if (b.guide) {
    return { start: b.value - length, guide: b.guide };
  }
  return { start, guide: null };
}

/** Beat lines (one per beat) of the songs that fall in [t0, t1]: songs follow each other overlapping by the crossfade. Needs the song `bpm`. */
export function beatTimes(songs: readonly { duration: number; bpm?: number }[], crossfade: number, t0: number, t1: number): number[] {
  const out: number[] = [];
  let at = 0;
  for (const s of songs) {
    const end = at + s.duration;
    if (s.bpm && s.bpm > 0 && end >= t0 && at <= t1) {
      const beat = 60 / s.bpm;
      const first = Math.max(0, Math.ceil((t0 - at) / beat));
      for (let k = first; at + k * beat <= Math.min(end, t1); k++) {
        out.push(at + k * beat);
      }
    }
    at = end - crossfade;
  }
  return out;
}

// ---- songs ----

/** A song on the music lane: where it sounds (`start`..`end`, film seconds) and the part of the lane it is drawn on (`shownStart`..`shownEnd`). */
export interface SongSpan {
  index: number;
  start: number;
  end: number;
  shownStart: number;
  shownEnd: number;
  /** Seconds it fades in from the song before (0 for the first) and out into the next (0 for the last). */
  fadeIn: number;
  fadeOut: number;
}

/**
 * The songs one after the other, each overlapping the next by the crossfade (as the mix plays them). Like scenes with their transition, each one is drawn
 * up to the middle of the crossfade, so the blocks sit side by side and the fade is marked on the seam instead of two blocks covering each other.
 */
export function songLayout(songs: readonly { duration: number }[], crossfade: number): SongSpan[] {
  const fade = (k: number): number => {
    const a = songs[k];
    const b = songs[k + 1];
    return a && b && crossfade > 0 ? Math.max(0, Math.min(crossfade, a.duration, b.duration)) : 0;
  };
  const out: SongSpan[] = [];
  let at = 0;
  songs.forEach((s, i) => {
    const fadeIn = i > 0 ? fade(i - 1) : 0;
    const fadeOut = fade(i);
    const start = at;
    const end = at + Math.max(0, s.duration);
    out.push({ index: i, start, end, shownStart: start + fadeIn / 2, shownEnd: Math.max(start + fadeIn / 2, end - fadeOut / 2), fadeIn, fadeOut });
    at = end - fadeOut;
  });
  return out;
}

/** The songs with the one at `from` moved to `to` (an index of the result); the same array when nothing moves. */
export function moveSong<T>(songs: readonly T[], from: number, to: number): T[] {
  if (from < 0 || from >= songs.length || to < 0 || to >= songs.length || from === to) {
    return songs as T[];
  }
  const next = songs.slice();
  const [song] = next.splice(from, 1);
  next.splice(to, 0, song as T);
  return next;
}

// ---- trims ----

export const MIN_PHOTO = 0.5;

/** A photo (or any scene without a source length) cannot be shorter than half a second. */
export function clampPhotoLength(length: number): number {
  return Math.max(MIN_PHOTO, round1(length));
}

/**
 * Trim of a video. `in`/`visible` in seconds, `total` = source length, `speed` the playing speed. Dragging the end only changes `visible`; dragging the
 * start moves `in` (by delta * speed) and shortens the picture by the same delta. Never leaves the source and never goes under half a second.
 */
export function clampVideoTrim(edge: 'start' | 'end', delta: number, current: { in: number; visible: number }, total: number, speed = 1): { in: number; visible: number } {
  const s = speed > 0 ? speed : 1;
  if (edge === 'end') {
    const max = Math.max(MIN_PHOTO, (total - current.in) / s);
    return { in: current.in, visible: round1(Math.min(max, Math.max(MIN_PHOTO, current.visible + delta))) };
  }
  const minDelta = -current.in / s;
  const maxDelta = current.visible - MIN_PHOTO;
  const d = Math.min(maxDelta, Math.max(minDelta, delta));
  return { in: Math.max(0, round3(current.in + d * s)), visible: round1(current.visible - d) };
}

function round1(n: number): number {
  return Math.round(n * 10) / 10;
}

function round3(n: number): number {
  return Math.round(n * 1000) / 1000;
}

// ---- reordering scenes ----

/** New order after moving the `moving` scenes (kept in their order) so that they sit before the scene `before` (null = at the end). */
export function moveBlock(order: readonly string[], moving: readonly string[], before: string | null): string[] {
  const set = new Set(moving);
  const picked = order.filter((id) => set.has(id));
  const rest = order.filter((id) => !set.has(id));
  const at = before === null ? rest.length : rest.indexOf(before);
  const index = at < 0 ? rest.length : at;
  return [...rest.slice(0, index), ...picked, ...rest.slice(index)];
}

/** Which scene the moved group goes before, given the pointer time: the first scene (not in the group) whose middle is after it. */
export function insertionBefore(spans: readonly { id: string; start: number; end: number }[], moving: readonly string[], t: number): string | null {
  const set = new Set(moving);
  for (const s of spans) {
    if (!set.has(s.id) && (s.start + s.end) / 2 > t) {
      return s.id;
    }
  }
  return null;
}

// ---- ripple ----

type Timed = { anchor: string; start: number };

function shiftAnchored<T extends Timed>(item: T, from: number, to: number, delta: number): T {
  if (item.anchor !== 'time') {
    return item;
  }
  if (item.start >= to) {
    return { ...item, start: Math.max(0, round3(item.start + delta)) };
  }
  if (item.start >= from && delta < 0) {
    return { ...item, start: round3(from) };
  }
  return item;
}

function rippleFilm(film: Film, from: number, to: number, delta: number): Film {
  return {
    ...film,
    textItems: film.textItems?.map((t) => shiftAnchored(t, from, to, delta)),
    overlays: film.overlays?.map((o) => shiftAnchored(o, from, to, delta)),
    tracks: {
      ...film.tracks,
      audio: film.tracks.audio.map((track) => {
        if (!track.clips || track.clips.length === 0) {
          return track;
        }
        return { ...track, clips: track.clips.map((c) => (c.start >= to ? { ...c, start: Math.max(0, round3(c.start + delta)) } : c.start >= from && delta < 0 ? { ...c, start: round3(from) } : c)) };
      }),
    },
  };
}

/**
 * Keeps what hangs on absolute time in step with a change of the scenes: `end` is where the change happened (seconds from the start of the film) and
 * `delta` how much the film grew (positive) or shrank (negative) there. Texts and overlays anchored to a scene follow it by themselves; those on
 * absolute time, and the voice and sound pieces, after `end` move by `delta`; those inside a removed stretch go to its start.
 * Not in a film whose songs were changed: there the engine keeps every item on its scene, and has to find it where it was.
 */
export function ripple(project: Project, end: number, delta: number): Project {
  const film = project.films[0];
  if (!film || film.timedTo?.arranged || Math.abs(delta) < 1e-6) {
    return project;
  }
  const from = delta < 0 ? end + delta : end;
  return { ...project, films: [rippleFilm(film, from, end, delta), ...project.films.slice(1)] };
}

/** A scene on the film: where the next one takes over (the middle of its transition) and the seconds it is seen. */
export interface ShownScene {
  end: number;
  seconds: number;
}

/** What scenes take on the film, the last one first; `ends` says when the picture of each one ends (the plan of the preview). */
export function shownScenes(film: Film, ids: readonly string[], ends: ReadonlyMap<string, number>): ShownScene[] {
  return ids
    .map((id) => {
      const end = ends.get(id);
      const i = film.tracks.visual.findIndex((x) => x.id === id);
      return end !== undefined && i >= 0 ? { end: end - (film.tracks.visual[i]?.transition?.duration ?? 0) / 2, seconds: visibleSeconds(film, i) } : null;
    })
    .filter((x): x is ShownScene => !!x)
    .sort((a, b) => b.end - a.end);
}

/** Takes scenes out of the film. What is after `gone` on the timeline moves up with the rest (none: it stays where it is). */
export function removeScenes(project: Project, ids: string[], gone: readonly ShownScene[]): Project {
  const next = removeClips(project, ids);
  return next === project ? next : gone.reduce((acc, s) => ripple(acc, s.end, -s.seconds), next);
}

/** A scene that is seen for `visible` seconds, from the second `from` of its video. `rippled`: where it ended and by how much it grows, for what is after it to move too. */
export function trimScene(project: Project, clipId: string, visible: number, from?: number, rippled?: { end: number; change: number }): TimedEdit {
  const edited = mapClip(project, clipId, (c) => ({ ...c, durationLocked: true, ...(from !== undefined ? { in: from } : {}) }));
  return { project: rippled ? ripple(edited, rippled.end, rippled.change) : edited, durations: { [clipId]: visible } };
}

// ---- keys of time-based items for multi-selection ----

export type ItemKind = 'text' | 'overlay' | 'audio';

export function itemKey(kind: ItemKind, id: string): string {
  return `${kind}:${id}`;
}

export function parseKey(key: string): { kind: ItemKind; id: string } {
  const at = key.indexOf(':');
  return { kind: key.slice(0, at) as ItemKind, id: key.slice(at + 1) };
}

/** The next (dir 1) or previous (dir -1) cut around a time, or null. `cuts` sorted ascending. */
export function neighbourCut(cuts: readonly number[], t: number, dir: 1 | -1): number | null {
  if (dir === 1) {
    return cuts.find((c) => c > t + 0.02) ?? null;
  }
  for (let i = cuts.length - 1; i >= 0; i--) {
    if (cuts[i]! < t - 0.02) {
      return cuts[i]!;
    }
  }
  return null;
}
