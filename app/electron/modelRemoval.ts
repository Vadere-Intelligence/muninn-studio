// Removing an extra (a pack of AI models) and telling how much room the models folder has: the «Quitar» button and the free space line of
// «Ajustes de Muninn › Extras». Like the downloader, the page only sends a pack id from the bundled list: it never names a path.
import { promises as fs } from 'node:fs';
import type { IpcMain } from 'electron';
import { MODEL_PACKS, type ModelPack } from '../shared/models';
import { resolveInside } from './modelDownloader';

export interface RemovalResult {
  ok: boolean;
  /** Bytes freed. */
  freed: number;
  /** `busy`: a download is running; `unknown`: not a pack of the list; `write`: a file could not be deleted. */
  code?: 'busy' | 'unknown' | 'write';
}

/**
 * Deletes the files of one pack (and what a stopped download of them left), keeping every file another pack also lists, so removing
 * «Restaurar caras» never takes away «Caras».
 */
export async function removePack(dir: string, id: string, packs: readonly ModelPack[] = MODEL_PACKS): Promise<RemovalResult> {
  const pack = packs.find((p) => p.id === id);
  if (!pack) {
    return { ok: false, freed: 0, code: 'unknown' };
  }
  const shared = new Set(packs.filter((p) => p.id !== id).flatMap((p) => p.files.map((f) => f.path)));
  let freed = 0;
  for (const file of pack.files) {
    if (shared.has(file.path)) {
      continue;
    }
    const target = resolveInside(dir, file.path);
    for (const candidate of [target, `${target}.part`]) {
      try {
        const size = (await fs.stat(candidate)).size;
        await fs.rm(candidate, { force: true });
        freed += size;
      } catch (e) {
        if ((e as NodeJS.ErrnoException).code !== 'ENOENT') {
          return { ok: false, freed, code: 'write' };
        }
      }
    }
  }
  return { ok: true, freed };
}

/** Free bytes on the disk of the models folder; null when the system cannot tell. */
export async function freeSpace(dir: string): Promise<number | null> {
  try {
    const s = await fs.statfs(dir);
    return Number(s.bavail) * Number(s.bsize);
  } catch {
    return null;
  }
}

/** `models:remove` and `models:free-space`. `busy` says whether a download is running (nothing is removed meanwhile). */
export function registerModelRemoval(ipcMain: IpcMain, options: { getDir: () => Promise<string>; busy: () => boolean }): void {
  ipcMain.handle('models:remove', async (_event, id: unknown): Promise<RemovalResult> => {
    if (typeof id !== 'string') {
      return { ok: false, freed: 0, code: 'unknown' };
    }
    if (options.busy()) {
      return { ok: false, freed: 0, code: 'busy' };
    }
    return removePack(await options.getDir(), id);
  });
  ipcMain.handle('models:free-space', async (): Promise<number | null> => freeSpace(await options.getDir()));
}
