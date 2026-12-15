import { FrameRenderer, type FrameState, type MediaProvider, type PlanClip, type RenderPlan } from 'muninn-renderer';
import { drawInStudio } from './lookPreview';
import { fileUrl } from './rpc';

const W = 192;
const H = 108;
/** The moment of the transition a tile shows while nobody points at it. */
export const REST = 0.5;

function clip(id: string, asset: string): PlanClip {
  return { id, kind: 'photo', asset, assetWidth: 240, assetHeight: 160, startFrame: 0, frames: 100, fit: 'cover', kenBurns: null };
}

async function picture(asset: string): Promise<ImageBitmap> {
  const img = new Image();
  img.crossOrigin = 'anonymous';
  img.src = fileUrl(asset);
  await img.decode();
  return createImageBitmap(img, { imageOrientation: 'flipY', premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
}

/**
 * Draws the real gl-transitions (same renderer as the preview and the export) between two thumbnails into small 2D canvases. It shares the context, the
 * compiled shaders and the queue of the looks (`lookPreview.ts`), and the tiles at rest are kept: choosing another cut opened a context of its own,
 * compiled everything again and drew every tile without waiting for the card, which stopped the whole window.
 */
export class TransitionPreviewer {
  private readonly from: PlanClip;
  private readonly to: PlanClip;
  private readonly media: MediaProvider;
  private readonly images = new Map<string, Promise<ImageBitmap>>();
  private renderer: { gl: WebGL2RenderingContext; draw: FrameRenderer } | null = null;
  private disposed = false;

  constructor(
    private readonly fromThumb: string,
    private readonly toThumb: string,
  ) {
    this.from = clip('a', fromThumb);
    this.to = clip('b', toThumb);
    this.media = {
      loadImage: (c: PlanClip) => {
        let p = this.images.get(c.id);
        if (!p) {
          p = picture(c.asset);
          this.images.set(c.id, p);
          p.catch(() => this.images.delete(c.id));
        }
        return p;
      },
      loadMask: picture,
      getVideoFrame: () => Promise.reject(new Error('no video')),
      release: () => undefined,
    };
  }

  private renderWith(gl: WebGL2RenderingContext): FrameRenderer {
    if (this.renderer?.gl !== gl) {
      const plan: RenderPlan = { version: 1, filmId: 'preview', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: 100, duration: 4, fadeInFrames: 0, fadeOutFrames: 0, clips: [this.from, this.to], transitions: [], titles: [] };
      this.renderer = { gl, draw: new FrameRenderer(gl, plan) };
    }
    return this.renderer.draw;
  }

  /** Draws the transition at `progress` (0..1) into `target`. Resolves with whether it is on the canvas. */
  draw(name: string, progress: number, target: CanvasRenderingContext2D): Promise<boolean> {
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
    return drawInStudio({
      width: W,
      height: H,
      // an imported transition can change under the same name: it is not kept
      key: progress === REST && !name.startsWith('user:') ? JSON.stringify(['transition', this.fromThumb, this.toThumb, name]) : null,
      wanted: () => !this.disposed && target.canvas.isConnected,
      render: async (gl) => {
        const draw = this.renderWith(gl);
        await draw.renderFrame(state, this.media);
        return draw;
      },
      put: (from) => target.drawImage(from, 0, 0, target.canvas.width, target.canvas.height),
    });
  }

  dispose(): void {
    this.disposed = true;
    this.renderer?.draw.dispose();
    this.renderer = null;
    for (const image of this.images.values()) {
      void image.then((b) => b.close()).catch(() => undefined);
    }
    this.images.clear();
  }
}
