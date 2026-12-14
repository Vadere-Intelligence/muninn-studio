// Downloads the sound library package (shared/library.ts) and unpacks it into `<tools>/library`. Free of Electron imports so the unit tests
// can load it. The download is the models downloader's (resume, exact size, SHA-256); the zip is unpacked next to the library folder and
// only takes its place once it is complete and has its manifest.json, so a failure never leaves half a library that counts as installed.
import { promises as fs } from 'node:fs';
import path from 'node:path';
import { LIBRARY_PACKAGE, libraryAsPack, LIBRARY_PACK_ID, type LibraryPackage } from '../shared/library';
import { downloadPacks, ModelDownloadError, type DownloadErrorCode, type DownloadOptions } from './modelDownloader';
import { extractZip, ZipError } from './zipExtract';

export interface LibraryProgress {
  phase: 'download' | 'unpack';
  done: number;
  total: number;
}

export type LibraryErrorCode = DownloadErrorCode | 'not-published' | 'bad-package' | 'busy' | 'no-folder';

export type LibraryResult = { ok: true } | { ok: false; cancelled: true } | { ok: false; cancelled: false; code: LibraryErrorCode; needBytes?: number; freeBytes?: number };

export interface InstallOptions {
  /** `<tools>/library`, as the engine reads it. */
  libraryDir: string;
  pkg?: LibraryPackage;
  signal?: AbortSignal;
  onProgress?: (progress: LibraryProgress) => void;
  fetchImpl?: typeof fetch;
  allowHttp?: boolean;
  freeSpace?: DownloadOptions['freeSpace'];
}

class LibraryError extends Error {
  constructor(readonly code: LibraryErrorCode) {
    super(code);
  }
}

async function exists(p: string): Promise<boolean> {
  try {
    await fs.stat(p);
    return true;
  } catch {
    return false;
  }
}

/** Download, unpack, swap in. Rejects with a ModelDownloadError, a LibraryError or an AbortError. */
export async function installLibrary(options: InstallOptions): Promise<void> {
  const pkg = options.pkg ?? LIBRARY_PACKAGE;
  const pack = libraryAsPack(pkg);
  if (!pack) {
    throw new LibraryError('not-published');
  }
  const libraryDir = path.resolve(options.libraryDir);
  const work = `${libraryDir}.download`;
  const staging = `${libraryDir}.new`;
  const old = `${libraryDir}.old`;

  await downloadPacks({
    dir: work,
    ids: [LIBRARY_PACK_ID],
    packs: [pack],
    signal: options.signal,
    fetchImpl: options.fetchImpl,
    allowHttp: options.allowHttp,
    freeSpace: options.freeSpace,
    onProgress: (p) => options.onProgress?.({ phase: 'download', done: p.overallDone, total: p.overallTotal }),
  });

  await fs.rm(staging, { recursive: true, force: true });
  try {
    await extractZip(path.join(work, pkg.file), staging, { signal: options.signal, onEntry: (done, total) => options.onProgress?.({ phase: 'unpack', done, total }) });
    if (!(await exists(path.join(staging, 'manifest.json')))) {
      throw new LibraryError('bad-package');
    }
  } catch (e) {
    await fs.rm(staging, { recursive: true, force: true });
    if (e instanceof ZipError) {
      // The bytes matched the SHA-256 and still do not unpack: the published package itself is wrong, fetching again would not help.
      await fs.rm(work, { recursive: true, force: true });
      throw new LibraryError('bad-package');
    }
    if ((e as { code?: string }).code === 'ENOSPC') {
      throw new ModelDownloadError('disk-full', pkg.file);
    }
    throw e;
  }

  // Swap: whatever was in the library folder (a library made by hand, half a copy) is kept aside until the new one is in place.
  await fs.rm(old, { recursive: true, force: true });
  const hadOld = await exists(libraryDir);
  if (hadOld) {
    await fs.rename(libraryDir, old);
  }
  try {
    await fs.rename(staging, libraryDir);
  } catch (e) {
    if (hadOld) {
      await fs.rename(old, libraryDir).catch(() => undefined);
    }
    throw new ModelDownloadError('write', pkg.file, e instanceof Error ? e.message : String(e));
  }
  await fs.rm(old, { recursive: true, force: true });
  await fs.rm(work, { recursive: true, force: true });
}

export interface LibraryManagerOptions {
  /** The library folder, asked of the engine each time. */
  getDir: () => Promise<string>;
  send: (channel: 'library:progress' | 'library:finished', payload: unknown) => void;
  pkg?: LibraryPackage;
  fetchImpl?: typeof fetch;
  allowHttp?: boolean;
  freeSpace?: DownloadOptions['freeSpace'];
}

/** One library download at a time; remembers its progress for a page that opens meanwhile. */
export class LibraryDownloadManager {
  private controller: AbortController | null = null;
  private progress: LibraryProgress | null = null;
  private running = false;

  constructor(private readonly options: LibraryManagerOptions) {}

  current(): { progress: LibraryProgress | null } | null {
    return this.running ? { progress: this.progress } : null;
  }

  cancel(): void {
    this.controller?.abort();
  }

  async start(): Promise<LibraryResult> {
    if (this.running) {
      return { ok: false, cancelled: false, code: 'busy' };
    }
    const controller = new AbortController();
    this.controller = controller;
    this.running = true;
    this.progress = null;
    let result: LibraryResult;
    try {
      let dir: string;
      try {
        dir = await this.options.getDir();
      } catch {
        throw new LibraryError('no-folder');
      }
      await installLibrary({
        libraryDir: dir,
        pkg: this.options.pkg,
        signal: controller.signal,
        fetchImpl: this.options.fetchImpl,
        allowHttp: this.options.allowHttp,
        freeSpace: this.options.freeSpace,
        onProgress: (p) => {
          this.progress = p;
          this.options.send('library:progress', p);
        },
      });
      result = { ok: true };
    } catch (e) {
      if (controller.signal.aborted) {
        result = { ok: false, cancelled: true };
      } else if (e instanceof LibraryError) {
        result = { ok: false, cancelled: false, code: e.code };
      } else if (e instanceof ModelDownloadError) {
        result = e.space ? { ok: false, cancelled: false, code: e.code, needBytes: e.space.needBytes, freeBytes: e.space.freeBytes } : { ok: false, cancelled: false, code: e.code };
      } else {
        result = { ok: false, cancelled: false, code: 'write' };
      }
    } finally {
      this.controller = null;
      this.running = false;
    }
    this.options.send('library:finished', result);
    return result;
  }
}
