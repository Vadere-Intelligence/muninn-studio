// Downloads the AI models of shared/models.ts into the models folder. Kept free of Electron imports so the unit tests can load it.
//
// Only what the bundled manifest lists is ever fetched (the caller passes pack ids, never URLs or paths) and every destination is checked to stay
// inside the models folder. A file is written to `<name>.part` and renamed when its size and SHA-256 are right, so a half-downloaded or altered
// file is never taken for a model. An interrupted download resumes where it stopped (HTTP Range; a server that ignores it starts over).
import { createHash, type Hash } from 'node:crypto';
import { createReadStream, promises as fs } from 'node:fs';
import path from 'node:path';
import { isSafeRelativePath, MODEL_PACKS, resolvePacks, type ModelFile, type ModelPack } from '../shared/models';

export type DownloadErrorCode = 'sha-mismatch' | 'http' | 'network' | 'disk-full' | 'write' | 'size' | 'unsafe-path' | 'unsafe-url';

/** Free room for a download that cannot fit: how much it needs and how much the disk of the models folder has, in bytes. */
export interface SpaceShortage {
  needBytes: number;
  freeBytes: number;
}

/** Why a download stopped. The page turns the code into a sentence; `detail` is the technical text. */
export class ModelDownloadError extends Error {
  constructor(
    readonly code: DownloadErrorCode,
    readonly file: string,
    readonly detail: string = '',
    /** Set when the download did not start because the disk is too full (code `disk-full`). */
    readonly space?: SpaceShortage,
  ) {
    super(`${code}: ${file}${detail ? ` (${detail})` : ''}`);
  }
}

/** Room left free on top of what the models need, so a download never fills the disk to the last byte. */
export const SPACE_MARGIN = 256 * 1024 * 1024;

/** Bytes free for this user on the disk that holds `dir`, or null when the system cannot say. */
export async function freeBytes(dir: string): Promise<number | null> {
  try {
    const stats = await fs.statfs(dir);
    return Number(stats.bavail) * Number(stats.bsize);
  } catch {
    return null;
  }
}

export interface DownloadProgress {
  /** The pack being fetched and the file in it. */
  packId: string;
  file: string;
  /** Bytes of this pack that are on disk, of its total (files already installed are not counted). */
  packDone: number;
  packTotal: number;
  /** Same for the whole request. */
  overallDone: number;
  overallTotal: number;
}

export type PackStatus = 'installed' | 'partial' | 'missing';

export interface PackState {
  id: string;
  status: PackStatus;
  /** Bytes already on disk for the files still missing (a resumable part, or finished files of a pack that is only partly there). */
  bytesOnDisk: number;
}

export interface DownloadOptions {
  dir: string;
  ids: readonly string[];
  signal?: AbortSignal;
  onProgress?: (progress: DownloadProgress) => void;
  /** The manifest to use (tests give their own). */
  packs?: readonly ModelPack[];
  fetchImpl?: typeof fetch;
  /** Lets `http:` URLs through (a local test server). The real manifest is https only. */
  allowHttp?: boolean;
  /** Minimum milliseconds between two progress reports. */
  progressInterval?: number;
  /** How much room the disk of `dir` has (tests give their own); null = unknown, then nothing is checked. */
  freeSpace?: (dir: string) => Promise<number | null>;
}

/** `dir` + `relative`, refusing anything that would leave `dir`. */
export function resolveInside(dir: string, relative: string): string {
  if (!isSafeRelativePath(relative)) {
    throw new ModelDownloadError('unsafe-path', relative);
  }
  const root = path.resolve(dir);
  const target = path.resolve(root, ...relative.split('/'));
  if (target !== root && !target.startsWith(root + path.sep)) {
    throw new ModelDownloadError('unsafe-path', relative);
  }
  return target;
}

async function sizeOf(file: string): Promise<number | null> {
  try {
    return (await fs.stat(file)).size;
  } catch {
    return null;
  }
}

