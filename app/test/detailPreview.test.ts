import { describe, expect, it } from 'vitest';
import { currentDetail, type DetailPicture, detailRequestKey, PlanKeys, previewCanvasKey, seekFilm } from '../src/lib/detailPreview';
import { DETAIL_MAX_WIDTH } from '../src/lib/photoEditor';
import { oneToOneScale, sharpestScale, zoomPercent } from '../src/lib/zoomPan';

// A stand-in for the WebGL side of the preview, as `Player` uses it: the canvas gives the same context every time it is asked, `dispose()` lets
// go of it for good (WEBGL_lose_context), and a renderer built on a context that was let go of cannot compile its shaders.
class FakeContext {
  lost = false;
}

class FakeCanvas {
  readonly context = new FakeContext();
  getContext(): FakeContext {
    return this.context;
  }
}

class FakePlayer {
  private readonly context: FakeContext;
  constructor(canvas: FakeCanvas, readonly plan: object) {
    this.context = canvas.getContext();
    if (this.context.lost) {
      throw new Error('Shader compile error');
    }
  }
  dispose(): void {
    this.context.lost = true;
  }
}

interface Shown {
  version: number;
  glEpoch: number;
  plan: object;
  shown: object;
}

/**
 * The editor's preview as React runs it: the canvas is new when its key changes; then the effect's cleanup disposes the old player and the effect
 * builds a new one on the canvas in place. Returns the errors the players gave (an error is the «vista previa perdida» panel).
 */
function run(steps: Shown[], key: (s: Shown) => string): string[] {
  const errors: string[] = [];
  let canvas: FakeCanvas | null = null;
  let canvasKey: string | null = null;
  let player: FakePlayer | null = null;
  let last: Shown | null = null;
  for (const step of steps) {
    const k = key(step);
    if (k !== canvasKey) {
      canvas = new FakeCanvas();
      canvasKey = k;
    }
    if (!last || last.plan !== step.plan || last.shown !== step.shown || last.version !== step.version || last.glEpoch !== step.glEpoch) {
      player?.dispose();
      player = null;
      try {
        player = new FakePlayer(canvas!, step.shown);
      } catch (e) {
        errors.push((e as Error).message);
      }
    }
    last = step;
  }
  return errors;
}

describe('the big photo editor gets a canvas for each picture it draws (R2-1)', () => {
  const film = { name: 'preview of the film' };
  const detail = { name: 'detail at 2048' };
  const zoomed = { name: 'detail at 4096' };
  const edited = { name: 'preview after an edit' };
  const editedDetail = { name: 'detail after the edit' };
  // open the editor, its detail arrives, zoom in, close; open again, edit inside it (a new preview, then its detail), close
  const cycle: Shown[] = [
    { version: 1, glEpoch: 0, plan: film, shown: film },
    { version: 1, glEpoch: 0, plan: film, shown: detail },
    { version: 1, glEpoch: 0, plan: film, shown: zoomed },
    { version: 1, glEpoch: 0, plan: film, shown: film },
    { version: 1, glEpoch: 0, plan: film, shown: detail },
    { version: 2, glEpoch: 0, plan: edited, shown: edited },
    { version: 2, glEpoch: 0, plan: edited, shown: editedDetail },
    { version: 2, glEpoch: 0, plan: edited, shown: edited },
  ];

  it('the key of the canvas before the fix kept the canvas whose context the last player let go of', () => {
    // what R2-1 describes: every change of picture without a new version is a player on a dead context
    expect(run(cycle, (s) => `${s.version}-${s.glEpoch}`)).toHaveLength(6);
  });

  it('now every player is built on a canvas of its own, opening, zooming, closing and editing', () => {
    const keys = new PlanKeys();
    expect(run(cycle, (s) => previewCanvasKey(s.version, s.glEpoch, keys, s.plan, s.shown))).toEqual([]);
  });

  it('the same plan keeps its key, another plan gets another', () => {
    const keys = new PlanKeys();
    expect(previewCanvasKey(1, 0, keys, film, film)).toBe(previewCanvasKey(1, 0, keys, film, film));
    expect(previewCanvasKey(1, 0, keys, film, detail)).not.toBe(previewCanvasKey(1, 0, keys, film, film));
    expect(previewCanvasKey(1, 1, keys, film, film)).not.toBe(previewCanvasKey(1, 0, keys, film, film));
  });
});

describe('the detail is drawn only with the preview it was made from (R2-2)', () => {
  const made = (version: number, clipId = 'c1'): DetailPicture<string> => ({ clipId, width: 2048, version, plan: `detail v${version}` });

  it('after an edit the film’s preview (with the change) shows until the new detail arrives', () => {
    expect(currentDetail(made(1), 'c1', 1)).toBe('detail v1');
    // the edit settled: version 2; the detail of version 1 is the photo without the change
    expect(currentDetail(made(1), 'c1', 2)).toBeNull();
    expect(currentDetail(made(2), 'c1', 2)).toBe('detail v2');
  });

  it('never the detail of another photo, nor with the editor closed', () => {
    expect(currentDetail(made(1, 'c2'), 'c1', 1)).toBeNull();
    expect(currentDetail(made(1), null, 1)).toBeNull();
    expect(currentDetail(null, 'c1', 1)).toBeNull();
  });

  it('asked once per settled edit, not for each local change, and again when the processed photos are ready', () => {
    // a local edit and the fitted project from the server keep the version: same request
    expect(detailRequestKey('c1', true, 2048, 3)).toBe(detailRequestKey('c1', true, 2048, 3));
    // the preview of the edit (or of the photos processed by the server) is ready: a new version, a new request
    expect(detailRequestKey('c1', true, 2048, 4)).not.toBe(detailRequestKey('c1', true, 2048, 3));
    expect(detailRequestKey('c1', true, 4096, 3)).not.toBe(detailRequestKey('c1', true, 2048, 3));
    expect(detailRequestKey(null, true, 2048, 3)).toBeNull();
    expect(detailRequestKey('c1', false, 2048, 3)).toBeNull();
    expect(detailRequestKey('c1', true, 0, 3)).toBeNull();
  });
});

