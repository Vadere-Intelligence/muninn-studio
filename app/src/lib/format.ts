import { f, t } from './i18n';

export function clock(seconds: number): string {
  const s = Math.max(0, Math.floor(seconds));
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const r = s % 60;
  const mm = h > 0 ? String(m).padStart(2, '0') : String(m);
  return `${h > 0 ? `${h}:` : ''}${mm}:${String(r).padStart(2, '0')}`;
}

/** The last part of a path, on either separator (Windows paths use `\\`). */
export function baseName(path: string): string {
  return path.split(/[\\/]/).filter(Boolean).pop() ?? path;
}

/** The folder of a file, as it is written: "/fotos/viaje/a.jpg" -> "/fotos/viaje". */
export function folderName(path: string): string {
  const cut = Math.max(path.lastIndexOf('/'), path.lastIndexOf('\\'));
  return cut > 0 ? path.slice(0, cut) : path.slice(0, cut + 1);
}

/** "Mi viaje - 2.mp3" -> "Mi viaje - 2". */
export function songTitle(path: string): string {
  return baseName(path).replace(/\.[^.]+$/, '').replace(/[_]+/g, ' ');
}

export function plural(n: number, one: string, many: string): string {
  return `${n} ${n === 1 ? one : many}`;
}

/** «5 minutes ago», «yesterday», «3 days ago»... for when something was last opened; a plain date (day first) after a month. */
export function timeAgo(when: number, now = Date.now()): string {
  const minutes = Math.max(0, Math.floor((now - when) / 60000));
  if (minutes < 2) {
    return t('common.timeAgo.now');
  }
  if (minutes < 60) {
    return t('common.timeAgo.minutes', { count: minutes });
  }
  const hours = Math.floor(minutes / 60);
  if (hours < 24) {
    return t('common.timeAgo.hours', { count: hours });
  }
  const days = Math.floor(hours / 24);
  if (days === 1) {
    return t('common.timeAgo.yesterday');
  }
  if (days < 7) {
    return t('common.timeAgo.days', { count: days });
  }
  if (days < 30) {
    return t('common.timeAgo.weeks', { count: Math.floor(days / 7) });
  }
  return f.date(when);
}
