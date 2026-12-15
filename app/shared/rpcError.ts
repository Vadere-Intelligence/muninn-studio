/**
 * Server errors cross Electron's IPC as a plain message (custom fields of an Error are lost on the way), so the main process packs the whole JSON-RPC error
 * into the message behind a marker and the page unpacks it again (see `MuninnError` in app/src/lib/rpc.ts).
 */

/** `data` of a server error: the stable id of what went wrong and the technical detail (also in the server log). */
export interface RpcErrorData {
  /** Stable id: unreadable-file, missing-file, missing-files, no-media, cannot-write, disk-full, project-locked, cancelled, internal... */
  code?: string;
  /** Technical text (ffmpeg command, .NET exception) for «Ver detalles». */
  detail?: string;
  file?: string;
  files?: string[];
  /** Where the server writes the details of every failure. */
  logFile?: string;
}

export interface PackedRpcError {
  message: string;
  code: number;
  data?: RpcErrorData;
}

const MARKER = '\u0001muninn-rpc-error:';

/** JSON-RPC code of a cancelled request. */
export const CANCELLED_CODE = -32800;

export function packRpcError(error: PackedRpcError): string {
  return MARKER + JSON.stringify(error);
}

/** The packed error inside a message (anywhere in it: IPC adds its own prefix), or null. */
export function unpackRpcError(message: string): PackedRpcError | null {
  const at = message.indexOf(MARKER);
  if (at < 0) {
    return null;
  }
  try {
    const parsed = JSON.parse(message.slice(at + MARKER.length)) as PackedRpcError;
    return typeof parsed.message === 'string' && typeof parsed.code === 'number' ? parsed : null;
  } catch {
    return null;
  }
}

/** The answer of a cancelled call on its way from the main process to the preload (which turns it back into an error for the page). */
interface CancelledReply {
  muninnCancelled: string;
}

export function cancelledReply(packed: string): CancelledReply {
  return { muninnCancelled: packed };
}

/** Rejects a cancelled call as the page expects it (see `isCancelled` in app/src/lib/rpc.ts); any other answer goes through. */
export function throwIfCancelled<T>(reply: T): T {
  const packed = typeof reply === 'object' && reply !== null ? (reply as Partial<CancelledReply>).muninnCancelled : undefined;
  if (typeof packed === 'string') {
    throw new Error(packed);
  }
  return reply;
}
