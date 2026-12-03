import { FrameRenderer, type FrameState, type MediaProvider, type PlanClip, type RenderPlan } from 'muninn-renderer';
import { fileUrl } from './rpc';

const W = 192;
const H = 108;

function clip(id: string, asset: string): PlanClip {
  return { id, kind: 'photo', asset, assetWidth: 240, assetHeight: 160, startFrame: 0, frames: 100, fit: 'cover', kenBurns: null };
}

/**
 * Draws the real gl-transitions (same renderer as the preview and the export) between two thumbnails into small 2D canvases.
 * One WebGL context is shared by every tile; draws are queued so they never overlap.
 */
export class TransitionPreviewer {
  private readonly canvas: HTMLCanvasElement;
  private readonly renderer: FrameRenderer | null = null;
  private readonly from: PlanClip;
  private readonly to: PlanClip;
  private readonly media: MediaProvider;
  private queue: Promise<unknown> = Promise.resolve();
  private disposed = false;
  private gl: WebGL2RenderingContext | null = null;
  readonly ok: boolean;

  constructor(fromThumb: string, toThumb: string) {
    this.canvas = document.createElement('canvas');
    this.canvas.width = W;
    this.canvas.height = H;
    this.from = clip('a', fromThumb);
    this.to = clip('b', toThumb);
    const images = new Map<string, Promise<ImageBitmap>>();
    this.media = {
      loadImage: (c: PlanClip) => {
        let p = images.get(c.id);
        if (!p) {
          p = (async () => {
            const img = new Image();
            img.crossOrigin = 'anonymous';
            img.src = fileUrl(c.asset);
            await img.decode();
            return createImageBitmap(img, { imageOrientation: 'flipY', premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
          })();
          images.set(c.id, p);
        }
        return p;
      },
      loadMask: async (file: string) => {
        const img = new Image();
        img.crossOrigin = 'anonymous';
        img.src = fileUrl(file);
        await img.decode();
        return createImageBitmap(img, { imageOrientation: 'flipY', premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
      },
      getVideoFrame: () => Promise.reject(new Error('no video')),
      release: () => undefined,
    };
    const gl = this.canvas.getContext('webgl2', { alpha: false, antialias: false, depth: false, stencil: false, preserveDrawingBuffer: true });
    if (!gl) {
      this.ok = false;
      return;
    }
    this.gl = gl;
    const plan: RenderPlan = {
      version: 1,
      filmId: 'preview',
      width: W,
      height: H,
      fps: { num: 25, den: 1 },
      totalFrames: 100,
      duration: 4,
      fadeInFrames: 0,
      fadeOutFrames: 0,
      clips: [this.from, this.to],
      transitions: [],
      titles: [],
    };
    this.renderer = new FrameRenderer(gl, plan);
    this.ok = true;
  }

  /** Draws the transition at `progress` (0..1) into `target`. Resolves when it is on the canvas. */
  draw(name: string, progress: number, target: CanvasRenderingContext2D): Promise<void> {
    const job = this.queue.then(async () => {
      if (this.disposed || !this.renderer) {
        return;
      }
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
      try {
        await this.renderer.renderFrame(state, this.media);
        this.renderer.present();
        target.drawImage(this.canvas, 0, 0, target.canvas.width, target.canvas.height);
      } catch {
        // a transition that fails to compile just stays blank
      }
    });
    this.queue = job.catch(() => undefined);
    return job;
  }

  dispose(): void {
    this.disposed = true;
    // Give the drawing context back at once (after the tile being drawn): the browser keeps only 16, and drops the oldest, maybe the preview's.
    void this.queue.finally(() => {
      if (this.gl && !this.gl.isContextLost()) {
        this.gl.getExtension('WEBGL_lose_context')?.loseContext();
      }
      this.gl = null;
    });
  }
}
