import { useEffect, useState } from 'react';
import { rpc } from '@/lib/rpc';
import type { Style, TransitionInfo } from '@/lib/types';

/**
 * Favourite and banned transitions (global, all projects), kept in this computer's browser storage and sent to the server,
 * which uses them for every automatic pick. Each list holds transition names and/or family names («3D», «Cortinillas»).
 */
export interface TransitionPrefs {
  favourite: string[];
  banned: string[];
}

export const FAVOURITE_BOOST = 4;
export const FALLBACK_TRANSITION = 'fade';
const KEY = 'muninn.transitionPrefs';
const listeners = new Set<() => void>();
let cache: TransitionPrefs | null = null;

const NONE: TransitionPrefs = { favourite: [], banned: [] };

function clean(raw: unknown): TransitionPrefs {
  const r = (raw ?? {}) as Partial<TransitionPrefs>;
  const list = (v: unknown): string[] => (Array.isArray(v) ? [...new Set(v.filter((x): x is string => typeof x === 'string'))] : []);
  const banned = list(r.banned);
  return { favourite: list(r.favourite).filter((x) => !banned.includes(x)), banned };
}

export function getTransitionPrefs(): TransitionPrefs {
  if (!cache) {
    try {
      cache = clean(JSON.parse(localStorage.getItem(KEY) ?? 'null'));
    } catch {
      cache = NONE;
    }
  }
  return cache;
}

function send(prefs: TransitionPrefs): void {
  try {
    rpc('transition.setPrefs', prefs).promise.catch(() => undefined);
  } catch {
    // no server yet (tests, first start): it is sent again on the next start
  }
}

export function setTransitionPrefs(next: TransitionPrefs): void {
  cache = clean(next);
  try {
    localStorage.setItem(KEY, JSON.stringify(cache));
  } catch {
    // private mode: the choice lasts until the window closes
  }
  send(cache);
  listeners.forEach((l) => l());
}

/** Sends the stored preferences to the server (at start-up, and again when the server restarts after a crash). */
export function syncTransitionPrefs(): void {
  const prefs = getTransitionPrefs();
  if (prefs.favourite.length > 0 || prefs.banned.length > 0) {
    send(prefs);
  }
}

export type PrefState = 'favourite' | 'banned' | 'none';

/** State of a transition name or a family: a ban on the family covers its transitions. */
export function prefState(prefs: TransitionPrefs, name: string, family?: string): PrefState {
  if (prefs.banned.includes(name) || (family && prefs.banned.includes(family))) {
    return 'banned';
  }
  return prefs.favourite.includes(name) || (family && prefs.favourite.includes(family)) ? 'favourite' : 'none';
}

/** Marks (or clears, when it already is) a name or family as favourite or banned. A name is in one list at most. */
export function togglePref(prefs: TransitionPrefs, key: string, kind: 'favourite' | 'banned'): TransitionPrefs {
  const other = kind === 'favourite' ? 'banned' : 'favourite';
  const has = prefs[kind].includes(key);
  return { ...prefs, [kind]: has ? prefs[kind].filter((k) => k !== key) : [...prefs[kind], key], [other]: prefs[other].filter((k) => k !== key) } as TransitionPrefs;
}

export function useTransitionPrefs(): [TransitionPrefs, (p: TransitionPrefs) => void] {
  const [prefs, setPrefs] = useState(getTransitionPrefs);
  useEffect(() => {
    const update = (): void => setPrefs(getTransitionPrefs());
    listeners.add(update);
    return () => {
      listeners.delete(update);
    };
  }, []);
  return [prefs, setTransitionPrefs];
}

/** Candidates for an automatic pick, each with its weight: banned ones out, favourites boosted. */
export function weightedPool(list: TransitionInfo[], style: Style, prefs: TransitionPrefs, avoid: ReadonlySet<string> = new Set()): { name: string; weight: number }[] {
  const pool: { name: string; weight: number }[] = [];
  for (const t of list) {
    const w = t.weights[style];
    if (t.banned || w <= 0 || avoid.has(t.name)) {
      continue;
    }
    const state = prefState(prefs, t.name, t.family);
    if (state !== 'banned') {
      pool.push({ name: t.name, weight: state === 'favourite' ? w * FAVOURITE_BOOST : w });
    }
  }
  return pool;
}

export function pickWeighted(pool: { name: string; weight: number }[], rng: () => number): string | null {
  if (pool.length === 0) {
    return null;
  }
  let r = rng() * pool.reduce((s, x) => s + x.weight, 0);
  for (const x of pool) {
    r -= x.weight;
    if (r <= 0) {
      return x.name;
    }
  }
  return pool[pool.length - 1]?.name ?? null;
}
