// Checks the main process applies to what the UI asks for. Kept free of Electron imports so the unit tests can load it.
import { promises as fs } from 'node:fs';
import path from 'node:path';
import { tm } from './language';
import { pathFromUrlPathname } from './platformPaths';

/** A place the server falls back to on its own when the call names none (a fixed folder, never one the page picks): nothing to check. */
const optional = (value: unknown): unknown[] => (value === undefined || value === null ? [] : [value]);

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
  // A still of a video: without `out` it goes to the app's stills (or the Pictures folder of the user), the only places the UI uses.
  'video.still': (p) => optional(p.out),
  // Camera import and scanning copy into the import folder; a folder named by the call must have been chosen in a dialog.
  'import.start': (p) => optional(p.destination),
  'import.destination': (p) => optional(p.path),
  'scan.start': (p) => optional(p.destination),
};

/** What the system may open with its own program: films, pictures, sound, subtitles and logs. Never a program or a script, whatever folder it is in. */
const OPENABLE = new Set([
  '.mp4', '.m4v', '.mkv', '.mov', '.webm', '.avi', '.mpg', '.mpeg', '.m2ts', '.mts', '.ts', '.iso',
  '.jpg', '.jpeg', '.png', '.gif', '.webp', '.tif', '.tiff',
  '.wav', '.mp3', '.flac', '.m4a', '.aac', '.ogg', '.opus',
  '.srt', '.vtt', '.txt', '.log', '.pdf',
]);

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

  /** Null when the call may go on; otherwise the reason it is refused (shown to the person). */
  check(method: string, params: unknown): string | null {
    const targets = WRITES[method];
    if (!targets) {
      return null;
    }
    const p = (typeof params === 'object' && params !== null ? params : {}) as Record<string, unknown>;
    for (const t of targets(p)) {
      if (!this.allows(t)) {
        return typeof t === 'string' && t.length > 0 ? tm('main.guard.notThere', { path: t }) : tm('main.guard.noPlace');
      }
    }
    if (method === 'project.save' && typeof p.path === 'string' && !/\.(json|muninn)$/i.test(p.path)) {
      return tm('main.guard.projectOnly');
    }
    return null;
  }

  /** A file the UI may show in the file manager: one the app may write (a saved film, a file of its cache). */
  mayReveal(file: unknown): boolean {
    return this.allows(file);
  }

  /** A file the UI may open with the system's program: one the app may write, and of a kind that cannot run (no programs or scripts). */
  mayOpen(file: unknown): boolean {
    return this.allows(file) && OPENABLE.has(path.extname(file as string).toLowerCase());
  }
}

/** The places a saved queue lists (`allow`) that the main process itself let the user choose before: the page writes the queue, so it is not trusted alone. */
export function trustedQueueOutputs(saved: unknown, chosen: { files: string[]; folders: string[] }): string[] {
  const known = new OutputGuard();
  for (const f of chosen.files) {
    known.allowFile(f);
  }
  for (const d of chosen.folders) {
    known.allowFolder(d);
  }
  const jobs = typeof saved === 'object' && saved !== null && Array.isArray((saved as { jobs?: unknown }).jobs) ? (saved as { jobs: { allow?: unknown }[] }).jobs : [];
  const out: string[] = [];
  for (const job of jobs) {
    for (const file of Array.isArray(job?.allow) ? job.allow : []) {
      if (typeof file === 'string' && path.isAbsolute(file) && known.allows(file)) {
        out.push(file);
      }
    }
  }
  return out;
}

/**
 * The file of the app cache a muninn-file:// URL points to (with its size), or null when it must not be served: outside the cache (also through `..`,
 * encoded dots or a symbolic link that leads out of it), a folder, missing, or a malformed address.
 */
export async function cacheFileFor(urlPathname: string, cacheDir: string, extraRoots: string[] = []): Promise<{ path: string; size: number } | null> {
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
    const file = await fs.realpath(path.resolve(pathFromUrlPathname(decoded, process.platform)));
    let inside = false;
    for (const dir of [cacheDir, ...extraRoots]) {
      const root = await fs.realpath(path.resolve(dir)).catch(() => null);
      if (root !== null && file.startsWith(root.endsWith(path.sep) ? root : root + path.sep)) {
        inside = true;
        break;
      }
    }
    if (!inside) {
      return null;
    }
    const info = await fs.stat(file);
    return info.isFile() ? { path: file, size: info.size } : null;
  } catch {
    return null;
  }
}
