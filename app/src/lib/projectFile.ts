import { startHistory, type History } from './edit';
import type { TKey } from '@/locales';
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

interface Box<T> {
  current: T;
}

/** What a save of the editor's session reads and updates (its refs). */
export interface SaveRefs {
  /** Where the film is saved; null until its first save. */
  path: Box<string | null>;
  /** The file the film was opened from or last written to: when `path` is another one («Guardar en otro sitio»), what is only inside it goes along. */
  savedTo: Box<string | null>;
  history: Box<History<Project>>;
  historySentAt: Box<number | null>;
  historyStale: Box<boolean>;
  /** The last automatic save left objects removed from videos in the cache (R2-6). */
  resultsLeftOut: Box<boolean>;
  dirty: Box<boolean>;
}

/** How a save reaches the server and the window. */
export interface SaveIo {
  save(params: Record<string, unknown>): Promise<unknown>;
  defaultPath(name: string): Promise<string>;
  pathChosen(path: string): void;
}

/**
 * One save of the session (the body of `persist`): to the film's file (a new film gets one), with the undo history when it is due, and as an
 * automatic save unless `full` (closing, Ctrl+S): then the objects removed from videos go into the file too. Returns where it was written.
 */
export async function writeProject(io: SaveIo, refs: SaveRefs, project: Project, full: boolean, now: number, defaultName: string): Promise<string> {
  let target = refs.path.current;
  if (!target) {
    target = await io.defaultPath(project.name || defaultName);
    refs.path.current = target;
    io.pathChosen(target);
  }
  // A `.muninn` keeps the undo history too: on closing, and with an automatic save once a minute (the whole zip is written each time).
  const sendHistory = historyDue(target, refs.historySentAt.current, now, full) && (full || refs.historyStale.current || refs.historySentAt.current === null);
  const history = sendHistory ? refs.history.current : null;
  const params: Record<string, unknown> = { path: target, project, autosave: !full };
  if (history) {
    params.history = savedHistory(history);
  }
  // saved somewhere else than before: the server takes from the old file what is only inside it (R3-4)
  const from = refs.savedTo.current;
  if (from && from !== target) {
    params.source = from;
  }
  const reply = (await io.save(params)) as { resultsLeftOut?: boolean } | null;
  refs.savedTo.current = target;
  refs.resultsLeftOut.current = reply?.resultsLeftOut === true;
  if (project === refs.history.current.present) {
    refs.dirty.current = false;
  }
  if (history) {
    refs.historySentAt.current = now;
    if (history === refs.history.current) {
      refs.historyStale.current = false;
    }
  }
  return target;
}

/**
 * Before the window closes (or the editor is left): the whole `.muninn` is written when the history or the objects removed from videos are not in it
 * yet, then the present until it is on disk. False when a save failed.
 */
export async function flushProject(refs: SaveRefs, saveFull: () => Promise<void>, failed: (e: unknown) => void): Promise<boolean> {
  if (fullSaveDue(refs.path.current, refs.dirty.current, refs.historyStale.current, refs.resultsLeftOut.current)) {
    try {
      await saveFull();
    } catch (e) {
      failed(e);
      return false;
    }
  }
  // The present can change while it is written (the server's fitted copy of the same edit replaces it): then the newer one is written too.
  for (let attempt = 0; attempt < 3 && refs.dirty.current; attempt++) {
    try {
      await saveFull();
    } catch (e) {
      failed(e);
      return false;
    }
  }
  return !refs.dirty.current;
}

/** What `project.open` says about a `.muninn` for as long as the film is open (R3-5). */
export interface PackageState {
  /** Photos and videos that could not be taken out of the file (no room, a read-only folder): they show as missing and stay inside it. */
  keptInside: number;
  /** The file had the photos and videos inside (a copy for another computer): it is saved without them from now on. */
  includedMedia: boolean;
  /** Where the photos and videos were taken out to. */
  mediaFolders: string[];
}

/**
 * Whether the notice after opening must wait for «Entendido» instead of going away by itself: the file stops carrying the photos the person asked to
 * have inside, or some of them are only inside it (R3-5).
 */
export function noticeMustStay(state: PackageState | null | undefined): boolean {
  return !!state && (state.keptInside > 0 || state.includedMedia);
}

/** Keys (and count) of the lines «Fichero del proyecto» shows about the photos and videos of the file. */
export function packageLines(state: PackageState | null | undefined): Array<{ key: TKey; count?: number }> {
  const lines: Array<{ key: TKey; count?: number }> = [];
  if (state?.keptInside) {
    lines.push({ key: 'editor.projectFile.keptInside', count: state.keptInside });
  }
  if (state?.includedMedia) {
    lines.push({ key: 'editor.projectFile.mediaNotInside' });
  }
  return lines;
}
