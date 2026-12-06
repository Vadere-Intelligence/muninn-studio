// The language of the UI: the active locale, `t()` to look a message up, and a hook so the screens redraw when the language changes.
import { useSyncExternalStore } from 'react';
import { en, es, type TKey } from '../locales';
import { translate, type Catalog, type Locale, type Params } from '@shared/i18n';
import * as fmt from '@shared/format';
import { setRendererLocale } from 'muninn-renderer';

const catalogs: Record<Locale, Catalog> = { en, es };

let current: Locale = 'es';
const listeners = new Set<() => void>();

export function getLocale(): Locale {
  return current;
}

/** Switches the language. Everything that uses `useT()` redraws; the document language follows (spell checking, hyphenation, screen readers). */
export function setLocale(locale: Locale): void {
  if (locale === current) {
    return;
  }
  current = locale;
  setRendererLocale(locale);
  if (typeof document !== 'undefined') {
    document.documentElement.lang = locale;
  }
  listeners.forEach((l) => l());
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

function isMacPlatform(): boolean {
  if (typeof navigator === 'undefined') {
    return false;
  }
  const platform = (navigator as Navigator & { userAgentData?: { platform?: string } }).userAgentData?.platform ?? navigator.platform ?? '';
  return /mac|darwin/i.test(platform) || /Macintosh/.test(navigator.userAgent ?? '');
}

const onMac = isMacPlatform();

/** The modifier key of shortcuts as the keyboard shows it: ⌘ on macOS, Ctrl elsewhere (every shortcut accepts both). */
export function modKey(mac: boolean = onMac): string {
  return mac ? '⌘' : 'Ctrl';
}

/** Every message may name the shortcut modifier as `{mod}`. */
function withMod(params?: Params): Params {
  return { mod: modKey(), ...params };
}

/** The message for `key` in the active language. Plurals: pass `count` (the key then has `_one` / `_other` variants). */
export function t(key: TKey, params?: Params): string {
  return translate([catalogs[current], catalogs.en, catalogs.es], current, key, withMod(params));
}

/** Same as `t`, for a key built at run time (an id coming from the engine). Falls back to `fallback` when there is no such message. */
export function tDynamic(key: string, fallback: string, params?: Params): string {
  const text = translate([catalogs[current], catalogs.en, catalogs.es], current, key, withMod(params));
  return text === key ? fallback : text;
}

/** True when the catalogue has a message with this key (plural variants included). */
export function hasMessage(key: string): boolean {
  const c = catalogs[current];
  return key in c || Object.keys(c).some((k) => k.startsWith(`${key}_`));
}

export interface Formatters {
  number(value: number, maximumFractionDigits?: number): string;
  percent(fraction: number, maximumFractionDigits?: number): string;
  bytes(bytes: number): string;
  duration(seconds: number): string;
  date(when: number | Date, style?: 'short' | 'long'): string;
  dateTime(when: number | Date): string;
  list(items: string[]): string;
}

/** Number, size, duration and date formatting in the active language. */
export function formatters(locale: Locale = current): Formatters {
  return {
    number: (v, d) => fmt.formatNumber(v, locale, d),
    percent: (v, d) => fmt.formatPercent(v, locale, d),
    bytes: (v) => fmt.formatBytes(v, locale),
    duration: (v) => fmt.formatDuration(v, locale),
    date: (v, s) => fmt.formatDate(v, locale, s),
    dateTime: (v) => fmt.formatDateTime(v, locale),
    list: (v) => fmt.formatList(v, locale),
  };
}

export const f: Formatters = {
  number: (v, d) => fmt.formatNumber(v, current, d),
  percent: (v, d) => fmt.formatPercent(v, current, d),
  bytes: (v) => fmt.formatBytes(v, current),
  duration: (v) => fmt.formatDuration(v, current),
  date: (v, s) => fmt.formatDate(v, current, s),
  dateTime: (v) => fmt.formatDateTime(v, current),
  list: (v) => fmt.formatList(v, current),
};

/** In a component: `const { t, f } = useT();`. The component redraws when the language changes. */
export function useT(): { t: typeof t; f: Formatters; locale: Locale } {
  const locale = useSyncExternalStore(subscribe, getLocale, getLocale);
  return { t, f, locale };
}
