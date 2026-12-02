// Long work in progress that closing the window (or leaving the editor) would throw away: an export, a disc, a burn.
const jobs = new Map<string, string>();

/** Marks (label) or clears (null) a piece of long work. */
export function markBusy(key: string, label: string | null): void {
  if (label) {
    jobs.set(key, label);
  } else {
    jobs.delete(key);
  }
}

/** What is running, in plain words; null when nothing is. */
export function busyLabel(): string | null {
  return jobs.values().next().value ?? null;
}
