import type { CallHandle } from './rpc';
import type { Session } from './session';
import type { Project } from './types';
import { runWorking, type WorkingHandle, type WorkingInfo } from './working';

/** Waits for a call of the server; meanwhile the notice offers to cancel it. */
export async function cancellable<T>(notice: WorkingHandle, call: CallHandle<T>): Promise<T> {
  notice.update({ onCancel: call.cancel });
  try {
    return await call.promise;
  } finally {
    notice.update({ onCancel: null });
  }
}

/**
 * An operation of the server that gives back the film changed (light and colour of every photo, another format...): the notice covers the window
 * while it works and goes on, without a blink, while the preview gets the change. Errors are the caller's.
 */
export function changeProject(session: Session, info: WorkingInfo, run: (base: Project, notice: WorkingHandle) => Promise<Project>): Promise<Project> {
  return runWorking(info, async (notice) => {
    const base = session.current();
    const next = await run(base, notice);
    session.adopt(next, base);
    return next;
  });
}
