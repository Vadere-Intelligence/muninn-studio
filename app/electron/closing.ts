// What the main process asks before the window closes. Free of Electron imports so the unit tests can load it.
import type { CloseReply } from '../shared/api';
import { tm } from './language';

/** What to ask before closing, or null when the window may close: the UI's answer, or a page that is alive but did not answer in time. */
export function closeQuestion(reply: CloseReply | 'crashed' | 'late'): { message: string; detail: string } | null {
  if (reply === 'crashed') {
    // nothing left that could be saved
    return null;
  }
  if (reply === 'late') {
    // still saving (or busy): never close silently over it
    return { message: tm('main.close.stillSaving'), detail: tm('main.close.stillSavingDetail') };
  }
  if (reply.busy) {
    return { message: tm('main.close.busy', { task: reply.busy }), detail: '' };
  }
  if (reply.unsaved) {
    return { message: tm('main.close.unsaved'), detail: tm('main.close.unsavedDetail') };
  }
  return null;
}

/** Without a sign of life from the page for this long, closing asks (a page that hangs). */
export const FLUSH_IDLE_MS = 10_000;
/** However alive the page is, closing asks after this long (a save that never ends). */
export const FLUSH_MAX_MS = 180_000;

/**
 * How much longer the window waits for the page to finish saving before it asks: the page says every couple of seconds that it is still at it (the
 * last full save writes again every object removed from a video, hundreds of MB each, which on a slow disk takes more than ten seconds: R3-7), so
 * the wait is counted from its last sign of life, up to a limit. 0 or less: ask now.
 */
export function flushWaitLeft(now: number, startedAt: number, lastAlive: number, idleMs = FLUSH_IDLE_MS, maxMs = FLUSH_MAX_MS): number {
  return Math.min(lastAlive + idleMs, startedAt + maxMs) - now;
}
