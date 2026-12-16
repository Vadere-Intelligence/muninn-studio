import type { History } from './edit';

/**
 * A project (or any part of it) with the files that were found again pointing at their new place: every text that is exactly one of the old paths.
 * What has none of them comes back as it is, the same object.
 */
export function relocatePaths<T>(value: T, found: Readonly<Record<string, string>>): T {
  if (typeof value === 'string') {
    return (Object.hasOwn(found, value) ? found[value] : value) as T;
  }
  if (Array.isArray(value)) {
    const next = value.map((v) => relocatePaths(v, found));
    return (next.some((v, i) => v !== value[i]) ? next : value) as T;
  }
  if (value && typeof value === 'object') {
    let next: Record<string, unknown> | null = null;
    for (const [key, v] of Object.entries(value)) {
      const moved = relocatePaths(v, found);
      if (moved !== v) {
        next ??= { ...(value as Record<string, unknown>) };
        next[key] = moved;
      }
    }
    return (next ?? value) as T;
  }
  return value;
}

/** Every step of the history with the files in their new place: undoing an edit made before must not lose them again. */
export function relocateHistory<T>(history: History<T>, found: Readonly<Record<string, string>>): History<T> {
  return {
    past: history.past.map((p) => relocatePaths(p, found)),
    present: relocatePaths(history.present, found),
    future: history.future.map((p) => relocatePaths(p, found)),
  };
}
