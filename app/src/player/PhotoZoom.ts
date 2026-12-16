import { DetailTexture, isNeutral, naturalFrameWidth, photoPointAt, readsEverywhere, resolveLook, seenPhoto, windowAt, type LiveDetail, type Look, type PhotoPlacement, type PhotoView, type PlanClip, type Rect, type RenderPlan } from 'muninn-renderer';
import { alignToPhoto, blockPart, containsBlock, coversView, joinBlocks, missingTiles, tilesFor, unevenBlock, visiblePart, wantedView, type PhotoInfo, type TileBlock, type Zoomed } from '@/lib/photoView';
import { PhotoTiles } from '@/lib/photoTiles';
import type { ZoomState } from '@/components/photo/useZoomPan';

// The photo of the big editor while it is zoomed in. Zooming and moving only move what is already drawn (the browser does it without the page); this
// draws the part on screen again, at the size of the screen, when the gesture rests or is about to leave the part drawn, and brings the pixels of the
// full photo a few tiles per frame. What was there stays until the new part is complete: there is never a gap nor a half-made patch.

/** How long the picture must be still before it is drawn again at its new size. */
const REST_MS = 90;
/** While the gesture goes on, the part drawn is made again at most this often. */
const MOVING_MS = 60;
/** Work given to the page in each frame by the tiles that arrive. */
const TILES_PER_FRAME = 2;

/** The player, as far as this goes. */
export interface ZoomedPlayer {
  setPhotoView(view: PhotoView | null): void;
  setPhotoDetails(details: ReadonlyMap<string, LiveDetail>): void;
  preparePhotoView(): void;
  readonly photoPartBusy: boolean;
}

export interface ZoomScene {
  /** The photo alone, as the server planned it (`preview.detail`). */
  plan: RenderPlan;
  clipId: string;
  /** Frame of the plan on screen. */
  frame: number;
  /** The camera is held: the photo is shown whole. */
  hold: boolean;
  /** The full photo behind the picture of each clip, by clip id. */
  files: Record<string, { path: string; edit?: string | null }>;
}

/** Only a still photo can be drawn by parts: a 3D photo, a 360 one and the clip of a motion photo are made whole. */
export function drawnByParts(clip: PlanClip | undefined): clip is PlanClip {
  return !!clip && clip.kind === 'photo' && !clip.depth3d && !clip.planet && !clip.motion && !clip.pair && !clip.intro;
}

/** How the photo of a scene sits in its frame. */
export function placementOf(scene: Pick<ZoomScene, 'plan' | 'frame' | 'hold'>, clip: PlanClip, look: Look | null | undefined, photo: { width: number; height: number }, frame: { width: number; height: number }): PhotoPlacement {
  const fps = scene.plan.fps.num / scene.plan.fps.den;
  return {
    look: resolveLook(look, scene.plan.look, frame.width, frame.height),
    photoWidth: photo.width,
    photoHeight: photo.height,
    frameWidth: frame.width,
    frameHeight: frame.height,
    fit: clip.fit,
    window: scene.hold ? { x: 0, y: 0, w: 1, h: 1 } : windowAt(clip, scene.frame, fps),
    reframe: clip.reframe,
    seconds: scene.frame / fps,
  };
}

/** The frame width at which the photo of a scene shows one of its pixels per pixel. */
export function naturalWidthOf(scene: Pick<ZoomScene, 'plan' | 'frame' | 'hold'>, clip: PlanClip, photo: { width: number; height: number }): number {
  return naturalFrameWidth(placementOf(scene, clip, clip.look, photo, scene.plan));
}

/** The sharp part of the photo being shown and the one being made. */
interface Sharp {
  tiles: PhotoTiles;
  info: PhotoInfo | null;
  shown: { block: TileBlock; tex: DetailTexture } | null;
  making: { block: TileBlock; stop: () => void } | null;
}

export class PhotoZoom {
  private player: ZoomedPlayer | null = null;
  private gl: WebGL2RenderingContext | null = null;
  private scene: ZoomScene | null = null;
  private look: Look | null | undefined;
  private live = false;
  private sharp: Sharp | null = null;
  private view: PhotoView | null = null;
  private zoom: ZoomState | null = null;
  private rest = 0;
  private moving = 0;
  private lastDrawn = 0;
  private raf = 0;
  private readonly queue: (() => void)[] = [];
  private disposed = false;

  constructor(
    /** Tells when the pixels of the part on screen are on their way and when they have come. */
    private readonly onWaiting: (waiting: boolean) => void,
    /** Whether there is no graphics card and the processor draws. */
    private readonly software: () => boolean = () => false,
  ) {}

