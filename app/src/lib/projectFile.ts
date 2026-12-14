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

/** The undo history as it is saved: the nearest steps only, so the file stays small. */
export function savedHistory(history: History<Project>, steps = SAVED_HISTORY_STEPS): SavedHistory {
  return { version: 1, past: steps > 0 ? history.past.slice(-steps) : [], future: history.future.slice(0, steps) };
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

/** Name of a saved copy: «Viaje» gives «Viaje (copia)», in the language of the app. */
export function copyName(name: string, suffix: string): string {
  return `${name.trim() || 'Muninn'} (${suffix})`;
}
