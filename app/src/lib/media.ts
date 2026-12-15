import { createLimiter } from './limit';
import { rpc } from './rpc';

/** Thumbnails are made by the server one ffmpeg or decode at a time per request: a few at once, newest first, so scrolling a long list stays fast. */
const limit = createLimiter(6);

const cache = new Map<string, Promise<string>>();
/** The ones already made: a cell that comes back to the screen shows its picture at once, not a frame later. */
const made = new Map<string, string>();

/** The thumbnail when it is already known (null: ask `thumbnail` for it). */
export function thumbnailNow(path: string, size = 240, at = 0): string | null {
  return made.get(`${path}|${size}|${at}`) ?? null;
}

/** Cached JPEG thumbnail of a photo or video (path in the app cache). */
export function thumbnail(path: string, size = 240, at = 0): Promise<string> {
  const key = `${path}|${size}|${at}`;
  let p = cache.get(key);
  if (!p) {
    p = limit(() => rpc<{ path: string }>('media.thumbnail', { path, size, at }).promise).then((r) => r.path);
    cache.set(key, p);
    p.then((file) => made.set(key, file), () => cache.delete(key));
  }
  return p;
}

export interface FolderListing {
  photos: string[];
  videos: string[];
}

export function listFolder(folder: string): Promise<FolderListing> {
  return rpc<FolderListing>('media.list', { folder }).promise;
}

/** Picks `count` items spread evenly over the list (so a mosaic shows the whole folder, not only its first photos). */
export function spread<T>(items: T[], count: number): T[] {
  if (items.length <= count) {
    return items;
  }
  return Array.from({ length: count }, (_, i) => items[Math.floor((i * items.length) / count)] as T);
}

/** Runs `worker` over `items` with a small concurrency; results arrive through `onResult` as they finish. */
export async function runPool<T>(items: T[], concurrency: number, worker: (item: T, index: number) => Promise<void>, isCancelled: () => boolean): Promise<void> {
  let next = 0;
  const run = async (): Promise<void> => {
    while (next < items.length && !isCancelled()) {
      const i = next++;
      try {
        await worker(items[i] as T, i);
      } catch {
        // a thumbnail that fails is simply left out
      }
    }
  };
  await Promise.all(Array.from({ length: concurrency }, run));
}
