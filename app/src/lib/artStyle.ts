import type { Look } from 'muninn-renderer';
import { rpc } from '@/lib/rpc';

/** Strength used when the look does not say (the server uses the same number). */
export const DEFAULT_STYLE_AMOUNT = 0.85;

/** One entry of `look.styleInfo`. */
export interface StyleChoice {
  id: string;
  label: string;
  hint: string;
  available: boolean;
}

export interface StyleInfo {
  available: boolean;
  styles: StyleChoice[];
}

/** The look fields that choose a style: picking one resets the strength, "Quitar" clears both. */
export function chooseStyle(id: string | null): Partial<Look> {
  return id ? { artStyle: id, artStyleAmount: null } : { artStyle: null, artStyleAmount: null };
}

/** The look patch for a strength: the default is stored as nothing. */
export function styleAmountPatch(amount: number): Partial<Look> {
  return { artStyleAmount: Math.abs(amount - DEFAULT_STYLE_AMOUNT) < 0.001 ? null : Math.round(amount * 20) / 20 };
}

/** Name to show for a style id (falls back to the id for a style this version does not know). */
export function styleLabel(styles: StyleChoice[], id: string | null | undefined): string {
  return styles.find((s) => s.id === id)?.label ?? (id ?? '');
}

const infoPromise: { current: Promise<StyleInfo> | null } = { current: null };

/** Which styles are installed, asked once per session (again with `fresh`, after a download). */
export function styleInfo(fresh = false): Promise<StyleInfo> {
  if (!infoPromise.current || fresh) {
    const p = rpc<StyleInfo>('look.styleInfo', {}).promise;
    infoPromise.current = p;
    p.catch(() => {
      infoPromise.current = null;
    });
  }
  return infoPromise.current;
}

const previews = new Map<string, Promise<string>>();

export function previewKey(source: string, style: string): string {
  return `${source}\u0000${style}`;
}

/** The small picture of a photo in a style (path of a JPEG), asked once per photo and style. */
export function stylePreview(source: string, style: string): Promise<string> {
  const key = previewKey(source, style);
  let p = previews.get(key);
  if (!p) {
    p = rpc<{ path: string }>('look.stylePreview', { source, style, side: 256 }).promise.then((r) => r.path);
    previews.set(key, p);
    p.catch(() => previews.delete(key));
  }
  return p;
}

/** Loads the pictures one after the other (the network is shared, so the first ones show up soon instead of all at the end). `each` is called as soon as one is ready or has failed. */
export async function loadStylePreviews(source: string, ids: string[], each: (id: string, path: string | null) => void, alive: () => boolean): Promise<void> {
  for (const id of ids) {
    if (!alive()) {
      return;
    }
    try {
      const path = await stylePreview(source, id);
      if (alive()) {
        each(id, path);
      }
    } catch {
      if (alive()) {
        each(id, null);
      }
    }
  }
}
