import { FrameRenderer, FX_BY_ID, RendererDisposedError, warmUp, type FrameState, type Look, type MediaProvider, type PlanClip, type PlanLut, type RenderPlan } from 'muninn-renderer';
import { useEffect, useMemo, useRef } from 'react';
import { fileUrl } from './rpc';

// Small pictures of a photo with different looks (the filters, the effects, the crop, the histogram), drawn by the real renderer so a tile shows what
// the film will show. All of them share one WebGL context and its compiled shaders, are drawn one at a time without filling the graphics card's queue
// (the rest of the window is drawn by the same card) and the tiles already drawn are kept, so coming back to a panel shows it at once.

type Luts = Record<string, PlanLut> | null | undefined;
type View = { maskOverlay?: string | null; split?: number | null };

export const TILE_W = 168;
export const TILE_H = 94;
/** Tiles kept (63 KB each). */
const KEPT_TILES = 320;
/** The most a drawing waits for the graphics card (a driver that never answers does not stop the tiles for ever). */
const CARD_LIMIT_MS = 30000;
/** How long the person must have been still before a tile nobody sees yet is drawn. */
const QUIET_MS = 400;
/** A card that takes longer than this per tile does not draw tiles in advance: what is on screen needs it. */
const SLOW_TILE_MS = 60;

export interface Studio {
  canvas: HTMLCanvasElement;
  gl: WebGL2RenderingContext;
  /** Drawn by the processor (no graphics card): nothing is drawn in advance. */
  software: boolean;
}
let studio: Studio | null = null;

function openStudio(): Studio | null {
  if (studio && !studio.gl.isContextLost()) {
    return studio;
  }
  const canvas = document.createElement('canvas');
  canvas.width = TILE_W;
  canvas.height = TILE_H;
  const gl = canvas.getContext('webgl2', { alpha: false, antialias: false, depth: false, stencil: false, preserveDrawingBuffer: true });
  const info = gl?.getExtension('WEBGL_debug_renderer_info');
  const card = gl ? String(gl.getParameter(info ? info.UNMASKED_RENDERER_WEBGL : gl.RENDERER)) : '';
  studio = gl ? { canvas, gl, software: /llvmpipe|softpipe|swiftshader|software|basic render/i.test(card) } : null;
  // with no graphics card, grey blocks that breathe make the processor draw the window over and over: they stay still (index.css)
  document.documentElement.toggleAttribute('data-software-drawing', studio?.software ?? false);
  return studio;
}

/** Whether this computer draws with the processor: there is no graphics card, or its driver does not work. */
export function drawnBySoftware(): boolean {
  return openStudio()?.software ?? false;
}

interface Task {
  /** Does not wait the moment after a press (see `AFTER_PRESS_MS`). */
  atOnce: boolean;
  wanted: () => boolean;
  run: () => Promise<void>;
  done: () => void;
}
/** What is being moved goes first, then the tiles of the panel on screen; what is only being prepared waits. */
const queues: { now: Task[]; tiles: Task[]; later: Task[] } = { now: [], tiles: [], later: [] };
let working = false;

/** Resolves when the card has finished what it was given. */
export async function cardIdle(gl: WebGL2RenderingContext): Promise<void> {
  const fence = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0);
  if (!fence) {
    return;
  }
  gl.flush();
  const began = performance.now();
  for (;;) {
    await new Promise((r) => setTimeout(r, 0));
    const state = gl.isContextLost() ? gl.WAIT_FAILED : gl.clientWaitSync(fence, 0, 0);
    if (state !== gl.TIMEOUT_EXPIRED || performance.now() - began > CARD_LIMIT_MS) {
      break;
    }
  }
  gl.deleteSync(fence);
}

