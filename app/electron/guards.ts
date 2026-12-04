// Checks the main process applies to what the UI asks for. Kept free of Electron imports so the unit tests can load it.
import { realpathSync, statSync } from 'node:fs';
import path from 'node:path';
import { pathFromUrlPathname } from './platformPaths';

/** Server methods that write files, and where each one writes (a file, or a folder it fills). */
const WRITES: Record<string, (params: Record<string, unknown>) => unknown[]> = {
  'project.save': (p) => [p.path],
  'render.start': (p) => [p.out],
  'disc.start': (p) => [p.out],
  'disc.artwork': (p) => [p.outDir],
  'audio.export': (p) => [p.out],
  'subtitles.save': (p) => [p.path],
  'export.extra': (p) => [p.out],
  'export.frame': (p) => [p.out],
  // Cleaning a file writes next to it: the file was picked in an open dialog, which allows its folder.
  'media.clean': (p) => [p.output ?? p.path],
};

/**
 * The UI may only make the server write where the user said so: a path chosen in a save dialog (or a file next to it, e.g. the disc
 * artwork beside the ISO), inside a folder chosen to write into, inside the projects folder or the app's cache, or over a project file
 * it opened.
 * A bug or an injection in the UI then cannot overwrite arbitrary files of the user.
 */
export class OutputGuard {
  private readonly files = new Set<string>();
  private readonly folders = new Set<string>();

  /** A file the user chose in a save dialog: it and its siblings may be written. */
  allowFile(file: string): void {
    const r = path.resolve(file);
    this.files.add(r);
    this.folders.add(path.dirname(r));
  }

  /** A folder the user chose to write into (or the app's own projects folder). */
  allowFolder(folder: string): void {
    this.folders.add(path.resolve(folder));
  }

  /** Exactly this file may be written (a project that was opened is saved back to where it came from). */
  allowExact(file: string): void {
    this.files.add(path.resolve(file));
  }

  allows(target: unknown): boolean {
    if (typeof target !== 'string' || target.length === 0 || target.includes('\0') || !path.isAbsolute(target)) {
      return false;
    }
    const r = path.resolve(target);
    if (this.files.has(r)) {
      return true;
    }
    for (const f of this.folders) {
      if (r === f || r.startsWith(f.endsWith(path.sep) ? f : f + path.sep)) {
        return true;
      }
    }
    return false;
  }

  /** Null when the call may go on; otherwise the reason it is refused. */
  check(method: string, params: unknown): string | null {
    const targets = WRITES[method];
    if (!targets) {
      return null;
    }
    const p = (typeof params === 'object' && params !== null ? params : {}) as Record<string, unknown>;
    for (const t of targets(p)) {
      if (!this.allows(t)) {
        return `${method} may not write to ${typeof t === 'string' ? t : 'that place'}: choose where to save it first.`;
      }
    }
    if (method === 'project.save' && typeof p.path === 'string' && !p.path.toLowerCase().endsWith('.json')) {
      return 'project.save only writes project files (.json).';
    }
    return null;
  }
}

/**
 * The file of the app cache a muninn-file:// URL points to, or null when it must not be served: outside the cache (also through `..`,
 * encoded dots or a symbolic link that leads out of it), a folder, missing, or a malformed address.
 */
export function cacheFileFor(urlPathname: string, cacheDir: string, extraRoots: string[] = []): string | null {
  let decoded: string;
  try {
    decoded = decodeURIComponent(urlPathname);
  } catch {
    return null;
  }
  if (decoded.includes('\0')) {
    return null;
  }
  try {
    const file = realpathSync(path.resolve(pathFromUrlPathname(decoded, process.platform)));
    const inside = [cacheDir, ...extraRoots].some((dir) => {
      try {
        const root = realpathSync(path.resolve(dir));
        return file.startsWith(root.endsWith(path.sep) ? root : root + path.sep);
      } catch {
        return false;
      }
    });
    if (!inside) {
      return null;
    }
    return statSync(file).isFile() ? file : null;
  } catch {
    return null;
  }
}
