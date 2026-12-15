import { baseName } from './format';
import type { CallHandle } from './rpc';
import type { Progress } from './types';
import { runWorking } from './working';

/**
 * A call to the server that changes the film, under the notice that blocks the window while it lasts (nothing shows when it is quick): with the
 * progress the server tells and, with `cancel`, a way to stop it (it then rejects like any cancelled call).
 */
export function callWorking<T>(title: string, start: (onProgress: (p: Progress) => void) => CallHandle<T>, { cancel = false }: { cancel?: boolean } = {}): Promise<T> {
  return runWorking({ title }, (notice) => {
    const call = start((p) => {
      // «0 of 1» is a stage, not a measure
      if (p.total > 1) {
        notice.update({ done: p.done, total: p.total, detail: p.current ? baseName(p.current) : null });
      }
    });
    if (cancel) {
      notice.update({ onCancel: call.cancel });
    }
    return call.promise;
  });
}
