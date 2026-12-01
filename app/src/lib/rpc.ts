import type { RpcMethod } from '@shared/api';
import type { Progress } from './types';

let nextCall = 1;
const listeners = new Map<number, (p: Progress) => void>();
let subscribed = false;

function ensureSubscribed(): void {
  if (subscribed) {
    return;
  }
  subscribed = true;
  window.muninn.onEvent((event) => {
    if (event.method !== 'progress') {
      return;
    }
    const id = Number(event.params.requestId);
    listeners.get(id)?.(event.params as unknown as Progress);
  });
}

export interface CallHandle<T> {
  promise: Promise<T>;
  cancel: () => void;
}

/** Calls a server method. Progress notifications of this call go to `onProgress`; `cancel` stops it on the server. */
export function rpc<T>(method: RpcMethod, params: unknown, onProgress?: (p: Progress) => void): CallHandle<T> {
  ensureSubscribed();
  const id = nextCall++;
  if (onProgress) {
    listeners.set(id, onProgress);
  }
  const promise = window.muninn.call<T>(method, params, id).finally(() => {
    listeners.delete(id);
  });
  return { promise, cancel: () => window.muninn.cancel(id) };
}

export function isCancelled(error: unknown): boolean {
  return error instanceof Error && /Cancelled/i.test(error.message);
}

/** The message an Electron IPC error carries, without the "Error invoking remote method" wrapper. */
export function errorMessage(error: unknown): string {
  const text = error instanceof Error ? error.message : String(error);
  return text.replace(/^Error invoking remote method '[^']+': (Error: )?/, '');
}

/** URL the UI can load for a file of the app cache (served by the main process, nothing else is reachable). */
export function fileUrl(path: string): string {
  return 'muninn-file://local' + encodeURI(path).replace(/#/g, '%23').replace(/\?/g, '%3F');
}
