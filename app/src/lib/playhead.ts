import { useSyncExternalStore } from 'react';

// Where the film is, outside React state. It moves about 25 times a second while the film plays: only the small parts that draw it listen, so the
// editor (with hundreds of scenes) is not drawn again for each step of the clock.

export interface ClockStore {
  get: () => number;
  set: (t: number) => void;
  subscribe: (fn: () => void) => () => void;
}

export function createClock(): ClockStore {
  let value = 0;
  const listeners = new Set<() => void>();
  return {
    get: () => value,
    set: (t) => {
      if (t !== value) {
        value = t;
        listeners.forEach((l) => l());
      }
    },
    subscribe: (fn) => {
      listeners.add(fn);
      return () => listeners.delete(fn);
    },
  };
}

/** The playhead, in film seconds: the component is drawn again with every step of the clock. Keep it small. */
export function useClock(clock: ClockStore): number {
  return useSyncExternalStore(clock.subscribe, clock.get);
}

/** Something that depends on the playhead (the scene under it, its chapter): drawn again only when the answer changes. `pick` must give the same value or object for the same answer. */
export function useClockValue<T>(clock: ClockStore, pick: (time: number) => T): T {
  return useSyncExternalStore(clock.subscribe, () => pick(clock.get()));
}

/** The scene under the playhead: the last one that has started. */
export function sceneAt(clips: readonly { id: string; startFrame: number }[], fps: number, time: number): string | null {
  let id: string | null = clips[0]?.id ?? null;
  for (const c of clips) {
    if (c.startFrame / fps <= time + 0.001) {
      id = c.id;
    }
  }
  return id;
}

/** The title of the chapter under the playhead. */
export function chapterAt(chapters: readonly { title: string; time: number }[], time: number): string | null {
  let found: string | null = null;
  for (const c of chapters) {
    if (c.time <= time + 0.05) {
      found = c.title;
    }
  }
  return found;
}
