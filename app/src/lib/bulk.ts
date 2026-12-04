import { mapClip } from './edit';
import { FALLBACK_TRANSITION, getTransitionPrefs, pickWeighted, weightedPool, type TransitionPrefs } from './transitionPrefs';
import type { Clip, Film, KenBurns, Project, Style, Transition, TransitionInfo } from './types';

/** Ids of the selected scenes that have a transition after them (the last scene of the film has none). */
export function transitionIds(film: Film, ids: readonly string[]): string[] {
  const clips = film.tracks.visual;
  const chosen = new Set(ids);
  return clips.filter((c, i) => chosen.has(c.id) && i < clips.length - 1 && !!c.transition).map((c) => c.id);
}

function withTransitions(project: Project, ids: readonly string[], change: (t: Transition, clip: Clip) => Transition): Project {
  const film = project.films[0];
  if (!film) {
    return project;
  }
  const targets = transitionIds(film, ids);
  let next = project;
  for (const id of targets) {
    next = mapClip(next, id, (c) => (c.transition ? { ...c, transition: change(c.transition, c) } : c));
  }
  return next;
}

/** One transition (name, optionally more) for all the selected scenes; they get locked. */
export function setTransitions(project: Project, ids: readonly string[], change: Partial<Transition>): Project {
  return withTransitions(project, ids, (t) => ({ ...t, ...change, locked: true }));
}

/** Same duration for all of them (0 is a hard cut); they get locked. */
export function setTransitionSeconds(project: Project, ids: readonly string[], seconds: number): Project {
  return setTransitions(project, ids, { duration: Math.max(0, seconds) });
}

/** Back to the automatic duration: unlocks them. */
export function unlockTransitions(project: Project, ids: readonly string[]): Project {
  return withTransitions(project, ids, (t) => ({ ...t, locked: false }));
}

/** Hard cut for all of them. */
export function cutTransitions(project: Project, ids: readonly string[]): Project {
  return setTransitionSeconds(project, ids, 0);
}

const NO_PREFS: TransitionPrefs = { favourite: [], banned: [] };

/** Weighted pick by style that avoids the given names; banned transitions are never picked, favourites weigh more. */
export function pickTransition(list: TransitionInfo[], style: Style, avoid: ReadonlySet<string>, rng: () => number = Math.random, prefs: TransitionPrefs = getTransitionPrefs()): string | null {
  const name = pickWeighted(weightedPool(list, style, prefs, avoid), rng) ?? pickWeighted(weightedPool(list, style, prefs), rng);
  return name ?? (list.some((t) => t.name === FALLBACK_TRANSITION) && weightedPool(list, style, NO_PREFS).length > 0 ? FALLBACK_TRANSITION : null);
}

/** A different random transition for each selected one: never the same as itself or its neighbours, and locked. */
export function randomizeTransitions(project: Project, ids: readonly string[], list: TransitionInfo[], style: Style, rng: () => number = Math.random, prefs: TransitionPrefs = getTransitionPrefs()): Project {
  const film = project.films[0];
  if (!film) {
    return project;
  }
  let next = project;
  for (const id of transitionIds(film, ids)) {
    const clips = next.films[0]!.tracks.visual;
    const i = clips.findIndex((c) => c.id === id);
    const avoid = new Set<string>([clips[i]?.transition?.name, clips[i - 1]?.transition?.name, clips[i + 1]?.transition?.name].filter((n): n is string => !!n));
    const name = pickTransition(list, style, avoid, rng, prefs);
    if (name) {
      next = mapClip(next, id, (c) => (c.transition ? { ...c, transition: { ...c.transition, name, locked: true } } : c));
    }
  }
  return next;
}

/** How many transitions the selection has and how many different ones. */
export function transitionSummary(film: Film, ids: readonly string[]): { count: number; distinct: number; seconds: number | null; locked: boolean } {
  const chosen = new Set(transitionIds(film, ids));
  const ts = film.tracks.visual.filter((c) => chosen.has(c.id)).map((c) => c.transition!);
  const durations = new Set(ts.map((t) => t.duration));
  return { count: ts.length, distinct: new Set(ts.map((t) => t.name)).size, seconds: durations.size === 1 ? ts[0]!.duration : null, locked: ts.length > 0 && ts.every((t) => t.locked) };
}

/** Copies one transition (name, duration, parameters) to every transition of the film, locked. */
export function applyTransitionToAll(project: Project, source: Transition): Project {
  const film = project.films[0];
  if (!film) {
    return project;
  }
  return withTransitions(project, film.tracks.visual.map((c) => c.id), () => ({ ...source, params: source.params ? structuredClone(source.params) : undefined, locked: true }));
}

export type CameraChoice = 'auto' | 'off' | 'faces';

/**
 * Camera move for many photos at once. `auto` restores the first automatic move, `off` removes the move, `faces` uses
 * the given move per photo and falls back to the automatic one for photos without faces. Videos are left alone.
 */
export function setCameraBulk(project: Project, ids: readonly string[], choice: CameraChoice, auto: ReadonlyMap<string, KenBurns | null | undefined>, faces: ReadonlyMap<string, KenBurns | null> = new Map()): Project {
  const chosen = new Set(ids);
  let next = project;
  for (const c of project.films[0]?.tracks.visual ?? []) {
    if (!chosen.has(c.id) || c.kind !== 'photo') {
      continue;
    }
    const move = choice === 'off' ? null : choice === 'faces' ? (faces.get(c.id) ?? auto.get(c.id) ?? null) : (auto.get(c.id) ?? null);
    next = mapClip(next, c.id, (x) => ({ ...x, kenBurns: move, locked: true }));
  }
  return next;
}