/** Installed (every file there with its exact size), partial (some there or a resumable part) or missing, for each pack. A file of the wrong size (cut short, copied by hand, from another release) does not count as there. */
export async function packStates(dir: string, packs: readonly ModelPack[] = MODEL_PACKS): Promise<PackState[]> {
  const states: PackState[] = [];
  for (const pack of packs) {
    let present = 0;
    let bytes = 0;
    for (const file of pack.files) {
      const dest = resolveInside(dir, file.path);
      const size = await sizeOf(dest);
      if (size === file.size) {
        present++;
        bytes += size;
        continue;
      }
      const part = await sizeOf(`${dest}.part`);
      if (part !== null && part <= file.size) {
        bytes += part;
      }
    }
    const status: PackStatus = present === pack.files.length ? 'installed' : present > 0 || bytes > 0 ? 'partial' : 'missing';
    states.push({ id: pack.id, status, bytesOnDisk: status === 'installed' ? 0 : bytes });
  }
  return states;
}

/** Hashes what a resumed download already has. Cancel works while it reads (a 1.7 GB part takes seconds), and `onChunk` keeps the progress alive. */
async function hashInto(hash: Hash, file: string, signal?: AbortSignal, onChunk?: () => void): Promise<void> {
  for await (const chunk of createReadStream(file, { signal })) {
    hash.update(chunk as Buffer);
    onChunk?.();
  }
}

function checkUrl(url: string, allowHttp: boolean, file: string): void {
  let parsed: URL;
  try {
    parsed = new URL(url);
  } catch {
    throw new ModelDownloadError('unsafe-url', file);
  }
  if (parsed.protocol !== 'https:' && !(allowHttp && parsed.protocol === 'http:')) {
    throw new ModelDownloadError('unsafe-url', file, parsed.protocol);
  }
}

function isAbort(e: unknown): boolean {
  return e instanceof Error && (e.name === 'AbortError' || (e as { code?: string }).code === 'ABORT_ERR');
}

function writeFailure(e: unknown, file: string): ModelDownloadError {
  const code = (e as { code?: string }).code;
  return new ModelDownloadError(code === 'ENOSPC' ? 'disk-full' : 'write', file, e instanceof Error ? e.message : String(e));
}

interface FileContext {
  options: Required<Pick<DownloadOptions, 'dir'>> & DownloadOptions;
  fetchImpl: typeof fetch;
  /** Bytes of this file are reported through this. */
  report: (delta: number, force?: boolean) => void;
}