/** A button is held down: something is being dragged, and the window has to keep up with it before any tile is drawn. */
let holding = false;
let pressedAt = -Infinity;
/** Without a graphics card, how long tiles wait after a press: what is pressed next is often a drag, and a tile that has started cannot be stopped. */
const AFTER_PRESS_MS = 250;
const press = (held: boolean) => (): void => {
  holding = held;
  pressedAt = performance.now();
};
globalThis.addEventListener?.('pointerdown', press(true), { capture: true, passive: true });
for (const type of ['pointerup', 'pointercancel', 'dragend'] as const) {
  globalThis.addEventListener?.(type, press(false), { capture: true, passive: true });
}
// let go of outside the window. Only the window's own «blur»: the ones of its controls come through here too
globalThis.addEventListener?.('blur', (e) => e.target === globalThis && (holding = false), { capture: true, passive: true });
let lastInput = 0;
for (const type of ['pointerdown', 'pointermove', 'wheel', 'keydown'] as const) {
  globalThis.addEventListener?.(type, () => (lastInput = performance.now()), { capture: true, passive: true });
}
/** Whether the card has shown itself too slow to draw what nobody sees yet, and the slow tiles in a row that say so (one alone may be compiling its shader). */
let slowCard = false;
let slowInARow = 0;
const SLOW_IN_A_ROW = 3;

async function next(): Promise<{ task: Task; ahead: boolean } | null> {
  for (;;) {
    const task = queues.now.shift();
    if (task) {
      return { task, ahead: false };
    }
    if (queues.tiles.length > 0) {
      if (!holding && (queues.tiles[0]!.atOnce || !studio?.software || performance.now() - pressedAt >= AFTER_PRESS_MS)) {
        return { task: queues.tiles.shift()!, ahead: false };
      }
      await new Promise((r) => setTimeout(r, 30));
      continue;
    }
    if (queues.later.length === 0) {
      return null;
    }
    const still = performance.now() - lastInput;
    if (still >= QUIET_MS || !queues.later[0]?.wanted()) {
      return { task: queues.later.shift()!, ahead: true };
    }
    await new Promise((r) => setTimeout(r, Math.min(50, QUIET_MS - still)));
  }
}

async function work(): Promise<void> {
  if (working) {
    return;
  }
  working = true;
  try {
    for (let turn = await next(); turn; turn = await next()) {
      const { task, ahead } = turn;
      if (task.wanted() && !(ahead && slowCard)) {
        const began = performance.now();
        try {
          await task.run();
        } catch {
          // a tile that fails just stays blank
        }
        if (ahead) {
          slowInARow = performance.now() - began > SLOW_TILE_MS ? slowInARow + 1 : 0;
          slowCard = slowInARow >= SLOW_IN_A_ROW;
        }
      }
      task.done();
    }
  } finally {
    working = false;
  }
  // asked for between the last look at the queues and here (whoever draws one after another): nobody else would draw it
  if (queues.now.length + queues.tiles.length + queues.later.length > 0) {
    void work();
  }
}

/** Runs a drawing on the shared context when its turn comes; resolves with whether it ended on its canvas. */
export function inTurn(queue: keyof typeof queues, wanted: () => boolean, run: (room: Studio) => Promise<boolean>, atOnce = false): Promise<boolean> {
  return new Promise((resolve) => {
    let drawn = false;
    const task: Task = {
      atOnce,
      wanted,
      run: async () => {
        const room = openStudio();
        drawn = room !== null && (await run(room));
      },
      done: () => resolve(drawn && wanted()),
    };
    queues[queue].push(task);
    void work();
  });
}

/** Changing the size of the canvas and copying it stop the page until the card is done (seconds, if it is compiling): only once it is. */
async function resize(room: Studio, width: number, height: number): Promise<void> {
  if (room.canvas.width !== width || room.canvas.height !== height) {
    await cardIdle(room.gl);
    room.canvas.width = width;
    room.canvas.height = height;
  }
}

/** Puts on the canvas of the studio what a renderer has just drawn, at its size, without stopping the page while the card works. */
export async function develop(room: Studio, renderer: FrameRenderer, width: number, height: number): Promise<HTMLCanvasElement> {
  await resize(room, width, height);
  renderer.present();
  await cardIdle(room.gl);
  return room.canvas;
}

let prepared = false;
/**
 * Compiles what the small pictures need while nobody is touching anything, so the first panel with tiles fills sooner and the compiler does not take
 * the processor from the first thing dragged. Asked for when the preview has drawn: the same shaders are ready there, and the card is free after it.
 */
export function prepareTiles(preview: WebGL2RenderingContext): void {
  if (prepared) {
    return;
  }
  prepared = true;
  void cardIdle(preview).then(() =>
    inTurn('later', () => true, async (room) => {
      await warmUp(room.gl);
      return true;
    }),
  );
}

