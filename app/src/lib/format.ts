export function clock(seconds: number): string {
  const s = Math.max(0, Math.floor(seconds));
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const r = s % 60;
  const mm = h > 0 ? String(m).padStart(2, '0') : String(m);
  return `${h > 0 ? `${h}:` : ''}${mm}:${String(r).padStart(2, '0')}`;
}

export function baseName(path: string): string {
  return path.split('/').filter(Boolean).pop() ?? path;
}

/** "Mi viaje - 2.mp3" -> "Mi viaje - 2". */
export function songTitle(path: string): string {
  return baseName(path).replace(/\.[^.]+$/, '').replace(/[_]+/g, ' ');
}

export function plural(n: number, one: string, many: string): string {
  return `${n} ${n === 1 ? one : many}`;
}

/** «hace 5 minutos», «ayer», «hace 3 días»... for when something was last opened; a plain date (DD/MM/AAAA) after a month. */
export function timeAgo(when: number, now = Date.now()): string {
  const minutes = Math.max(0, Math.floor((now - when) / 60000));
  if (minutes < 2) {
    return 'hace un momento';
  }
  if (minutes < 60) {
    return `hace ${minutes} minutos`;
  }
  const hours = Math.floor(minutes / 60);
  if (hours < 24) {
    return hours === 1 ? 'hace 1 hora' : `hace ${hours} horas`;
  }
  const days = Math.floor(hours / 24);
  if (days === 1) {
    return 'ayer';
  }
  if (days < 7) {
    return `hace ${days} días`;
  }
  if (days < 30) {
    const weeks = Math.floor(days / 7);
    return weeks === 1 ? 'hace 1 semana' : `hace ${weeks} semanas`;
  }
  const d = new Date(when);
  return `${String(d.getDate()).padStart(2, '0')}/${String(d.getMonth() + 1).padStart(2, '0')}/${d.getFullYear()}`;
}
