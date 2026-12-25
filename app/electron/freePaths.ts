import path from 'node:path';

/**
 * Where to write several files with these names (already safe) in a folder: none of them exists and no two are the same, also where capitals do not count.
 * A name that is taken gets «(2)», «(3)»…
 */
export function freePaths(folder: string, names: readonly string[], ext: string, exists: (file: string) => boolean): string[] {
  const used = new Set<string>();
  return names.map((name) => {
    for (let n = 1; ; n++) {
      const file = path.join(folder, `${n === 1 ? name : `${name} (${n})`}.${ext}`);
      if (!used.has(file.toLowerCase()) && !exists(file)) {
        used.add(file.toLowerCase());
        return file;
      }
    }
  });
}
