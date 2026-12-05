import { toast } from 'sonner';
import { t } from './i18n';
import { errorMessage, toMuninnError } from './rpc';

/** The app's own sentence for an error with nothing readable in it (translated when shown, the language can change at run time). */
const genericMessage = (): string => t('errors.generic');

/** Older server text that has no `localized` flag: its catalogue wrote it in Spanish, so a Spanish message is shown as it is. */
function looksSpanish(text: string): boolean {
  return /[áéíóúñ¿¡«»]/i.test(text) || /^(No |Falta|Faltan|Hacen|Elige|Escribe|Este |Esta |Esa |Ese |El |La |Ya |Hay )/.test(text);
}

interface CatalogueError {
  errorCode?: string;
  data?: { detail?: string; file?: string; files?: string[]; logFile?: string; message?: string; localized?: boolean };
}

function asCatalogue(e: unknown): CatalogueError {
  const unpacked = toMuninnError(e);
  return typeof unpacked === 'object' && unpacked !== null ? (unpacked as CatalogueError) : {};
}

/** Codes whose message may still be the English text of an older handler: shown only when it reads as Spanish. */
const UNTRANSLATED_CODES = new Set(['invalid-params', 'failed']);

/** The stable id of a server error (missing-files, project-locked...), or '' for anything else. */
export function errorCode(e: unknown): string {
  return asCatalogue(e).errorCode ?? '';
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

/** True when the server wrote the message from its own catalogue, already in the active language (`data.localized`). */
function isLocalized(e: unknown): boolean {
  return asCatalogue(e).data?.localized === true;
}

/**
 * The text a person reads for an error: the server's message when it comes from its catalogue (already in the active language), otherwise a generic sentence.
 * Raw English or program output never goes in the main message (see `errorDetails`).
 */
export function friendlyError(e: unknown): string {
  if (isCancelledError(e)) {
    return t('errors.cancelled');
  }
  const catalogue = asCatalogue(e);
  const unpacked = toMuninnError(e);
  if (isLocalized(e) && unpacked instanceof Error && unpacked.message.trim() !== '') {
    return unpacked.message.trim();
  }
  if (catalogue.errorCode && unpacked instanceof Error && unpacked.message.trim() !== '' && (!UNTRANSLATED_CODES.has(catalogue.errorCode) || looksSpanish(unpacked.message))) {
    return unpacked.message.trim();
  }
  const fromData = dataMessage(e);
  if (fromData !== '' && looksSpanish(fromData)) {
    return fromData;
  }
  const raw = errorMessage(e).trim();
  if (raw !== '' && looksSpanish(raw) && raw.length <= 220 && !/\n/.test(raw)) {
    return raw;
  }
  return genericMessage();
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
    toast(t('errors.cancelledToast'));
    return;
  }
  const details = errorDetails(e);
  const log = errorLogFile(e);
  toast.error(title, {
    id: options.id,
    description: friendlyError(e),
    action: details
      ? {
          label: t('errors.viewDetails'),
          onClick: () =>
            toast.error(t('errors.details'), {
              description: details,
              duration: 30000,
              className: 'break-words select-text',
              descriptionClassName: 'max-h-40 overflow-y-auto whitespace-pre-wrap break-words font-mono text-xs',
              action: log ? { label: t('errors.openLog'), onClick: () => openErrorLog(log) } : undefined,
            }),
        }
      : undefined,
  });
}