  /**
   * A new player draws (after every edit): it gets the part on screen and its pixels, which are still good when the photo is the same. The one of the film
   * (`alone` false) gets nothing: what is being looked at is told after the player is made, and the scene known here may be the one before.
   */
  attach(player: ZoomedPlayer | null, gl: WebGL2RenderingContext | null, alone = true): void {
    if (gl !== this.gl) {
      this.dropSharp();
      this.gl = gl;
    }
    this.player = player;
    if (alone) {
      this.tell();
    }
  }

  /** What is being looked at; null when the player draws something else (the film). */
  setScene(scene: ZoomScene | null): void {
    this.scene = scene;
    this.live = false;
    if (scene) {
      this.player?.preparePhotoView();
    } else {
      // the tiles on their way are for nobody: what is in the queue only closes its picture once its part is stopped
      this.stopMaking();
      this.onWaiting(false);
      this.queue.splice(0).forEach((w) => w());
    }
    const clip = this.clip();
    const file = scene && clip ? scene.files[clip.id] : undefined;
    if (scene && (file?.path !== this.sharp?.tiles.path || (file?.edit ?? null) !== (this.sharp?.tiles.edit ?? null))) {
      this.dropSharp();
      if (file) {
        const sharp: Sharp = { tiles: new PhotoTiles(file.path, file.edit ?? null), info: null, shown: null, making: null };
        this.sharp = sharp;
        sharp.tiles.info().then(
          (info) => {
            if (this.sharp === sharp) {
              sharp.info = info;
              this.player?.setPhotoDetails(this.details());
              this.update();
            }
          },
          () => undefined,
        );
      }
    }
    if (scene) {
      // the editor opened again on the same photo: its sharp part is still on the card, and the player, made before this is known, has not been told
      this.player?.setPhotoDetails(this.details());
    }
    this.update();
  }

  /** The look while a slider is on the move (a crop or an angle changes which part of the photo is on screen); undefined goes back to the plan's. */
  setLook(look: Look | null | undefined): void {
    this.live = look !== undefined;
    this.look = look;
    if (this.view) {
      this.soon();
    }
  }

  setZoom(zoom: ZoomState): void {
    this.zoom = zoom;
    if (!this.scene) {
      return;
    }
    window.clearTimeout(this.rest);
    this.rest = window.setTimeout(() => this.update(), REST_MS);
    if (this.view && !coversView(this.view, this.zoomed(zoom))) {
      this.soon();
    }
  }

  dispose(): void {
    this.disposed = true;
    window.clearTimeout(this.rest);
    window.clearTimeout(this.moving);
    cancelAnimationFrame(this.raf);
    this.queue.length = 0;
    this.dropSharp();
    this.player = null;
  }

  private soon(): void {
    if (!this.moving) {
      this.moving = window.setTimeout(() => this.update(), Math.max(0, MOVING_MS - (performance.now() - this.lastDrawn)));
    }
  }

  private zoomed(zoom: ZoomState): Zoomed {
    return { ...zoom, dpr: window.devicePixelRatio || 1 };
  }

  private clip(): PlanClip | null {
    const clip = this.scene?.plan.clips.find((c) => c.id === this.scene?.clipId);
    return drawnByParts(clip) ? clip : null;
  }

  /** Draws the part on screen and asks for the pixels it lacks. */
  private update(): void {
    window.clearTimeout(this.rest);
    window.clearTimeout(this.moving);
    this.moving = 0;
    this.lastDrawn = performance.now();
    const { scene, zoom, sharp } = this;
    const clip = this.clip();
    const info = sharp?.info;
    if (this.disposed) {
      return;
    }
    if (!scene || !clip || !info || !zoom) {
      this.show(null);
      return;
    }
    const z = this.zoomed(zoom);
    const look = this.live ? this.look : clip.look;
    const natural = naturalFrameWidth(placementOf(scene, clip, look, info, scene.plan));
    const wanted = wantedView(z, natural, scene.plan.width);
    if (!wanted) {
      this.show(null);
      this.stopMaking();
      this.onWaiting(false);
      return;
    }
    const at = placementOf(scene, clip, look, info, { width: wanted.frameWidth, height: wanted.frameHeight });
    const view = alignToPhoto(wanted, (x, y) => {
      const p = photoPointAt(at, x, y);
      return p ? [p[0] * info.width, p[1] * info.height] : null;
    });
    this.show(view);
    const everywhere = !isNeutral(at.look) && readsEverywhere(at.look);
    const seen = (part: Rect): TileBlock | null => {
      if (everywhere) {
        return tilesFor({ x: 0, y: 0, w: 1, h: 1 }, 1, info);
      }
      const s = seenPhoto(at, part);
      return s ? tilesFor(s.region, s.density, info) : null;
    };
    const visible = visiblePart(z);
    let all = seen(view);
    let first = visible ? seen(visible) : null;
    if (all && first && this.software()) {
      first = unevenBlock(first, info);
      all = unevenBlock(first.level === all.level ? joinBlocks(all, first) : all, info);
    }
    if (all && first) {
      this.bring(first.level === all.level ? [first, all] : [all]);
    }
  }

