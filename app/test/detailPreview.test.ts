import { describe, expect, it } from 'vitest';
import { currentDetail, type DetailPicture, detailRequestKey, seekFilm, withNewLook } from '../src/lib/detailPreview';
import type { PlanClip, RenderPlan } from 'muninn-renderer';
import { DETAIL_MAX_WIDTH } from '../src/lib/photoEditor';
import { oneToOneScale, sharpestScale, zoomPercent } from '../src/lib/zoomPan';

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

describe('an edit of the look alone keeps the detail on screen', () => {
  const clip = (asset: string, look: object | null, more: object = {}): PlanClip => ({ id: 'c1', kind: 'photo', asset, assetWidth: 10, assetHeight: 10, startFrame: 50, frames: 100, fit: 'cover', kenBurns: null, look, ...more }) as PlanClip;
  const planOf = (width: number, c: PlanClip, more: object = {}): RenderPlan => ({ width, height: width / 2, clips: [c], luts: null, ...more }) as unknown as RenderPlan;
  const detail = (film: RenderPlan): DetailPicture<RenderPlan> => ({ clipId: 'c1', width: 2048, version: 1, film, plan: planOf(2048, { ...clip('big.jpg', { contrast: 0 }), startFrame: 0 }) });

  it('the big picture with the new look, the film look and its colour tables', () => {
    const next = withNewLook(detail(planOf(960, clip('small.jpg', { contrast: 0 }))), 'c1', planOf(960, { ...clip('small.jpg', { contrast: 0.5 }), startFrame: 80 }, { look: { warmth: 1 }, luts: { a: 1 } }));
    expect(next).toMatchObject({ width: 2048, look: { warmth: 1 }, luts: { a: 1 }, clips: [{ asset: 'big.jpg', startFrame: 0, look: { contrast: 0.5 } }] });
  });

  it('not when the picture, the camera or the length changed, nor for another photo', () => {
    const before = detail(planOf(960, clip('small.jpg', null)));
    expect(withNewLook(before, 'c1', planOf(960, clip('restored.jpg', null)))).toBeNull();
    expect(withNewLook(before, 'c1', planOf(960, clip('small.jpg', null, { kenBurns: { from: 1 } })))).toBeNull();
    expect(withNewLook(before, 'c1', planOf(960, clip('small.jpg', null, { frames: 120 })))).toBeNull();
    expect(withNewLook(before, 'c2', planOf(960, clip('small.jpg', null)))).toBeNull();
    expect(withNewLook(null, 'c1', planOf(960, clip('small.jpg', null)))).toBeNull();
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
