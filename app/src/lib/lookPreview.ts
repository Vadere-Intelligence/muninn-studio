import { FrameRenderer, type FrameState, type Look, type MediaProvider, type PlanClip, type RenderPlan } from 'muninn-renderer';
import { fileUrl } from './rpc';

/**
 * Draws one thumbnail with different looks (the real renderer, so a tile shows what the film will show) into small 2D canvases.
 * One WebGL context for all the tiles; draws are queued so they never overlap.
 */
export class LookPreviewer {
  private readonly canvas: HTMLCanvasElement;
  private renderer: FrameRenderer | null = null;
  private readonly clip: PlanClip;
  private readonly media: MediaProvider;
  private queue: Promise<unknown> = Promise.resolve();
  private disposed = false;
  private gl: WebGL2RenderingContext | null = null;

  constructor(thumb: string, private readonly luts: RenderPlan['luts'] = null, private readonly W = 168, private readonly H = 94) {
    this.canvas = document.createElement('canvas');
    this.canvas.width = W;
    this.canvas.height = H;
    this.clip = { id: 'a', kind: 'photo', asset: thumb, assetWidth: 240, assetHeight: 160, startFrame: 0, frames: 100, fit: 'cover', kenBurns: null };
    let image: Promise<ImageBitmap> | null = null;
    this.media = {
      loadImage: () => {
        image ??= (async () => {
          const img = new Image();
          img.crossOrigin = 'anonymous';
          img.src = fileUrl(thumb);
          await img.decode();
          return createImageBitmap(img, { imageOrientation: 'flipY', premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
        })();
        return image;
      },
      getVideoFrame: () => Promise.reject(new Error('no video')),
      release: () => undefined,
    };
  }

  private ensure(): FrameRenderer | null {
    if (this.renderer) {
      return this.renderer;
    }
    const gl = this.canvas.getContext('webgl2', { alpha: false, antialias: false, depth: false, stencil: false, preserveDrawingBuffer: true });
    if (!gl) {
      return null;
    }
    this.gl = gl;
    const plan: RenderPlan = { version: 1, filmId: 'look-preview', width: this.W, height: this.H, fps: { num: 25, den: 1 }, totalFrames: 100, duration: 4, fadeInFrames: 0, fadeOutFrames: 0, clips: [this.clip], transitions: [], titles: [], luts: this.luts };
    this.renderer = new FrameRenderer(gl, plan);
    return this.renderer;
  }

  /** Draws the thumbnail with `look` (and, under it, the film-wide `film` look) into `target`. Resolves when it is on the canvas. */
  draw(look: Look | null, target: CanvasRenderingContext2D, view?: { maskOverlay?: string | null; split?: number | null }, film: Look | null = null): Promise<void> {
    const job = this.queue.then(async () => {
      if (this.disposed) {
        return;
      }
      const renderer = this.ensure();
      if (!renderer) {
        return;
      }
      renderer.setLookOverrides({ film, clips: { a: look } });
      renderer.setDevelopView(view ?? {});
      const state: FrameState = { frame: 0, layers: [{ clip: this.clip, localFrame: 12 }], transition: null, progress: 0, fade: 1, title: null, texts: [] };
      try {
        await renderer.renderFrame(state, this.media);
        renderer.present();
        target.drawImage(this.canvas, 0, 0, target.canvas.width, target.canvas.height);
      } catch {
        // a tile that fails just stays blank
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
