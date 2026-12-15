import { fileUrl, rpc, type CallHandle } from './rpc';
import type { PhotoInfo, TileBlock } from './photoView';

interface TilesReply extends PhotoInfo {
  files: string[];
}

/** Tiles read and decoded at a time: the browser does it away from the page, but every one that arrives is a little work in it. */
const AT_ONCE = 4;

/** The tiles of one photo, made and kept by the server (`photo.tiles`). */
export class PhotoTiles {
  private infoOnce: Promise<PhotoInfo> | null = null;
  private readonly files = new Map<string, string>();

  constructor(
    readonly path: string,
    /** The photo with what Muninn changes in it (`preview.detail` gives its name); null: as it is in the file. */
    readonly edit: string | null = null,
  ) {}

  info(): Promise<PhotoInfo> {
    this.infoOnce ??= rpc<TilesReply>('photo.tiles', { path: this.path, edit: this.edit }).promise;
    this.infoOnce.catch(() => (this.infoOnce = null));
    return this.infoOnce;
  }

  /**
   * Hands over the tiles one by one as they are decoded (rows turned over when `flip`). Resolves when all were given; `stop` ends it at once, also on
   * the server, and the tiles on their way are thrown away.
   */
  load(level: TileBlock['level'], tiles: [number, number][], flip: boolean, give: (image: ImageBitmap, col: number, row: number) => void): { done: Promise<boolean>; stop: () => void } {
    let stopped = false;
    let call: CallHandle<TilesReply> | null = null;
    const abort = new AbortController();
    const key = (c: number, r: number): string => `${level}-${c}-${r}`;
    const run = async (): Promise<boolean> => {
      const unknown = tiles.filter(([c, r]) => !this.files.has(key(c, r)));
      if (unknown.length > 0) {
        call = rpc<TilesReply>('photo.tiles', { path: this.path, edit: this.edit, level, tiles: unknown });
        const { files } = await call.promise;
        call = null;
        unknown.forEach(([c, r], i) => this.files.set(key(c, r), files[i] as string));
      }
      let next = 0;
      const worker = async (): Promise<void> => {
        while (!stopped && next < tiles.length) {
          const [c, r] = tiles[next++] as [number, number];
          const reply = await fetch(fileUrl(this.files.get(key(c, r)) as string), { signal: abort.signal });
          if (!reply.ok) {
            // the cache was cleaned meanwhile: asked for again the next time
            this.files.clear();
            throw new Error(`tile ${key(c, r)}: ${reply.status}`);
          }
          const image = await createImageBitmap(await reply.blob(), { imageOrientation: flip ? 'flipY' : 'none', premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
          if (stopped) {
            image.close();
            return;
          }
          give(image, c, r);
        }
      };
      await Promise.all(Array.from({ length: Math.min(AT_ONCE, tiles.length) }, worker));
      return !stopped;
    };
    const done = run().catch((e: unknown) => {
      if (stopped) {
        return false;
      }
      stopped = true;
      throw e;
    });
    return {
      done,
      stop: () => {
        stopped = true;
        abort.abort();
        call?.cancel();
      },
    };
  }
}
