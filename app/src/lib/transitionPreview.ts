import { FrameRenderer, warmUp, warmUpTransition, type FrameState, type MediaProvider, type PlanClip, type RenderPlan } from 'muninn-renderer';
import { canDrawTiles, develop, inTurn, keepTile, keptTile } from './lookPreview';
import { fileUrl } from './rpc';

const W = 192;
const H = 108;
/** How many shaders are given to the driver before their turn. */
const AHEAD = 3;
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
 * Draws the real gl-transitions (same renderer as the preview and the export) between two thumbnails into small 2D canvases. They are drawn one at
 * a time on the context of the small pictures (see `lookPreview.ts`), whose shaders stay compiled, and the tiles at rest are kept: opening the list
 * of another scene compiles nothing, and coming back to this one shows it at once.
 */
export class TransitionPreviewer {
  private readonly from: PlanClip;
  private readonly to: PlanClip;
  private readonly media: MediaProvider;
  private readonly images = new Map<string, Promise<ImageBitmap>>();
  private renderer: { gl: WebGL2RenderingContext; draw: FrameRenderer } | null = null;
  private disposed = false;
  /** The tiles at rest that have not been drawn yet. */
  private readonly waiting: string[] = [];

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
    if (moving && this.waiting.length > 0) {
      // the tiles that are still grey go first: the moving one took every other turn
      return;
    }
    if (rest && this.paintKept(name, target)) {
      return;
    }
    const mine = ++drawing;
    newest.set(target, mine);
    const wanted = (): boolean => !this.disposed && newest.get(target) === mine && target.canvas.isConnected;
    if (rest) {
      this.waiting.push(name);
    }
    await inTurn('now', wanted, async (room) => {
      if (this.renderer?.gl !== room.gl) {
        await warmUp(room.gl);
        const plan: RenderPlan = { version: 1, filmId: 'preview', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 100, duration: 4, fadeInFrames: 0, fadeOutFrames: 0, clips: [this.from, this.to], transitions: [], titles: [] };
        this.renderer = { gl: room.gl, draw: new FrameRenderer(room.gl, plan) };
      }
      const draw = this.renderer.draw;
      if (rest) {
        // the shaders of the next tiles compile while this one is drawn
        const at = this.waiting.indexOf(name);
        this.waiting.slice(at + 1, at + 1 + AHEAD).forEach((next) => void warmUpTransition(room.gl, next));
      }
      await warmUpTransition(room.gl, name);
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
      const picture = await develop(room, draw, W, H);
      const key = rest ? this.key(name) : null;
      if (wanted()) {
        target.drawImage(key === null ? picture : keepTile(key, picture), 0, 0, target.canvas.width, target.canvas.height);
      }
      return true;
    });
    if (rest) {
      this.waiting.splice(this.waiting.indexOf(name), 1);
    }
    if (this.disposed) {
      this.free();
    }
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