/** Fetches one file into `<dest>.part` and renames it when the size and the hash are right. Returns once the file is in place. */
async function downloadFile(file: ModelFile, dest: string, ctx: FileContext): Promise<void> {
  if (!file.url || !file.sha256) {
    throw new ModelDownloadError('unsafe-url', file.path, 'no download');
  }
  checkUrl(file.url, ctx.options.allowHttp === true, file.path);
  await fs.mkdir(path.dirname(dest), { recursive: true });
  const part = `${dest}.part`;

  let hash = createHash('sha256');
  let offset = 0;
  const existing = await sizeOf(part);
  if (existing !== null) {
    if (existing > file.size) {
      await fs.rm(part, { force: true });
    } else {
      offset = existing;
      await hashInto(hash, part, ctx.options.signal, () => ctx.report(0));
    }
  }
  const startedAt = offset;

  while (offset < file.size) {
    const headers: Record<string, string> = offset > 0 ? { Range: `bytes=${offset}-` } : {};
    let response: Response;
    try {
      response = await ctx.fetchImpl(file.url, { headers, redirect: 'follow', signal: ctx.options.signal });
    } catch (e) {
      if (isAbort(e)) {
        throw e;
      }
      throw new ModelDownloadError('network', file.path, e instanceof Error ? e.message : String(e));
    }
    // A redirect may only lead to another https address.
    checkUrl(response.url || file.url, ctx.options.allowHttp === true, file.path);

    const restart = async (): Promise<void> => {
      await response.body?.cancel().catch(() => undefined);
      await fs.rm(part, { force: true });
      ctx.report(-offset);
      offset = 0;
      hash = createHash('sha256');
    };
    if (response.status === 416 && offset > 0) {
      await restart();
      continue;
    }
    if (response.status === 206) {
      const range = /^bytes (\d+)-/.exec(response.headers.get('content-range') ?? '');
      if (!range || Number(range[1]) !== offset) {
        await restart();
        continue;
      }
    } else if (response.status === 200) {
      if (offset > 0) {
        // The server ignored Range and sends the whole file: start again from zero.
        await fs.rm(part, { force: true });
        ctx.report(-offset);
        offset = 0;
        hash = createHash('sha256');
      }
    } else {
      await response.body?.cancel().catch(() => undefined);
      throw new ModelDownloadError('http', file.path, `status ${response.status}`);
    }
    if (!response.body) {
      throw new ModelDownloadError('network', file.path, 'empty response');
    }

    const handle = await fs.open(part, offset > 0 ? 'a' : 'w').catch((e: unknown) => {
      throw writeFailure(e, file.path);
    });
    const reader = response.body.getReader();
    try {
      for (;;) {
        let chunk: ReadableStreamReadResult<Uint8Array>;
        try {
          chunk = await reader.read();
        } catch (e) {
          if (isAbort(e)) {
            throw e;
          }
          throw new ModelDownloadError('network', file.path, e instanceof Error ? e.message : String(e));
        }
        if (chunk.done) {
          break;
        }
        if (offset + chunk.value.length > file.size) {
          await reader.cancel().catch(() => undefined);
          await handle.close();
          await fs.rm(part, { force: true });
          throw new ModelDownloadError('size', file.path, 'more data than expected');
        }
        try {
          await handle.write(chunk.value);
        } catch (e) {
          throw writeFailure(e, file.path);
        }
        hash.update(chunk.value);
        offset += chunk.value.length;
        ctx.report(chunk.value.length);
      }
    } finally {
      await handle.close().catch(() => undefined);
    }
    if (offset < file.size) {
      // The connection ended early: what arrived stays in the .part for the next try.
      throw new ModelDownloadError('network', file.path, `connection closed after ${offset} of ${file.size} bytes`);
    }
  }

  if (offset === startedAt && startedAt === file.size) {
    ctx.report(0, true);
  }
  const digest = hash.digest('hex');
  if (digest !== file.sha256) {
    await fs.rm(part, { force: true });
    throw new ModelDownloadError('sha-mismatch', file.path, `expected ${file.sha256}, got ${digest}`);
  }
  try {
    // on the disk before the name says it is complete: a power cut just after never leaves a short file that counts as installed
    const synced = await fs.open(part, 'r+');
    try {
      await synced.sync();
    } finally {
      await synced.close();
    }
    await fs.rename(part, dest);
  } catch (e) {
    throw writeFailure(e, file.path);
  }
  ctx.report(0, true);
}

/**
 * Downloads the packs for `ids` (and the packs they need) one file after another. Files that are already there are left alone.
 * Resolves with the ids of the packs that are now complete; rejects with a ModelDownloadError, or an AbortError when `signal` fired
 * (the unfinished file keeps its `.part` so a later try resumes).
 */
export async function downloadPacks(options: DownloadOptions): Promise<string[]> {
  const packs = resolvePacks(options.ids, options.packs ?? MODEL_PACKS);
  const fetchImpl = options.fetchImpl ?? fetch;
  const dir = path.resolve(options.dir);
  await fs.mkdir(dir, { recursive: true });

  // What is left to fetch, and how much of it is already on disk.
  interface Todo {
    pack: ModelPack;
    file: ModelFile;
    dest: string;
  }
  const todo: Todo[] = [];
  let overallTotal = 0;
  let overallDone = 0;
  const packTotals = new Map<string, number>();
  const packDones = new Map<string, number>();
  for (const pack of packs) {
    for (const file of pack.files) {
      const dest = resolveInside(dir, file.path);
      if ((await sizeOf(dest)) === file.size) {
        continue;
      }
      const part = await sizeOf(`${dest}.part`);
      const have = part !== null && part <= file.size ? part : 0;
      todo.push({ pack, file, dest });
      overallTotal += file.size;
      overallDone += have;
      packTotals.set(pack.id, (packTotals.get(pack.id) ?? 0) + file.size);
      packDones.set(pack.id, (packDones.get(pack.id) ?? 0) + have);
    }
  }

  // Not enough room for what is left (plus a margin): say so before a byte is fetched, not halfway through gigabytes (review 03, finding 29).
  const needed = overallTotal - overallDone;
  if (needed > 0) {
    const free = await (options.freeSpace ?? freeBytes)(dir);
    if (free !== null && free < needed + SPACE_MARGIN) {
      throw new ModelDownloadError('disk-full', todo[0]!.file.path, `needs ${needed} bytes, ${free} free`, { needBytes: needed + SPACE_MARGIN, freeBytes: free });
    }
  }

  const interval = options.progressInterval ?? 120;
  let lastReport = 0;
  for (const item of todo) {
    options.signal?.throwIfAborted();
    const report = (delta: number, force = false): void => {
      overallDone += delta;
      packDones.set(item.pack.id, (packDones.get(item.pack.id) ?? 0) + delta);
      const now = Date.now();
      if (force || now - lastReport >= interval) {
        lastReport = now;
        options.onProgress?.({
          packId: item.pack.id,
          file: item.file.path,
          packDone: packDones.get(item.pack.id) ?? 0,
          packTotal: packTotals.get(item.pack.id) ?? 0,
          overallDone,
          overallTotal,
        });
      }
    };
    report(0, true);
    await downloadFile(item.file, item.dest, { options: { ...options, dir }, fetchImpl, report });
  }

  const states = await packStates(dir, packs);
  return states.filter((s) => s.status === 'installed').map((s) => s.id);
}

