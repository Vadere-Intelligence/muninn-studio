// Numbers, sizes, durations and dates written the way the active language writes them (everything goes through Intl).
import { INTL_TAG, type Locale } from './i18n';

const cache = new Map<string, Intl.NumberFormat | Intl.DateTimeFormat>();

function number(locale: Locale, options: Intl.NumberFormatOptions): Intl.NumberFormat {
  const key = `n|${locale}|${JSON.stringify(options)}`;
  let f = cache.get(key) as Intl.NumberFormat | undefined;
  if (!f) {
    f = new Intl.NumberFormat(INTL_TAG[locale], options);
    cache.set(key, f);
  }
  return f;
}

function date(locale: Locale, options: Intl.DateTimeFormatOptions): Intl.DateTimeFormat {
  const key = `d|${locale}|${JSON.stringify(options)}`;
  let f = cache.get(key) as Intl.DateTimeFormat | undefined;
  if (!f) {
    f = new Intl.DateTimeFormat(INTL_TAG[locale], options);
    cache.set(key, f);
  }
  return f;
}

/** 1234.5 -> «1.234,5» / «1,234.5». */
export function formatNumber(value: number, locale: Locale, maximumFractionDigits = 1): string {
  return number(locale, { maximumFractionDigits }).format(value);
}

export function formatPercent(fraction: number, locale: Locale, maximumFractionDigits = 0): string {
  return number(locale, { style: 'percent', maximumFractionDigits }).format(fraction);
}

/** A size in bytes with the unit that fits: «512 KB», «1,5 GB» / «1.5 GB». */
export function formatBytes(bytes: number, locale: Locale): string {
  const units = ['byte', 'kilobyte', 'megabyte', 'gigabyte', 'terabyte'] as const;
  let value = Math.max(0, bytes);
  let i = 0;
  while (value >= 1024 && i < units.length - 1) {
    value /= 1024;
    i++;
  }
  const digits = i >= 3 ? 2 : i >= 2 ? 1 : 0;
  return number(locale, { style: 'unit', unit: units[i]!, unitDisplay: 'short', maximumFractionDigits: digits }).format(value);
}

/** A length of time in words: «1 h 5 min» / «45 s». */
export function formatDuration(seconds: number, locale: Locale): string {
  const total = Math.max(0, Math.round(seconds));
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  const unit = (value: number, name: 'hour' | 'minute' | 'second'): string => number(locale, { style: 'unit', unit: name, unitDisplay: 'narrow', maximumFractionDigits: 0 }).format(value);
  const parts: string[] = [];
  if (h > 0) {
    parts.push(unit(h, 'hour'));
  }
  if (m > 0) {
    parts.push(unit(m, 'minute'));
  }
  if (s > 0 || parts.length === 0) {
    if (h === 0) {
      parts.push(unit(s, 'second'));
    }
  }
  return parts.join(' ');
}

/** A date as the language writes it: «05/12/2026» in both (day first), or long: «5 de diciembre de 2026» / «5 December 2026». */
export function formatDate(when: number | Date, locale: Locale, style: 'short' | 'long' = 'short'): string {
  return date(locale, style === 'short' ? { day: '2-digit', month: '2-digit', year: 'numeric' } : { day: 'numeric', month: 'long', year: 'numeric' }).format(when);
}

export function formatDateTime(when: number | Date, locale: Locale): string {
  return date(locale, { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' }).format(when);
}

/** A list in words: «a, b y c» / «a, b and c». */
export function formatList(items: string[], locale: Locale): string {
  return new Intl.ListFormat(INTL_TAG[locale], { style: 'long', type: 'conjunction' }).format(items);
}
