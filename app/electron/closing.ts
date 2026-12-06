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
