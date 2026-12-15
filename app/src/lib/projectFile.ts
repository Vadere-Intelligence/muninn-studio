import { startHistory, type History } from './edit';
import type { Project } from './types';

/** Extension of the project file: one zip with the project, its undo history and everything slow to make again (`ProjectPackage` in Muninn.Core). */
export const PROJECT_EXTENSION = '.muninn';

/** Undo and redo steps kept in the project file, each way (the editor keeps 100 while it is open). ⚠️ A confirmar por Pedro. */
export const SAVED_HISTORY_STEPS = 50;

/** How often the undo history goes to disk with an automatic save (it always goes when the film is closed). */
export const HISTORY_SAVE_EVERY_MS = 60_000;

/** The `.muninn` project file (and not an old `.muninn.json`). */
export function isPackagePath(path: string | null | undefined): boolean {
  return !!path && path.toLowerCase().endsWith(PROJECT_EXTENSION);
}

/** A file Muninn opens as a film: a `.muninn` project or an old `.muninn.json` (any `.json`, as before). */
export function isProjectFile(path: string): boolean {
  const lower = path.toLowerCase();
  return lower.endsWith(PROJECT_EXTENSION) || lower.endsWith('.json');
}

/** What `history.json` holds: the steps before and after the present, newest last and nearest first. */
export interface SavedHistory {
  version: 1;
  past: Project[];
  future: Project[];
}

/**
 * Most bytes of JSON the saved history may take. Each step is a whole project: in a film of hundreds of scenes with masks, 50 + 50 steps are tens of
 * MB written with every save of the history and read on opening; past this, the farthest steps are left out.
 */
export const SAVED_HISTORY_BYTES = 16 * 1024 * 1024;

/** The undo history as it is saved: the nearest steps only (by count and by size), so the file stays small. */
export function savedHistory(history: History<Project>, steps = SAVED_HISTORY_STEPS, maxBytes = SAVED_HISTORY_BYTES): SavedHistory {
  const past = steps > 0 ? history.past.slice(-steps) : [];
  const future = history.future.slice(0, steps);
  // nearest first, one undo and one redo step in turn, until the budget is spent (the length of the JSON text is close enough to its bytes)
  let budget = maxBytes;
  let keptPast = 0;
  let keptFuture = 0;
  let pastOpen = true;
  let futureOpen = true;
  const fits = (step: Project): boolean => {
    const size = JSON.stringify(step).length;
    if (size > budget) {
      return false;
    }
    budget -= size;
    return true;
  };
  for (let i = 0; (pastOpen && i < past.length) || (futureOpen && i < future.length); i++) {
    if (pastOpen && i < past.length) {
      pastOpen = fits(past[past.length - 1 - i]!);
      keptPast += pastOpen ? 1 : 0;
    }
    if (futureOpen && i < future.length) {
      futureOpen = fits(future[i]!);
      keptFuture += futureOpen ? 1 : 0;
    }
  }
  return { version: 1, past: keptPast > 0 ? past.slice(-keptPast) : [], future: future.slice(0, keptFuture) };
}

function looksLikeProject(value: unknown): value is Project {
  return !!value && typeof value === 'object' && Array.isArray((value as { films?: unknown }).films);
}

/**
 * The editor's history when a film opens: the saved steps around the project as it was opened. A history that cannot be read (damaged, from a
 * newer Muninn) opens the film without undo steps; a step that is not a project is left out.
 */
export function restoredHistory(present: Project, saved: unknown): History<Project> {
  if (!saved || typeof saved !== 'object' || (saved as { version?: unknown }).version !== 1) {
    return startHistory(present);
  }
  const { past, future } = saved as { past?: unknown; future?: unknown };
  const steps = (list: unknown): Project[] => (Array.isArray(list) ? list.filter(looksLikeProject) : []);
  return { past: steps(past).slice(-SAVED_HISTORY_STEPS), present, future: steps(future).slice(0, SAVED_HISTORY_STEPS) };
}

/** Whether this save carries the undo history: always when closing, otherwise once a minute (each save of the zip writes it again). */
export function historyDue(path: string | null, lastSentAt: number | null, now: number, force: boolean): boolean {
  if (!isPackagePath(path)) {
    return false;
  }
  return force || lastSentAt === null || now - lastSentAt >= HISTORY_SAVE_EVERY_MS;
}

/**
 * Whether closing the film (or Ctrl+S) must write the whole `.muninn` although the project itself is on disk: the undo history has not gone yet, or
 * an automatic save left objects removed from videos out of the file (`resultsLeftOut` of `project.save`; they wait in the cache, which is trimmed).
 */
export function fullSaveDue(path: string | null, dirty: boolean, historyStale: boolean, resultsLeftOut: boolean): boolean {
  return isPackagePath(path) && !dirty && (historyStale || resultsLeftOut);
}

/** How far a copy «con las fotos y vídeos» has gone, 0..1, for `Progress` (which takes a fraction, not a percent: R2-5). */
export function copyFraction(done: number, total: number): number {
  return total > 0 ? Math.min(1, Math.max(0, done / total)) : 0;
}

/** Name of a saved copy: «Viaje» gives «Viaje (copia)», in the language of the app. */
export function copyName(name: string, suffix: string): string {
  return `${name.trim() || 'Muninn'} (${suffix})`;
}
