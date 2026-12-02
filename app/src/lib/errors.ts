import { toast } from 'sonner';
import { errorMessage } from './rpc';

const GENERIC = 'Algo ha fallado. Prueba de nuevo y, si sigue igual, cierra Muninn y vuelve a abrirla.';

/** The server's own text for people: its catalogue writes it in Spanish, so a Spanish message is shown as it is. */
function looksSpanish(text: string): boolean {
  return /[áéíóúñ¿¡«»]/i.test(text) || /^(No |Falta|Faltan|Hacen|Elige|Escribe|Este |Esta |Esa |Ese |El |La |Ya |Hay )/.test(text);
}

interface CatalogueError {
  errorCode?: string;
  data?: { detail?: string; file?: string; files?: string[]; logFile?: string; message?: string };
}

function asCatalogue(e: unknown): CatalogueError {
  return typeof e === 'object' && e !== null ? (e as CatalogueError) : {};
}

/** Cancelling is not a failure: show it quietly. */
export function isCancelledError(e: unknown): boolean {
  return asCatalogue(e).errorCode === 'cancelled' || /Cancelled/i.test(errorMessage(e));
}

/** The log file the server wrote for this error, when there is one. */
export function errorLogFile(e: unknown): string | null {
  return asCatalogue(e).data?.logFile ?? null;
}

/** Opens the log of an error (it is shown in the file manager). */
export function openErrorLog(path: string): void {
  const api = window.muninn as unknown as { openPath?: (p: string) => void };
  if (api.openPath) {
    api.openPath(path);
  } else {
    window.muninn.showInFolder(path);
  }
}

/** A message that comes with the error as data (`error.data.message`), when the server sends one. */
function dataMessage(e: unknown): string {
  const data = typeof e === 'object' && e !== null && 'data' in e ? (e as { data?: unknown }).data : null;
  const m = typeof data === 'object' && data !== null && 'message' in data ? (data as { message?: unknown }).message : null;
  return typeof m === 'string' ? m.trim() : '';
}

/**
 * The text a person reads for an error: the server's Spanish message when it has one, otherwise a generic sentence.
 * Raw English or program output never goes in the main message (see `errorDetails`).
 */
export function friendlyError(e: unknown): string {
  if (isCancelledError(e)) {
    return 'Cancelado.';
  }
  const catalogue = asCatalogue(e);
  if (catalogue.errorCode && e instanceof Error && e.message.trim() !== '') {
    return e.message.trim();
  }
  const fromData = dataMessage(e);
  if (fromData !== '' && looksSpanish(fromData)) {
    return fromData;
  }
  const raw = errorMessage(e).trim();
  if (raw !== '' && looksSpanish(raw) && raw.length <= 220 && !/\n/.test(raw)) {
    return raw;
  }
  return GENERIC;
}

/** The original text, for the folded «Ver detalles». Empty when it says nothing more than the main message. */
export function errorDetails(e: unknown): string {
  const data = asCatalogue(e).data;
  const files = [data?.file, ...(data?.files ?? [])].filter((f): f is string => !!f);
  const extra = [data?.detail, ...files].filter(Boolean).join('\n');
  if (extra !== '') {
    return extra;
  }
  const raw = errorMessage(e).trim();
  return raw === friendlyError(e) ? '' : raw;
}

/** An error toast with a plain message and, when there is more to know, a «Ver detalles» button that shows the original text. */
export function toastError(title: string, e: unknown, options: { id?: string | number } = {}): void {
  if (isCancelledError(e)) {
    toast('Cancelado');
    return;
  }
  const details = errorDetails(e);
  const log = errorLogFile(e);
  toast.error(title, {
    id: options.id,
    description: friendlyError(e),
    action: details
      ? {
          label: 'Ver detalles',
          onClick: () =>
            toast.error('Detalles', {
              description: details,
              duration: 30000,
              className: 'break-words select-text',
              descriptionClassName: 'max-h-40 overflow-y-auto whitespace-pre-wrap break-words font-mono text-xs',
              action: log ? { label: 'Abrir el registro', onClick: () => openErrorLog(log) } : undefined,
            }),
        }
      : undefined,
  });
}
