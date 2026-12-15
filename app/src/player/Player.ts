import { FrameRenderer, describeFrame, type MediaProvider, type PlanClip, type RenderPlan } from 'muninn-renderer';
import { t } from '@/lib/i18n';
import { fileUrl } from '@/lib/rpc';
import { frameAtTime } from './frames';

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

/** A video that has not shown its first frame after this long is given up (and tried again on the next frame that needs it). */
const VIDEO_READY_TIMEOUT_MS = 8000;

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
      // A failure (the proxy not written yet, a slow disk) is not remembered: the next frame that needs the photo tries again.
      const mine = p;
      p.catch(() => {
        if (this.images.get(clip.id) === mine) {
          this.images.delete(clip.id);
        }
      });
      this.images.set(clip.id, p);
    }
    return p;
  }

  async loadMask(file: string): Promise<ImageBitmap> {
    const img = new Image();
    img.crossOrigin = 'anonymous';
    img.src = fileUrl(file);
    await img.decode();
    return createImageBitmap(img, { imageOrientation: 'flipY', premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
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
        const timer = window.setTimeout(() => reject(new Error(t('editor.player.videoTimeout', { file: clip.asset }))), VIDEO_READY_TIMEOUT_MS);
        el.addEventListener(
          'loadeddata',
          () => {
            window.clearTimeout(timer);
            resolve();
          },
          { once: true },
        );
        el.addEventListener(
          'error',
          () => {
            window.clearTimeout(timer);
            reject(new Error(t('editor.player.cannotPlay', { file: clip.asset })));
          },
          { once: true },
        );
      });
      const slot: VideoSlot = { el, ready };
      ready.catch(() => {
        if (this.videos.get(clip.id) === slot) {
          this.release(clip);
        }
      });
      s = slot;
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

  /** Frees everything that is not in `keep`, also what was only prefetched and never drawn. */
  retainOnly(keep: Set<string>): void {
    for (const id of [...this.images.keys(), ...this.videos.keys()]) {
      if (!keep.has(id)) {
        this.release({ id } as PlanClip);
      }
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
  /** The graphics card dropped the drawing context: this player cannot draw any more (build a new one on a new canvas). */
  onContextLost?(): void;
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
  private muted = false;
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
  private lost = false;
  private audioInSync = false;
  /** Frame errors already written to the console (one line per problem, not one per frame). */
  private readonly reported = new Set<string>();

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
      throw new Error(t('editor.player.noWebgl'));
    }
    this.gl = gl;
    canvas.addEventListener('webglcontextlost', this.onContextLost);
    this.renderer = new FrameRenderer(gl, plan);
    this.media = new PreviewMedia(this.fps);
    this.audioPath = audioPath;
    this.audio = audioPath ? new Audio() : null;
    if (this.audio && audioPath) {
      this.audio.src = fileUrl(audioPath);
      this.audio.preload = 'auto';
      this.audio.addEventListener('ended', this.onAudioEnded);
    }
    this.raf = requestAnimationFrame(this.tick);
    this.forced = true;
  }

  private readonly onContextLost = (e: Event): void => {
    // Without preventDefault the browser never gives the context back; the editor builds a new player anyway.
    e.preventDefault();
    if (this.lost || this.disposed) {
      return;
    }
    this.lost = true;
    this.pause();
    this.events.onContextLost?.();
  };

  /** A mix shorter than the film must not stop the picture before its end. */
  private readonly onAudioEnded = (): void => {
    if (this.time >= this.duration - 0.1) {
      this.pause();
    }
  };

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

  /** Shows a clip whole (no camera move) while its camera path is edited on the preview. Null goes back to the plan. */
  setCameraHold(clipId: string | null): void {
    this.renderer.setCameraHold(clipId);
    this.forced = true;
  }

  /** Hold to compare: false shows the photos without any look. */
  setLooksEnabled(on: boolean): void {
    this.renderer.setLooksEnabled(on);
    this.forced = true;
  }

  /** Editor helpers of the manual editing: red overlay over one local mask (by id) and the before / after divider (0..1 of the width, null = off). */
  setDevelopView(view: Parameters<FrameRenderer['setDevelopView']>[0]): void {
    this.renderer.setDevelopView(view);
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
    this.audioInSync = false;
    if (this.audio) {
      this.audio.currentTime = this.time;
      void this.audio.play().catch(() => undefined);
    }
  }

  /** Silences the preview (the film itself is not touched). */
  setMuted(muted: boolean): void {
    this.muted = muted;
    if (this.audio) {
      this.audio.muted = muted;
    }
  }

  /** Swaps the soundtrack without stopping: same playhead, keeps playing when it was playing. */
  setAudio(audioPath: string | null): void {
    if (this.disposed || audioPath === this.audioPath) {
      return;
    }
    this.audioPath = audioPath;
    const wasPlaying = this.playing;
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
    next.muted = this.muted;
    next.addEventListener('ended', this.onAudioEnded);
    this.audio = next;
    const start = (): void => {
      if (this.audio !== next) {
        return;
      }
      // Where the playhead is now (it kept moving while the mix loaded), not where it was when the swap began.
      const now = this.playing ? this.clock() : this.time;
      this.audioInSync = false;
      next.currentTime = Math.min(now, next.duration || now);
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
    this.audioInSync = false;
    if (this.audio) {
      this.audio.currentTime = t;
    }
    this.forced = true;
  }

  dispose(): void {
    this.disposed = true;
    cancelAnimationFrame(this.raf);
    this.canvas.removeEventListener('webglcontextlost', this.onContextLost);
    this.audio?.pause();
    if (this.audio) {
      this.audio.removeAttribute('src');
      this.audio.load();
    }
    this.media.dispose();
    if (!this.gl.isContextLost()) {
      this.gl.getExtension('WEBGL_lose_context')?.loseContext();
    }
  }

  private clock(): number {
    if (!this.playing) {
      return this.time;
    }
    const wall = this.wallOffset + (performance.now() - this.wallStart) / 1000;
    const a = this.audio;
    if (a && !a.paused && a.readyState >= 2) {
      // Sound that starts late (still loading when play was pressed, or a new mix swapped in) is brought to the picture, instead of
      // pulling the picture back to where the sound is.
      if (!this.audioInSync) {
        if (Math.abs(a.currentTime - wall) > 0.1) {
          a.currentTime = wall;
          return wall;
        }
        this.audioInSync = true;
      }
      // The wall clock follows the sound, so it carries on from the same point if the sound stalls or is swapped.
      this.wallOffset = a.currentTime;
      this.wallStart = performance.now();
      return a.currentTime;
    }
    return wall;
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
    const frame = frameAtTime(this.time, this.fps, this.totalFrames);
    if ((frame !== this.lastFrame || this.forced) && !this.rendering && !this.lost) {
      this.forced = false;
      if (this.playing && this.lastFrame >= 0 && frame > this.lastFrame + 1) {
        this.stats.dropped += frame - this.lastFrame - 1;
      }
      void this.draw(frame);
    }
    this.events.onTick(this.time, this.playing);
  };

  private async draw(frame: number): Promise<void> {
    if (this.plan.clips.length === 0) {
      // a film made by hand with no scenes yet: nothing to draw (the editor shows how to add them over the preview)
      this.lastFrame = frame;
      return;
    }
    this.rendering = true;
    try {
      await this.renderer.renderFrame(describeFrame(this.plan, frame), this.media);
      if (this.disposed || this.lost) {
        return;
      }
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
      const text = e instanceof Error ? e.message : String(e);
      if (!this.disposed && !this.lost && !this.reported.has(text)) {
        this.reported.add(text);
        console.error('Preview frame failed', e);
      }
      this.lastFrame = frame;
    } finally {
      this.rendering = false;
    }
  }
}
