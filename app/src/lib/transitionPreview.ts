import { FrameRenderer, warmUp, warmUpTransition, type FrameState, type MediaProvider, type PlanClip, type RenderPlan } from 'muninn-renderer';
import { canDrawTiles, develop, inTurn, keepTile, keptTile, TileStrip, type Studio } from './lookPreview';
import { fileUrl } from './rpc';

const W = 192;
const H = 108;
/** Where a tile that is not moving rests: half way, so both photos are seen. */
export const REST = 0.5;

function clip(id: string, asset: string): PlanClip {
  return { id, kind: 'photo', asset, assetWidth: 240, assetHeight: 160, startFrame: 0, frames: 100, fit: 'cover', kenBurns: null };
}

async function bitmap(file: string): Promise<ImageBitmap> {
  const img = new Image();
  img.crossOrigin = 'anonymous';
  img.src = fileUrl(file);
  await img.decode();
  return createImageBitmap(img, { imageOrientation: 'flipY', premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
}

/** The newest drawing asked for each canvas: a frame of the moving tile that comes late must not land on the tile at rest. */
const newest = new WeakMap<CanvasRenderingContext2D, number>();
let drawing = 0;

/**
 * Draws the real gl-transitions (same renderer as the preview and the export) between two thumbnails into small 2D canvases. They are drawn a few at a
 * time on the context of the small pictures (see `lookPreview.ts`), whose shaders stay compiled, and the tiles at rest are kept: opening the list of
 * another scene compiles nothing, and coming back to this one shows it at once.
 */
export class TransitionPreviewer {
  private readonly from: PlanClip;
  private readonly to: PlanClip;
  private readonly media: MediaProvider;
  private readonly images = new Map<string, Promise<ImageBitmap>>();
  private renderer: { gl: WebGL2RenderingContext; draw: FrameRenderer } | null = null;
  private disposed = false;
  /** The tiles at rest, several at a time. */
  private readonly strip = new TileStrip<string>(
    W,
    H,
    async (room, names, next) => {
      await Promise.all([warmUp(room.gl), ...names.map((name) => warmUpTransition(room.gl, name))]);
      // the shaders of the next tiles compile while these are drawn (not before: all at once, the first one waited for the rest)
      next.forEach((name) => void warmUpTransition(room.gl, name));
    },
    (room, name) => this.render(room, name, REST),
    true,
  );

  constructor(fromThumb: string, toThumb: string) {
    this.from = clip('a', fromThumb);
    this.to = clip('b', toThumb);
    this.media = {
      loadImage: (c: PlanClip) => {
        let p = this.images.get(c.id);
        if (!p) {
          p = bitmap(c.asset);
          this.images.set(c.id, p);
        }
        return p;
      },
      loadMask: bitmap,
      getVideoFrame: () => Promise.reject(new Error('no video')),
      release: () => undefined,
    };
  }

  get ok(): boolean {
    return canDrawTiles();
  }

  private key(name: string): string | null {
    // an imported transition can change its code
    return name.startsWith('user:') ? null : JSON.stringify(['transition', this.from.asset, this.to.asset, name]);
  }

  /** Paints a tile at rest that was drawn before; false when it has to be drawn. */
  paintKept(name: string, target: CanvasRenderingContext2D): boolean {
    const key = this.key(name);
    const kept = key === null ? undefined : keptTile(key);
    if (!kept) {
      return false;
    }
    newest.set(target, ++drawing);
    target.drawImage(kept, 0, 0, target.canvas.width, target.canvas.height);
    return true;
  }

  /** Draws the transition at `progress` (0..1) into `target`; one that is `moving` gives way to the tiles that wait. Resolves when it is on the canvas. */
  async draw(name: string, progress: number, target: CanvasRenderingContext2D, moving = false): Promise<void> {
    const rest = !moving && progress === REST;
    if (moving && this.strip.left > 0) {
      // the tiles that are still grey go first: the moving one took every other turn
      return;
    }
    if (rest && this.paintKept(name, target)) {
      return;
    }
    const mine = ++drawing;
    newest.set(target, mine);
    const wanted = (): boolean => !this.disposed && newest.get(target) === mine && target.canvas.isConnected;
    const put = (from: HTMLCanvasElement, x = 0): void => target.drawImage(from, x, 0, W, H, 0, 0, target.canvas.width, target.canvas.height);
    if (rest) {
      const key = this.key(name);
      await this.strip.draw(name, wanted, (from, x) => (key === null ? put(from, x) : put(keepTile(key, from, x, W))));
    } else {
      await inTurn('now', wanted, async (room) => {
        await warmUp(room.gl);
        await warmUpTransition(room.gl, name);
        const picture = await develop(room, await this.render(room, name, progress), W, H);
        if (wanted()) {
          put(picture);
        }
        return true;
      });
    }
    if (this.disposed) {
      this.free();
    }
  }

  /** Draws the transition at `progress`, with its shaders already compiled. */
  private async render(room: Studio, name: string, progress: number): Promise<FrameRenderer> {
    if (this.renderer?.gl !== room.gl) {
      const plan: RenderPlan = { version: 1, filmId: 'preview', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 100, duration: 4, fadeInFrames: 0, fadeOutFrames: 0, clips: [this.from, this.to], transitions: [], titles: [] };
      this.renderer = { gl: room.gl, draw: new FrameRenderer(room.gl, plan) };
    }
    const { draw } = this.renderer;
    const state: FrameState = {
      frame: 0,
      layers: [
        { clip: this.from, localFrame: 0 },
        { clip: this.to, localFrame: 0 },
      ],
      transition: { fromClip: 'a', toClip: 'b', startFrame: 0, frames: 25, name, params: {} },
      progress: Math.min(0.999, Math.max(0.001, progress)),
      fade: 1,
      title: null,
      texts: [],
    };
    await draw.renderFrame(state, this.media);
    return draw;
  }

  private free(): void {
    this.renderer?.draw.dispose();
    this.renderer = null;
    this.images.forEach((image) => void image.then((b) => b.close()).catch(() => undefined));
    this.images.clear();
  }

  dispose(): void {
    this.disposed = true;
    this.free();
  }
}