/** The most tiles drawn before waiting for the card, side by side on the canvas of the studio. */
const STRIP = 16;
/** And in the first turn: without a graphics card a turn of one tile costs almost the same as one of four. */
const FIRST = 1;
const SOFTWARE_FIRST = 4;
/**
 * How long one turn of tiles should keep the card, since the window is drawn by the same card between one turn and the next. Drawing with the processor,
 * each of those frames of the window costs more than several tiles: fewer and longer turns.
 */
const TURN_MS = 50;
const SOFTWARE_TURN_MS = 200;

interface Cell<T> {
  item: T;
  wanted: () => boolean;
  put: (from: HTMLCanvasElement, x: number) => void;
  done: (drawn: boolean) => void;
}

/**
 * A panel full of tiles. Waiting for the card after each one costs a whole frame of the window per tile (without a graphics card that was most of the
 * time a panel took to fill), so several go together: few at first, and twice as many each time while the turn stays short.
 */
export class TileStrip<T> {
  private readonly waiting: Cell<T>[] = [];
  private asked = false;
  private many = 0;

  constructor(
    private readonly width: number,
    private readonly height: number,
    /** Waits for what the tiles need (their shaders); `next` are the ones that come later. */
    private readonly ready: (room: Studio, items: T[], next: T[]) => Promise<void>,
    private readonly render: (room: Studio, item: T) => Promise<FrameRenderer>,
    /** For a panel opened to look at its tiles, not one that comes along with a selection (what is pressed next there may be a drag). */
    private readonly atOnce = false,
  ) {}

  /** Tiles that have not been drawn yet. */
  get left(): number {
    return this.waiting.length;
  }

  /** Draws a tile when its turn comes: `put` gets the canvas it is on and where. Resolves with whether it was drawn and still wanted. */
  draw(item: T, wanted: () => boolean, put: Cell<T>['put']): Promise<boolean> {
    return new Promise((done) => {
      this.waiting.push({ item, wanted, put, done });
      this.ask();
    });
  }

  private ask(): void {
    if (this.asked || this.waiting.length === 0) {
      return;
    }
    this.asked = true;
    const cells: Cell<T>[] = [];
    const drawn = new Set<Cell<T>>();
    let possible = false;
    void inTurn(
      'tiles',
      () => true,
      async (room) => {
        possible = true;
        this.many ||= room.software ? SOFTWARE_FIRST : FIRST;
        while (cells.length < this.many && this.waiting.length > 0) {
          const cell = this.waiting.shift()!;
          if (cell.wanted()) {
            cells.push(cell);
          } else {
            cell.done(false);
          }
        }
        if (cells.length > 0) {
          await this.turn(room, cells, drawn);
        }
        return true;
      },
      this.atOnce,
    ).then(() => {
      if (!possible) {
        // no drawing context on this computer: nobody will ever draw them
        this.waiting.splice(0).forEach((cell) => cell.done(false));
      }
      cells.forEach((cell) => cell.done(drawn.has(cell)));
      this.asked = false;
      this.ask();
    });
  }

  private async turn(room: Studio, cells: Cell<T>[], drawn: Set<Cell<T>>): Promise<void> {
    await this.ready(room, cells.map((c) => c.item), this.waiting.slice(0, STRIP).map((c) => c.item));
    await resize(room, this.width * STRIP, this.height);
    const began = performance.now();
    const good: [Cell<T>, number][] = [];
    for (const [i, cell] of cells.entries()) {
      if (!cell.wanted()) {
        // the scene was left while the shaders or the card were waited for
        continue;
      }
      try {
        (await this.render(room, cell.item)).present(i * this.width);
        good.push([cell, i * this.width]);
      } catch {
        // a tile that fails just stays blank
      }
    }
    await cardIdle(room.gl);
    const budget = room.software ? SOFTWARE_TURN_MS : TURN_MS;
    const took = performance.now() - began;
    // the time of a turn is mostly the frame of the window that goes with it: what one tile costs cannot be told from it, only whether more fit
    this.many = took < budget ? Math.min(STRIP, this.many * 2) : took > budget * 1.5 ? Math.max(1, this.many >> 1) : this.many;
    for (const [cell, x] of good) {
      if (cell.wanted()) {
        cell.put(room.canvas, x);
        drawn.add(cell);
      }
    }
  }
}

