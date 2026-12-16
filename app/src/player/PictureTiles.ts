import { blockPart, containsBlock, missingTiles, tilesFor, visiblePart, MARGIN, type Box, type PhotoInfo, type TileBlock } from '@/lib/photoView';
import { PhotoTiles } from '@/lib/photoTiles';
import { fileUrl } from '@/lib/rpc';
import type { ZoomState } from '@/components/photo/useZoomPan';
import { placeInside } from './placeCanvas';

// The photo of the dialogs where something is marked on it («Borrar objetos», red eyes, the healing brush), zoomed in: a plain picture of the whole photo
// with, over it, the tiles of the part on screen. The canvas moves and scales with the picture, so moving and painting cost nothing; another one is
// painted when the gesture rests or leaves the part, and takes its place once it is complete.

const REST_MS = 90;
/** The same where the processor draws: each step of a gesture takes it about 80 ms, and the photo would be taken for still between one and the next. */
const SOFTWARE_REST_MS = 400;
const TILES_PER_FRAME = 2;

/** A part of the photo that the server made again (an object removed, a retouch), at full size. */
export interface PhotoPatch {
  path: string;
  region: Box;
  /** The part of the picture that goes there (0..1 of it); all of it when absent. */
  source?: Box;
}

export class PictureTiles {
  private info: PhotoInfo | null = null;
  private tiles: PhotoTiles | null = null;
  private patches: readonly PhotoPatch[] = [];
  private readonly images = new Map<string, Promise<ImageBitmap | null>>();
  /** Grows with the patches: what was painted with the ones before is not up to date, but stays until it is painted again. */
  private version = 0;
  private zoom: ZoomState | null = null;
  private shown: { block: TileBlock; canvas: HTMLCanvasElement; version: number } | null = null;
  private making: { block: TileBlock; version: number; stop: () => void } | null = null;
  private rest = 0;
  /** Where there is no graphics card, the photo is being moved or zoomed: only the plain picture shows. */
  private moving = false;
  private raf = 0;
  private readonly queue: (() => void)[] = [];

  constructor(
    private readonly canvases: [HTMLCanvasElement, HTMLCanvasElement],
    private readonly onWaiting: (waiting: boolean) => void,
    private readonly nudge?: (dx: number, dy: number) => void,
    /** Whether the processor draws the window: a second picture over the first one, moved with it, costs it a good part of the frames. */
    private readonly software: () => boolean = () => false,
  ) {}

  /** Another photo, or the same one with other parts made again (what is on screen stays until the new one is painted). */
  setPhoto(path: string | null, patches: readonly PhotoPatch[]): void {
    for (const [file, image] of this.images) {
      if (!patches.some((p) => p.path === file)) {
        this.images.delete(file);
        void image.then((i) => i?.close());
      }
    }
    for (const { path: file } of patches) {
      if (!this.images.has(file)) {
        this.images.set(
          file,
          fetch(fileUrl(file))
            .then(async (r) => createImageBitmap(await r.blob(), { premultiplyAlpha: 'none', colorSpaceConversion: 'none' }))
            .catch(() => null),
        );
      }
    }
    this.patches = patches;
    this.version++;
    if (path !== null && path === this.tiles?.path) {
      this.update();
      return;
    }
    this.clear();
    const tiles = path ? new PhotoTiles(path) : null;
    this.tiles = tiles;
    this.info = null;
    tiles?.info().then(
      (info) => {
        if (this.tiles === tiles) {
          this.info = info;
          this.update();
        }
      },
      () => undefined,
    );
  }

  setZoom(zoom: ZoomState): void {
    const a = this.zoom?.view;
    const b = zoom.view;
    this.zoom = zoom;
    // less than a pixel is the photo being lined up with the screen (`align`), not a gesture
    if (a && !this.moving && (a.scale !== b.scale || Math.abs(a.x - b.x) >= 1 || Math.abs(a.y - b.y) >= 1) && this.software()) {
      this.moving = true;
      this.layer('transform');
      // (tiles that arrive from now on wait for the rest too)
      if (this.shown) {
        this.shown.canvas.style.visibility = 'hidden';
      }
    }
    window.clearTimeout(this.rest);
    this.rest = window.setTimeout(() => {
      this.rest = 0;
      if (this.moving) {
        this.moving = false;
        this.layer('');
        if (this.shown) {
          this.shown.canvas.style.visibility = '';
        }
      }
      this.update();
    }, this.software() ? SOFTWARE_REST_MS : REST_MS);
  }

  /** Moved as a layer of its own, the plain picture is drawn once and not again with each step. */
  private layer(change: string): void {
    const own = this.canvases[0];
    // where two photos share one box (before and after), what moves is that box and not what holds these canvases
    const box = own.closest<HTMLElement>('[data-zoom-box]') ?? own.parentElement;
    if (box) {
      box.style.willChange = change;
    }
  }

  dispose(): void {
    window.clearTimeout(this.rest);
    cancelAnimationFrame(this.raf);
    this.queue.length = 0;
    this.setPhoto(null, []);
  }

  private clear(): void {
    this.stop();
    this.shown = null;
    for (const c of this.canvases) {
      c.style.visibility = 'hidden';
      // gives its memory back
      c.width = c.height = 1;
    }
    this.onWaiting(false);
  }

  private stop(): void {
    const { making } = this;
    this.making = null;
    making?.stop();
  }

