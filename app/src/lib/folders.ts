/** Splits a path on both separators; `win` tells how to put it back together. */
function parts(p: string): { segments: string[]; win: boolean } {
  const win = /^[a-zA-Z]:[\\/]/.test(p) || (p.includes('\\') && !p.includes('/'));
  return { segments: p.split(/[\\/]+/).filter((s) => s.length > 0), win };
}

function join(segments: string[], win: boolean): string {
  return win ? segments.join('\\') : '/' + segments.join('/');
}

function same(a: string, b: string, win: boolean): boolean {
  return win ? a.toLowerCase() === b.toLowerCase() : a === b;
}

/**
 * A folder that is safe to analyse again as "the photos of this film": at least three levels deep, and neither the user's home nor
 * one of the folders above it (a film never means "everything in my home folder" or "the whole disk").
 */
export function safeMediaFolder(segments: string[], win: boolean, home: string | null): boolean {
  if (segments.length < 3) {
    return false;
  }
  if (home) {
    const h = parts(home).segments;
    if (segments.length <= h.length && segments.every((s, i) => same(s, h[i] ?? '', win))) {
      return false;
    }
  }
  return true;
}

/**
 * The original media folder of a project opened from disk, for "Otra versión de toda la película": the folder all its clips share, or
 * (when one photo came from somewhere else and that makes the shared folder too wide) the folder most of them come from. Null when
 * neither is a safe folder to analyse; then the option is not offered rather than guessed.
 */
export function mediaFolderOf(sources: string[], home: string | null): string | null {
  if (sources.length === 0) {
    return null;
  }
  const split = sources.map(parts);
  const win = split[0]!.win;
  const dirs = split.map((s) => s.segments.slice(0, -1));
  let common = dirs[0] ?? [];
  for (const d of dirs) {
    let i = 0;
    while (i < common.length && i < d.length && same(common[i]!, d[i]!, win)) {
      i++;
    }
    common = common.slice(0, i);
  }
  if (safeMediaFolder(common, win, home)) {
    return join(common, win);
  }
  const counts = new Map<string, { segments: string[]; n: number }>();
  for (const d of dirs) {
    const key = join(d, win);
    const entry = counts.get(key) ?? { segments: d, n: 0 };
    entry.n++;
    counts.set(key, entry);
  }
  const most = [...counts.values()].sort((a, b) => b.n - a.n)[0];
  if (most && most.n * 2 > dirs.length && safeMediaFolder(most.segments, win, home)) {
    return join(most.segments, win);
  }
  return null;
}