  private show(view: PhotoView | null): void {
    const a = this.view;
    const same = a === view || (!!a && !!view && a.x === view.x && a.y === view.y && a.width === view.width && a.height === view.height && a.frameWidth === view.frameWidth);
    this.view = view;
    if (!same) {
      this.player?.setPhotoView(view);
    }
  }

  private tell(): void {
    if (this.scene) {
      this.player?.preparePhotoView();
    }
    this.player?.setPhotoView(this.scene ? this.view : null);
    this.player?.setPhotoDetails(this.details());
  }

  private details(): ReadonlyMap<string, LiveDetail> {
    const map = new Map<string, LiveDetail>();
    const { sharp, scene } = this;
    if (sharp?.info && scene) {
      const { info, shown } = sharp;
      map.set(scene.clipId, { photoWidth: info.width, photoHeight: info.height, part: shown ? { tex: shown.tex.tex, width: shown.tex.width, height: shown.tex.height, region: blockPart(shown.block, info).region } : null });
    }
    return map;
  }

  /** Makes the sharp part with these tiles: first the ones on screen and then, with those in place, the margin. */
  private bring(steps: TileBlock[]): void {
    const { sharp, gl } = this;
    const step = steps[0];
    if (!sharp?.info || !gl || !step) {
      this.onWaiting(false);
      return;
    }
    const last = steps[steps.length - 1] as TileBlock;
    if (sharp.shown && containsBlock(sharp.shown.block, step)) {
      if (steps.length > 1) {
        this.bring(steps.slice(1));
      } else {
        this.stopMaking();
        this.onWaiting(false);
      }
      return;
    }
    if (sharp.making && (containsBlock(sharp.making.block, last) || (steps.length > 1 && containsBlock(sharp.making.block, step) && containsBlock(last, sharp.making.block)))) {
      return;
    }
    this.stopMaking();
    const { info } = sharp;
    const part = blockPart(step, info);
    const had = sharp.shown && sharp.shown.block.level === step.level ? sharp.shown : null;
    const tex = new DetailTexture(gl, part.width, part.height);
    if (had) {
      const from = blockPart(had.block, info);
      tex.take(had.tex, part.x - from.x, part.y - from.y);
    }
    const tiles = missingTiles(step, had?.block ?? null);
    let left = tiles.length;
    let stopped = false;
    const onScreen = steps.length > 1 || !sharp.shown || sharp.shown.block.level !== step.level;
    const finish = (): void => {
      tex.finish();
      const old = sharp.shown;
      sharp.shown = { block: step, tex };
      sharp.making = null;
      this.player?.setPhotoDetails(this.details());
      old?.tex.dispose();
      this.onWaiting(false);
      if (steps.length > 1) {
        this.bring(steps.slice(1));
      }
    };
    const load = sharp.tiles.load(step.level, tiles, true, (image, c, r) =>
      this.enqueue(() => {
        if (!stopped) {
          tex.put({ image, x: c * info.tile - part.x, y: r * info.tile - part.y, w: image.width, h: image.height });
          if (--left === 0) {
            finish();
          }
        }
        image.close();
      }),
    );
    sharp.making = {
      block: step,
      stop: () => {
        stopped = true;
        load.stop();
        tex.dispose();
      },
    };
    if (onScreen) {
      this.onWaiting(true);
    }
    load.done.catch(() => {
      // the reduced photo stays on screen: softer, but the editor works
      if (!stopped) {
        this.stopMaking();
        this.onWaiting(false);
      }
    });
    if (left === 0) {
      finish();
    }
  }

  private enqueue(work: () => void): void {
    this.queue.push(work);
    if (!this.raf) {
      const turn = (): void => {
        if (!this.scene) {
          // closed meanwhile: the player of the film never gets ready for parts
          this.queue.splice(0).forEach((w) => w());
        } else if (!this.player || !this.player.photoPartBusy) {
          this.queue.splice(0, TILES_PER_FRAME).forEach((w) => w());
        }
        this.raf = this.queue.length > 0 ? requestAnimationFrame(turn) : 0;
      };
      this.raf = requestAnimationFrame(turn);
    }
  }

  private stopMaking(): void {
    const making = this.sharp?.making;
    if (this.sharp && making) {
      this.sharp.making = null;
      making.stop();
    }
  }

  private dropSharp(): void {
    this.stopMaking();
    const tex = this.sharp?.shown?.tex;
    this.sharp = null;
    if (tex) {
      this.player?.setPhotoDetails(new Map());
      tex.dispose();
    }
    this.onWaiting(false);
  }
}