describe('«100 %» says how far the detail goes (R2-7)', () => {
  // a portrait 3000 × 4000 photo in a 16:9 film: one pixel per pixel needs a frame 7111 px wide
  const natural = 960 / Math.min(960 / 3000, 540 / 4000);

  it('a portrait photo stops at what a 5K frame gives, and the button shows it', () => {
    const one = oneToOneScale(natural, 1000);
    const sharpest = sharpestScale(natural, DETAIL_MAX_WIDTH, 1000);
    expect(sharpest).toBeLessThan(one);
    expect(zoomPercent(sharpest, one)).toBe(72);
  });

  it('a photo that fits keeps its true «100 %»', () => {
    const landscape = 960 / Math.min(960 / 3000, 540 / 2000);
    expect(landscape).toBeLessThan(DETAIL_MAX_WIDTH);
    expect(sharpestScale(landscape, DETAIL_MAX_WIDTH, 1000)).toBe(oneToOneScale(landscape, 1000));
    expect(sharpestScale(natural, undefined, 1000)).toBe(oneToOneScale(natural, 1000));
  });
});

describe('«Foto siguiente / anterior» moves the film’s playhead too (R3-1)', () => {
  // Two photos, A from 0 to 4 s and B from 4 to 8 s. A stand-in for the editor as it runs: the film's player reports where it is with its ticks;
  // the detail's player draws one photo alone and reports nothing (`onTick` returns at once for it); a new player of the film starts where the
  // editor's playhead is (`timeRef`), and the camera points are drawn only while the playhead is on their scene (`cameraShown`).
  const scenes = { A: [0, 4], B: [4, 8] } as Record<'A' | 'B', [number, number]>;
  class Editor {
    time = 0;
    player: { kind: 'film' | 'detail'; at: number; seek(t: number): void; pause(): void } = this.filmPlayer(this.time);
    open: 'A' | 'B' | null = null;
    constructor(readonly fixed: boolean) {}
    filmPlayer(at: number): Editor['player'] {
      const self = this;
      return {
        kind: 'film',
        at,
        pause: () => undefined,
        seek(t: number) {
          this.at = t;
          self.time = t; // its tick
        },
      };
    }
    detailPlayer(): Editor['player'] {
      return { kind: 'detail', at: 0, pause: () => undefined, seek: () => undefined };
    }
    /** `openPhotoEditor` → `select` with a seek */
    openPhoto(id: 'A' | 'B'): void {
      const at = scenes[id][0] + 0.05;
      if (this.fixed) {
        seekFilm(at, { set: (t) => (this.time = t) }, this.player);
      } else {
        // before the fix: only the player on screen was told
        this.player.pause();
        this.player.seek(at);
      }
      this.open = id;
      // the detail of the photo before is not of the photo open now: the film's preview is drawn (from the playhead) until the new one comes
      this.player = this.filmPlayer(this.time);
    }
    detailArrives(): void {
      this.player = this.detailPlayer();
    }
    /** a retouch: a new version, so the film's preview (with the change) is drawn from the playhead until the new detail comes */
    retouch(): void {
      this.player = this.filmPlayer(Math.min(this.time, 8 - 0.05));
    }
    photoOnScreen(): string {
      return (['A', 'B'] as const).find((k) => this.player.at >= scenes[k][0] && this.player.at < scenes[k][1])!;
    }
    cameraShown(): boolean {
      const [start, end] = scenes[this.open!];
      return this.time >= start - 0.001 && this.time < end;
    }
  }

  function nextAfterTheDetail(editor: Editor): Editor {
    editor.openPhoto('A');
    editor.detailArrives();
    editor.openPhoto('B'); // «Foto siguiente», with A's detail on screen
    return editor;
  }

  it('before the fix the photo before showed after «siguiente» and after each retouch, and B’s camera points were not drawn', () => {
    const editor = nextAfterTheDetail(new Editor(false));
    expect(editor.photoOnScreen()).toBe('A');
    editor.detailArrives();
    editor.retouch();
    expect(editor.photoOnScreen()).toBe('A');
    expect(editor.cameraShown()).toBe(false);
  });

  it('now the film’s preview is on the new photo, also after a retouch, and its camera points are drawn', () => {
    const editor = nextAfterTheDetail(new Editor(true));
    expect(editor.photoOnScreen()).toBe('B');
    expect(editor.cameraShown()).toBe(true);
    editor.detailArrives();
    editor.retouch();
    expect(editor.photoOnScreen()).toBe('B');
    expect(editor.cameraShown()).toBe(true);
    // «Foto anterior» back to A, with B's detail on screen
    editor.openPhoto('A');
    expect(editor.photoOnScreen()).toBe('A');
    expect(editor.cameraShown()).toBe(true);
  });

  it('seekFilm sets the playhead even when no player is there', () => {
    let time = 0;
    seekFilm(4.05, { set: (t) => (time = t) }, null);
    expect(time).toBe(4.05);
  });
});