/** Whether small pictures can be drawn at all on this computer. */
export function canDrawTiles(): boolean {
  return openStudio() !== null;
}

const tiles = new Map<string, HTMLCanvasElement>();

/** The picture kept under a key, as the newest of the ones kept. */
export function keptTile(key: string): HTMLCanvasElement | undefined {
  const kept = tiles.get(key);
  if (kept) {
    tiles.delete(key);
    tiles.set(key, kept);
  }
  return kept;
}

/** Keeps a copy of a tile: the whole canvas, or the part of it `x` pixels from its left. */
export function keepTile(key: string, from: HTMLCanvasElement, x = 0, width = from.width): HTMLCanvasElement {
  const copy = document.createElement('canvas');
  copy.width = width;
  copy.height = from.height;
  copy.getContext('2d')?.drawImage(from, x, 0, width, from.height, 0, 0, width, from.height);
  tiles.delete(key);
  tiles.set(key, copy);
  for (const oldest of tiles.keys()) {
    if (tiles.size <= KEPT_TILES) {
      break;
    }
    tiles.delete(oldest);
  }
  return copy;
}

/** What tells two sets of colour tables apart: every reply of the server brings new objects with the same contents. */
export function lutsSignature(luts: Luts): string {
  return Object.entries(luts ?? {})
    .map(([name, lut]) => `${name}:${lut.size}:${lut.data.length}:${lut.data.slice(0, 64)}`)
    .sort()
    .join('|');
}

const newest = new WeakMap<CanvasRenderingContext2D, number>();
let drawing = 0;

export class LookPreviewer {
  private readonly clip: PlanClip;
  private readonly media: MediaProvider;
  private readonly luts: Luts;
  private readonly signature: string;
  private renderer: { gl: WebGL2RenderingContext; draw: FrameRenderer } | null = null;
  private image: Promise<ImageBitmap> | null = null;
  private readonly strip: TileStrip<Look | null>;
  /** How many times it was disposed: what started before the last one must not go on. */
  private disposals = 0;

  constructor(private readonly thumb: string, luts: Luts = null, private readonly W = TILE_W, private readonly H = TILE_H) {
    this.luts = luts;
    this.signature = lutsSignature(luts);
    this.strip = new TileStrip(W, H, async (room) => void (await this.ensure(room)), (room, look) => this.render(room, look));
    this.clip = { id: 'a', kind: 'photo', asset: thumb, assetWidth: 240, assetHeight: 160, startFrame: 0, frames: 100, fit: 'cover', kenBurns: null };
    this.media = {
      loadImage: () => {
        const image = (this.image ??= this.load());
        image.catch(() => {
          if (this.image === image) {
            this.image = null;
          }
        });
        return image;
      },
      getVideoFrame: () => Promise.reject(new Error('no video')),
      release: () => undefined,
    };
  }

