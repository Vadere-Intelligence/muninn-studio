import { FrameRenderer, describeFrame, type MediaProvider, type PlanClip, type RenderPlan } from 'muninn-renderer';
import { fileUrl } from '@/lib/rpc';

export interface PlayerStats {
  /** Frames drawn per second of wall-clock while playing (target: the film's frame rate). */
  fps: number;
  dropped: number;
  framesDrawn: number;
}

interface VideoSlot {
  el: HTMLVideoElement;
  ready: Promise<void>;
}

/** Decodes the proxies of the plan: photos as bitmaps, videos as <video> elements that play along with the clock. */
class PreviewMedia implements MediaProvider {
  private readonly images = new Map<string, Promise<ImageBitmap>>();
  private readonly videos = new Map<string, VideoSlot>();
  playing = false;

  constructor(private readonly fps: number) {}

  loadImage(clip: PlanClip): Promise<ImageBitmap> {
    let p = this.images.get(clip.id);
    if (!p) {
      p = (async () => {
        const img = new Image();
        img.crossOrigin = 'anonymous';
        img.src = fileUrl(clip.asset);
        await img.decode();
        // flipY is baked in here: UNPACK_FLIP_Y_WEBGL is ignored for ImageBitmap sources (same as the export).
        return createImageBitmap(img, { imageOrientation: 'flipY', premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
      })();
      this.images.set(clip.id, p);
    }
    return p;
  }

  async getVideoFrame(): Promise<{ data: Uint8Array; width: number; height: number }> {
    throw new Error('Live preview uses getVideoSource');
  }

  private slot(clip: PlanClip): VideoSlot {
    let s = this.videos.get(clip.id);
    if (!s) {
      const el = document.createElement('video');
      el.crossOrigin = 'anonymous';
      el.muted = true;
      el.playsInline = true;
      el.preload = 'auto';
      el.src = fileUrl(clip.asset);
      const ready = new Promise<void>((resolve, reject) => {
        el.addEventListener('loadeddata', () => resolve(), { once: true });
        el.addEventListener('error', () => reject(new Error(`Cannot play ${clip.asset}`)), { once: true });
      });
      s = { el, ready };
      this.videos.set(clip.id, s);
    }
    return s;
  }

  async getVideoSource(clip: PlanClip, localFrame: number): Promise<{ source: TexImageSource; width: number; height: number }> {
    const { el, ready } = this.slot(clip);
    await ready;
    const wanted = Math.min(localFrame / this.fps, Math.max(0, el.duration - 0.04));
    if (this.playing) {
      if (Math.abs(el.currentTime - wanted) > 0.25) {
        await this.seek(el, wanted);
      }
      if (el.paused) {
        void el.play().catch(() => undefined);
      }
    } else {
      if (!el.paused) {
        el.pause();
      }
      if (Math.abs(el.currentTime - wanted) > 0.5 / this.fps) {
        await this.seek(el, wanted);
      }
    }
    return { source: el, width: el.videoWidth, height: el.videoHeight };
  }

  private seek(el: HTMLVideoElement, t: number): Promise<void> {
    return new Promise((resolve) => {
      const done = (): void => {
        el.removeEventListener('seeked', done);
        resolve();
      };
      el.addEventListener('seeked', done);
      el.currentTime = t;
      window.setTimeout(done, 400);
    });
  }

  prefetch(clips: PlanClip[]): void {
    for (const c of clips) {
      if (c.kind === 'photo') {
        void this.loadImage(c).catch(() => undefined);
      } else if (c.kind === 'video') {
        void this.slot(c).ready.catch(() => undefined);
      }
    }
  }

  pauseAll(): void {
    for (const { el } of this.videos.values()) {
      el.pause();
    }
  }

  release(clip: PlanClip): void {
    const v = this.videos.get(clip.id);
    if (v) {
      v.el.pause();
      v.el.removeAttribute('src');
      v.el.load();
      this.videos.delete(clip.id);
    }
    const img = this.images.get(clip.id);
    if (img) {
      void img.then((b) => b.close()).catch(() => undefined);
      this.images.delete(clip.id);
    }
  }

  dispose(): void {
    for (const clip of [...this.images.keys(), ...this.videos.keys()]) {
      this.release({ id: clip } as PlanClip);
    }
  }
}

export interface PlayerEvents {
  /** Called on every animation frame while the player is alive. */
  onTick(time: number, playing: boolean): void;
  /** Called after a frame was drawn (use it to read the canvas, e.g. for the glow). */
  onFrame?(frame: number): void;
}

/**
 * Real-time preview: the same FrameRenderer as the export draws into a canvas; the audio element is the clock while playing.
 */
export class Player {
  readonly duration: number;
  readonly fps: number;
  readonly totalFrames: number;
  stats: PlayerStats = { fps: 0, dropped: 0, framesDrawn: 0 };

  private readonly gl: WebGL2RenderingContext;
  private readonly renderer: FrameRenderer;
  private readonly media: PreviewMedia;
  private audio: HTMLAudioElement | null;
  private audioPath: string | null;
  private playing = false;
  private time = 0;
  private wallStart = 0;
  private wallOffset = 0;
  private lastFrame = -1;
  private rendering = false;
  private disposed = false;
  private raf = 0;
  private windowStart = 0;
  private windowFrames = 0;
  private lastRetain = 0;
  private forced = false;
  private forcedRetain = false;

  constructor(
    private readonly canvas: HTMLCanvasElement,
    private readonly plan: RenderPlan,
    audioPath: string | null,
    private readonly events: PlayerEvents,
  ) {
    this.fps = plan.fps.num / plan.fps.den;
    this.totalFrames = plan.totalFrames;
    this.duration = plan.totalFrames / this.fps;
    canvas.width = plan.width;
    canvas.height = plan.height;
    const gl = canvas.getContext('webgl2', { alpha: false, antialias: false, depth: false, stencil: false, preserveDrawingBuffer: false, powerPreference: 'high-performance' });
    if (!gl) {
      throw new Error('WebGL2 is not available');
    }
    this.gl = gl;
    this.renderer = new FrameRenderer(gl, plan);
    this.media = new PreviewMedia(this.fps);
    this.audioPath = audioPath;
    this.audio = audioPath ? new Audio() : null;
    if (this.audio && audioPath) {
      this.audio.src = fileUrl(audioPath);
      this.audio.preload = 'auto';
      this.audio.addEventListener('ended', () => this.pause());
    }
    this.raf = requestAnimationFrame(this.tick);
    this.forced = true;
  }

  private meanBrightness(el: HTMLVideoElement): number {
    const c = document.createElement('canvas');
    c.width = 16;
    c.height = 9;
    const ctx = c.getContext('2d');
    if (!ctx) {
      return -1;
    }
    ctx.drawImage(el, 0, 0, 16, 9);
    const d = ctx.getImageData(0, 0, 16, 9).data;
    let sum = 0;
    for (let i = 0; i < d.length; i += 4) {
      sum += d[i] ?? 0;
    }
    return Math.round(sum / (d.length / 4));
  }

  /** Internal state for the review script. */
  debugState(): unknown {
    const media = this.media as unknown as { videos: Map<string, VideoSlot> };
    return {
      rendering: this.rendering,
      lastFrame: this.lastFrame,
      forced: this.forced,
      videos: [...media.videos.entries()].map(([id, v]) => ({ id, ready: v.el.readyState, net: v.el.networkState, t: v.el.currentTime, err: v.el.error?.message ?? null, paused: v.el.paused, mean: this.meanBrightness(v.el), src: v.el.src.slice(-30) })),
    };
  }

  /** Live preview of a look being edited (a slider on the move): replaces the plan's looks until the next plan. */
  setLookOverrides(overrides: Parameters<FrameRenderer['setLookOverrides']>[0]): void {
    this.renderer.setLookOverrides(overrides);
    this.forced = true;
  }

  /** Hold to compare: false shows the photos without any look. */
  setLooksEnabled(on: boolean): void {
    this.renderer.setLooksEnabled(on);
    this.forced = true;
  }

  /** Redraws the current frame after the plan's texts were changed in place (live editing while dragging). */
  refreshTexts(): void {
    this.renderer.invalidateText();
    this.forced = true;
  }

  /** Redraws the current frame after the plan's overlays were changed in place (live editing while dragging). */
  refreshOverlays(): void {
    this.forced = true;
  }

  get isPlaying(): boolean {
    return this.playing;
  }

  get currentTime(): number {
    return this.time;
  }

  play(): void {
    if (this.playing) {
      return;
    }
    if (this.time >= this.duration - 0.05) {
      this.seek(0);
    }
    this.playing = true;
    this.media.playing = true;
    this.wallStart = performance.now();
    this.wallOffset = this.time;
    this.windowStart = performance.now();
    this.windowFrames = 0;
    if (this.audio) {
      this.audio.currentTime = this.time;
      void this.audio.play().catch(() => undefined);
    }
  }

  /** Swaps the soundtrack without stopping: same playhead, keeps playing when it was playing. */
  setAudio(audioPath: string | null): void {
    if (this.disposed || audioPath === this.audioPath) {
      return;
    }
    this.audioPath = audioPath;
    const wasPlaying = this.playing;
    const t = this.time;
    if (this.audio) {
      this.audio.pause();
      this.audio.removeAttribute('src');
      this.audio.load();
      this.audio = null;
    }
    if (!audioPath) {
      return;
    }
    const next = new Audio();
    next.src = fileUrl(audioPath);
    next.preload = 'auto';
    next.addEventListener('ended', () => this.pause());
    this.audio = next;
    const start = (): void => {
      if (this.audio !== next) {
        return;
      }
      next.currentTime = Math.min(t, next.duration || t);
      if (wasPlaying && this.playing) {
        void next.play().catch(() => undefined);
      }
    };
    next.addEventListener('loadedmetadata', start, { once: true });
  }

  pause(): void {
    if (!this.playing) {
      return;
    }
    this.playing = false;
    this.media.playing = false;
    this.audio?.pause();
    this.media.pauseAll();
    this.forced = true;
  }

  toggle(): void {
    if (this.playing) {
      this.pause();
    } else {
      this.play();
    }
  }

  seek(seconds: number): void {
    const t = Math.min(Math.max(0, seconds), this.duration - 1 / this.fps);
    this.time = t;
    this.forcedRetain = true;
    this.wallStart = performance.now();
    this.wallOffset = t;
    if (this.audio) {
      this.audio.currentTime = t;
    }
    this.forced = true;
  }

  dispose(): void {
    this.disposed = true;
    cancelAnimationFrame(this.raf);
    this.audio?.pause();
    if (this.audio) {
      this.audio.removeAttribute('src');
      this.audio.load();
    }
    this.media.dispose();
    this.gl.getExtension('WEBGL_lose_context')?.loseContext();
  }

  private clock(): number {
    if (!this.playing) {
      return this.time;
    }
    if (this.audio && !this.audio.paused && this.audio.readyState >= 2) {
      return this.audio.currentTime;
    }
    return this.wallOffset + (performance.now() - this.wallStart) / 1000;
  }

  private readonly tick = (): void => {
    if (this.disposed) {
      return;
    }
    this.raf = requestAnimationFrame(this.tick);
    if (this.playing) {
      this.time = Math.min(this.clock(), this.duration);
      if (this.time >= this.duration - 1 / this.fps) {
        this.pause();
      }
    }
    const frame = Math.min(this.totalFrames - 1, Math.max(0, Math.floor(this.time * this.fps)));
    if ((frame !== this.lastFrame || this.forced) && !this.rendering) {
      this.forced = false;
      if (this.playing && this.lastFrame >= 0 && frame > this.lastFrame + 1) {
        this.stats.dropped += frame - this.lastFrame - 1;
      }
      void this.draw(frame);
    }
    this.events.onTick(this.time, this.playing);
  };

  private async draw(frame: number): Promise<void> {
    this.rendering = true;
    try {
      await this.renderer.renderFrame(describeFrame(this.plan, frame), this.media);
      this.renderer.present();
      this.lastFrame = frame;
      const now0 = performance.now();
      if (this.forcedRetain || now0 - this.lastRetain > 1500) {
        this.forcedRetain = false;
        this.lastRetain = now0;
        const from = frame - Math.round(this.fps);
        const to = frame + Math.round(this.fps * 4);
        this.renderer.retainOnly(new Set(this.plan.clips.filter((c) => c.startFrame + c.frames > from && c.startFrame < to).map((c) => c.id)), this.media);
      }
      this.events.onFrame?.(frame);
      this.stats.framesDrawn++;
      if (this.playing) {
        this.windowFrames++;
        const now = performance.now();
        if (now - this.windowStart >= 1000) {
          this.stats.fps = (this.windowFrames * 1000) / (now - this.windowStart);
          this.windowStart = now;
          this.windowFrames = 0;
        }
      }
    } catch (e) {
      if (!this.disposed) {
        console.error('Preview frame failed', e);
      }
      this.lastFrame = frame;
    } finally {
      this.rendering = false;
    }
  }
}