  private update(): void {
    const { info, zoom } = this;
    const dpr = window.devicePixelRatio || 1;
    const part = zoom ? visiblePart({ ...zoom, dpr }) : null;
    if (!info || !zoom || !part) {
      return;
    }
    if (this.shown) {
      // the window, and with it the box of the picture, may have another size
      placeInside(this.shown.canvas, blockPart(this.shown.block, info).region, zoom.fitted);
    }
    const density = info.width / (zoom.fitted.w * zoom.view.scale * dpr);
    const x = Math.max(0, part.x - part.w * MARGIN);
    const y = Math.max(0, part.y - part.h * MARGIN);
    const wide = { x, y, w: Math.min(1, part.x + part.w * (1 + MARGIN)) - x, h: Math.min(1, part.y + part.h * (1 + MARGIN)) - y };
    const first = tilesFor(part, density, info);
    const all = tilesFor(wide, density, info);
    if (zoom.view.scale > 1) {
      this.bring(first.level === all.level ? [first, all] : [all]);
    } else {
      // the whole photo is on screen: the picture underneath is enough, and what was brought stays over it
      this.stop();
      this.onWaiting(false);
    }
    this.align(zoom, dpr);
  }

  /** The dialog may have moved without any gesture on the picture (it opens with an animation, and is centred again when its height changes). */
  readonly settle = (): void => {
    if (this.zoom && this.info && !this.rest) {
      this.align(this.zoom, window.devicePixelRatio || 1);
    }
  };

  /** At rest, the pixels of the photo fall on those of the screen: otherwise the browser blends each one with its neighbour. */
  private align({ view, fitted }: ZoomState, dpr: number): void {
    // only when one pixel of the photo takes a whole number of pixels of the screen is there something to line up
    const per = this.info ? (fitted.w * view.scale * dpr) / this.info.width : 0;
    // while it moves there is nothing to line up yet, and the rest that brings the tiles back has to come
    if (!this.nudge || this.moving || per < 0.5 || Math.abs(per - Math.round(per)) > 1e-4) {
      return;
    }
    const box = this.canvases[0].parentElement?.getBoundingClientRect();
    if (!box) {
      return;
    }
    const dx = Math.round(box.left * dpr) / dpr - box.left;
    const dy = Math.round(box.top * dpr) / dpr - box.top;
    if (Math.abs(dx) > 1e-3 || Math.abs(dy) > 1e-3) {
      this.nudge(dx, dy);
      // not a gesture: there is nothing to bring
      window.clearTimeout(this.rest);
      this.rest = 0;
    }
  }

  private bring(steps: TileBlock[]): void {
    const { info, tiles, shown } = this;
    const step = steps[0];
    if (!info || !tiles || !step) {
      this.onWaiting(false);
      return;
    }
    if (shown && shown.version === this.version && containsBlock(shown.block, step)) {
      if (steps.length === 1) {
        this.stop();
      }
      this.bring(steps.slice(1));
      return;
    }
    const last = steps[steps.length - 1] as TileBlock;
    if (this.making && this.making.version === this.version && (containsBlock(this.making.block, last) || (steps.length > 1 && containsBlock(this.making.block, step) && containsBlock(last, this.making.block)))) {
      return;
    }
    this.stop();
    const { version, patches } = this;
    const part = blockPart(step, info);
    const canvas = shown?.canvas === this.canvases[0] ? this.canvases[1] : this.canvases[0];
    const ctx = canvas.getContext('2d', { alpha: false });
    if (!ctx) {
      return;
    }
    canvas.style.visibility = 'hidden';
    canvas.width = part.width;
    canvas.height = part.height;
    const had = shown && shown.version === this.version && shown.block.level === step.level ? shown : null;
    if (had) {
      const from = blockPart(had.block, info);
      ctx.drawImage(had.canvas, from.x - part.x, from.y - part.y);
    }
    const wanted = missingTiles(step, had?.block ?? null);
    let left = wanted.length;
    let stopped = false;
    const finish = async (): Promise<void> => {
      const k = 2 ** step.level;
      for (const patch of patches) {
        const image = (await this.images.get(patch.path)) ?? null;
        if (stopped) {
          return;
        }
        if (image) {
          const from = patch.source ?? { x: 0, y: 0, w: 1, h: 1 };
          ctx.drawImage(image, from.x * image.width, from.y * image.height, from.w * image.width, from.h * image.height, (patch.region.x * info.width) / k - part.x, (patch.region.y * info.height) / k - part.y, (patch.region.w * info.width) / k, (patch.region.h * info.height) / k);
        }
      }
      placeInside(canvas, part.region, this.zoom?.fitted ?? { w: 1, h: 1 });
      canvas.style.visibility = this.moving ? 'hidden' : '';
      if (shown) {
        shown.canvas.style.visibility = 'hidden';
      }
      this.shown = { block: step, canvas, version };
      this.making = null;
      this.bring(steps.slice(1));
      this.settle();
    };
    const load = tiles.load(step.level, wanted, false, (image, c, r) =>
      this.enqueue(() => {
        if (!stopped) {
          ctx.drawImage(image, c * info.tile - part.x, r * info.tile - part.y);
          if (--left === 0) {
            void finish();
          }
        }
        image.close();
      }),
    );
    this.making = {
      block: step,
      version,
      stop: () => {
        stopped = true;
        load.stop();
      },
    };
    if (steps.length > 1 || !had) {
      this.onWaiting(true);
    }
    load.done.catch(() => {
      if (!stopped) {
        // the reduced photo stays on screen
        this.stop();
        this.onWaiting(false);
      }
    });
  }

  private enqueue(work: () => void): void {
    this.queue.push(work);
    if (!this.raf) {
      const turn = (): void => {
        this.queue.splice(0, TILES_PER_FRAME).forEach((w) => w());
        this.raf = this.queue.length > 0 ? requestAnimationFrame(turn) : 0;
      };
      this.raf = requestAnimationFrame(turn);
    }
  }
}