  private async load(): Promise<ImageBitmap> {
    const img = new Image();
    img.crossOrigin = 'anonymous';
    img.src = fileUrl(this.thumb);
    await img.decode();
    return createImageBitmap(img, { imageOrientation: 'flipY', premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
  }

  private async ensure(room: Studio): Promise<FrameRenderer> {
    if (this.renderer?.gl !== room.gl) {
      const before = this.disposals;
      await warmUp(room.gl);
      if (before !== this.disposals) {
        // nobody would free the renderer made now
        throw new RendererDisposedError();
      }
      const plan: RenderPlan = { version: 1, filmId: 'look-preview', width: this.W, height: this.H, fps: { num: 25, den: 1 }, totalFrames: 100, duration: 4, fadeInFrames: 0, fadeOutFrames: 0, clips: [this.clip], transitions: [], titles: [], luts: this.luts };
      this.renderer = { gl: room.gl, draw: new FrameRenderer(room.gl, plan) };
    }
    return this.renderer.draw;
  }

  /** The key a tile is kept under; null for what is not kept (big pictures, the divider, an imported effect whose code can change). */
  private key(look: Look | null, view: View | undefined, film: Look | null): string | null {
    if (this.W * this.H > TILE_W * TILE_H || view || [look, film].some((l) => l?.fx && l.fx !== 'none' && !FX_BY_ID.has(l.fx))) {
      return null;
    }
    return JSON.stringify([this.thumb, this.W, this.H, look, film, look?.lut || film?.lut ? this.signature : '']);
  }

  /** Paints a tile that was drawn before; false when it has to be drawn. */
  paintKept(look: Look | null, target: CanvasRenderingContext2D): boolean {
    const key = this.key(look, undefined, null);
    const kept = key === null ? undefined : keptTile(key);
    if (!kept) {
      return false;
    }
    // a drawing of another look still waiting for this canvas must not land on top
    newest.set(target, ++drawing);
    target.drawImage(kept, 0, 0, target.canvas.width, target.canvas.height);
    return true;
  }

  /** Draws the photo with `look` (and, under it, the film-wide `film` look) into `target`. Resolves when it is on the canvas: false when a newer drawing took its place. */
  draw(look: Look | null, target: CanvasRenderingContext2D, view?: View, film: Look | null = null): Promise<boolean> {
    if (!view && !film && this.paintKept(look, target)) {
      return Promise.resolve(true);
    }
    const mine = ++drawing;
    newest.set(target, mine);
    const wanted = (): boolean => newest.get(target) === mine && target.canvas.isConnected;
    const key = film ? null : this.key(look, view, null);
    if (key !== null) {
      // a tile of a panel: with the others of the panel
      const before = this.disposals;
      return this.strip.draw(look, () => wanted() && before === this.disposals, (from, x) => target.drawImage(keepTile(key, from, x, this.W), 0, 0, target.canvas.width, target.canvas.height));
    }
    return this.enqueue('now', look, view, film, wanted, (from) => {
      if (wanted()) {
        target.drawImage(from, 0, 0, target.canvas.width, target.canvas.height);
      }
    });
  }

  /** Draws tiles nobody sees yet, when there is nothing else to draw, so the panel that shows them opens complete. */
  prepare(looks: (Look | null)[], wanted: () => boolean): void {
    if (slowCard || openStudio()?.software !== false) {
      return;
    }
    for (const look of looks) {
      const key = this.key(look, undefined, null);
      if (key && !tiles.has(key)) {
        void this.enqueue('later', look, undefined, null, () => wanted() && !tiles.has(key), () => undefined);
      }
    }
  }

  private enqueue(queue: keyof typeof queues, look: Look | null, view: View | undefined, film: Look | null, wanted: () => boolean, put: (from: HTMLCanvasElement) => void): Promise<boolean> {
    return inTurn(queue, wanted, async (room) => {
      const key = this.key(look, view, film);
      const kept = key === null ? undefined : tiles.get(key);
      if (kept) {
        put(kept);
        return true;
      }
      const picture = await develop(room, await this.render(room, look, view, film), this.W, this.H);
      put(key === null ? picture : keepTile(key, picture));
      return true;
    });
  }

  private async render(room: Studio, look: Look | null, view?: View, film: Look | null = null): Promise<FrameRenderer> {
    const draw = await this.ensure(room);
    draw.setLookOverrides({ film, clips: { a: look } });
    draw.setDevelopView(view ?? {});
    const state: FrameState = { frame: 0, layers: [{ clip: this.clip, localFrame: 12 }], transition: null, progress: 0, fade: 1, title: null, texts: [] };
    await draw.renderFrame(state, this.media);
    return draw;
  }

  /** Frees what it holds on the graphics card. It can still be used afterwards (it starts over). */
  dispose(): void {
    this.disposals++;
    const renderer = this.renderer;
    this.renderer = null;
    renderer?.draw.dispose();
    void this.image?.then((b) => b.close()).catch(() => undefined);
    this.image = null;
  }
}

/** A previewer for as long as the photo and the colour tables stay the same (by content: each edit brings new objects). */
export function useLookPreviewer(thumb: string | null, luts: Luts, W = TILE_W, H = TILE_H): LookPreviewer | null {
  const signature = lutsSignature(luts);
  const latest = useRef(luts);
  latest.current = luts;
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const previewer = useMemo(() => (thumb ? new LookPreviewer(thumb, latest.current, W, H) : null), [thumb, signature, W, H]);
  useEffect(() => () => previewer?.dispose(), [previewer]);
  return previewer;
}