export type ManagerResult =
  | { ok: true }
  | { ok: false; cancelled: true }
  | { ok: false; cancelled: false; code: DownloadErrorCode | 'busy' | 'invalid'; file: string; needBytes?: number; freeBytes?: number };

export interface RunningDownload {
  /** The packs being fetched (the requested ones and what they need). */
  ids: string[];
  progress: DownloadProgress | null;
}

export interface ManagerOptions {
  /** The models folder, asked each time (the engine decides it). */
  getDir: () => Promise<string>;
  /** Pushes `models:progress` and `models:finished` to the page. */
  send: (channel: 'models:progress' | 'models:finished', payload: unknown) => void;
  packs?: readonly ModelPack[];
  fetchImpl?: typeof fetch;
  allowHttp?: boolean;
  progressInterval?: number;
  freeSpace?: (dir: string) => Promise<number | null>;
}

/** One download at a time, remembering what is running so a page opened mid-download can pick it up again. */
export class ModelDownloadManager {
  private controller: AbortController | null = null;
  private running: RunningDownload | null = null;

  constructor(private readonly options: ManagerOptions) {}

  /** The running download with its last progress, or null when idle. */
  current(): RunningDownload | null {
    return this.running ? { ids: [...this.running.ids], progress: this.running.progress } : null;
  }

  cancel(): void {
    this.controller?.abort();
  }

  async start(ids: unknown): Promise<ManagerResult> {
    const packs = this.options.packs ?? MODEL_PACKS;
    if (!Array.isArray(ids) || ids.length === 0 || ids.length > packs.length || !ids.every((id) => typeof id === 'string' && packs.some((p) => p.id === id))) {
      return { ok: false, cancelled: false, code: 'invalid', file: '' };
    }
    if (this.running) {
      return { ok: false, cancelled: false, code: 'busy', file: '' };
    }
    const controller = new AbortController();
    this.controller = controller;
    this.running = { ids: resolvePacks(ids as string[], packs).map((p) => p.id), progress: null };
    let result: ManagerResult;
    try {
      const dir = await this.options.getDir();
      await downloadPacks({
        dir,
        ids: ids as string[],
        signal: controller.signal,
        packs,
        fetchImpl: this.options.fetchImpl,
        allowHttp: this.options.allowHttp,
        progressInterval: this.options.progressInterval,
        freeSpace: this.options.freeSpace,
        onProgress: (progress) => {
          if (this.running) {
            this.running.progress = progress;
          }
          this.options.send('models:progress', progress);
        },
      });
      result = { ok: true };
    } catch (e) {
      if (controller.signal.aborted) {
        result = { ok: false, cancelled: true };
      } else if (e instanceof ModelDownloadError) {
        result = e.space ? { ok: false, cancelled: false, code: e.code, file: e.file, needBytes: e.space.needBytes, freeBytes: e.space.freeBytes } : { ok: false, cancelled: false, code: e.code, file: e.file };
      } else {
        result = { ok: false, cancelled: false, code: 'write', file: '' };
      }
    } finally {
      this.controller = null;
      this.running = null;
    }
    this.options.send('models:finished', result);
    return result;
  }
}
