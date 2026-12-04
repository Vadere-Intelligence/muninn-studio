import type { RpcMethod } from '@shared/api';
import { CANCELLED_CODE, unpackRpcError, type RpcErrorData } from '@shared/rpcError';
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
  const promise = window.muninn
    .call<T>(method, params, id)
    .catch((e: unknown) => {
      throw toMuninnError(e);
    })
    .finally(() => {
      listeners.delete(id);
    });
  return { promise, cancel: () => window.muninn.cancel(id) };
}

/**
 * An error of the server as the UI sees it: `message` is the sentence for people (Spanish, from the server's catalogue), `code` the JSON-RPC code
 * (-32800 = cancelled) and `data` the stable id of what went wrong (`data.code`) with the technical detail for «Ver detalles».
 */
export class MuninnError extends Error {
  constructor(
    message: string,
    readonly code: number,
    readonly data?: RpcErrorData,
  ) {
    super(message);
    this.name = 'MuninnError';
  }

  /** Stable id of the error (unreadable-file, missing-files, project-locked...), when the server sent one. */
  get errorCode(): string | undefined {
    return this.data?.code;
  }
}

/** The MuninnError packed in an IPC error by the main process; any other error is returned as it is. */
export function toMuninnError(e: unknown): unknown {
  if (e instanceof MuninnError) {
    return e;
  }
  const packed = e instanceof Error ? unpackRpcError(e.message) : typeof e === 'string' ? unpackRpcError(e) : null;
  return packed ? new MuninnError(packed.message, packed.code, packed.data) : e;
}

/** A request the person (or a newer request) cancelled: told by its JSON-RPC code, never by the words of the message. */
export function isCancelled(error: unknown): boolean {
  const e = toMuninnError(error);
  return e instanceof MuninnError && e.code === CANCELLED_CODE;
}

/** The message of an error for people: the server's sentence, without the "Error invoking remote method" wrapper of Electron. */
export function errorMessage(error: unknown): string {
  const e = toMuninnError(error);
  if (e instanceof MuninnError) {
    return e.message;
  }
  const text = e instanceof Error ? e.message : String(e);
  return text.replace(/^Error invoking remote method '[^']+': (Error: )?/, '');
}

/** URL the UI can load for a file of the app cache (served by the main process, nothing else is reachable). */
export function fileUrl(path: string): string {
  // Windows paths: backslashes become slashes and the drive letter gets its leading slash (/C:/Users/...).
  const posix = path.replace(/\\/g, '/');
  return 'muninn-file://local' + encodeURI(posix.startsWith('/') ? posix : '/' + posix).replace(/#/g, '%23').replace(/\?/g, '%3F');
}
