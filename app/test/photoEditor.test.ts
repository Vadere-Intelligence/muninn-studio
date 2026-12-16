import type { EraseOp } from 'muninn-renderer';
import { describe, expect, it } from 'vitest';
import { chainOps, chainResult, keepRemoving, opsToApply, patchNow, record, redo, startHistory, undo, withSelection, pendingSelection } from '../src/lib/eraseChain';
import { canEditPhoto, DETAIL_MAX_WIDTH, detailWidth, neighbourPhoto, PREVIEW_WIDTH, sceneIdFromTarget } from '../src/lib/photoEditor';
import { clampSplit, getCompareStep, getSplit, setCompareStep, setSplit, splitFromKey, splitFromPointer, SPLIT_MIN, stopCompareStep, subscribeSplit } from '../src/lib/splitView';
import { clampView, fittedSize, FIT_VIEW, maxScaleFor, oneToOneScale, panBy, viewTransform, wheelFactor, zoomAt, zoomPercent } from '../src/lib/zoomPan';

describe('zoom and pan of a picture', () => {
  const viewport = { w: 1000, h: 500 };

  it('fits the picture keeping its aspect', () => {
    expect(fittedSize(viewport, 2)).toEqual({ w: 1000, h: 500 });
    expect(fittedSize(viewport, 1)).toEqual({ w: 500, h: 500 });
    expect(fittedSize(viewport, 4)).toEqual({ w: 1000, h: 250 });
    expect(fittedSize({ w: 0, h: 500 }, 1)).toEqual({ w: 0, h: 0 });
  });

  it('never zooms out past «Ajustar» and keeps the picture over the viewport', () => {
    const fitted = fittedSize(viewport, 2);
    expect(clampView({ scale: 0.5, x: 40, y: 40 }, viewport, fitted)).toEqual(FIT_VIEW);
    // twice as big: it can move half a viewport each way, not further
    expect(clampView({ scale: 2, x: 900, y: -900 }, viewport, fitted)).toEqual({ scale: 2, x: 500, y: -250 });
    expect(clampView({ scale: 99, x: 0, y: 0 }, viewport, fitted, 16).scale).toBe(16);
  });

  it('zooms around the pointer: the point under it stays put', () => {
    const fitted = fittedSize(viewport, 2);
    const point = { x: 200, y: 100 };
    const v = zoomAt(FIT_VIEW, 2, point, viewport, fitted);
    expect(v.scale).toBe(2);
    // the picture point under the pointer was at 200 / 1 from the centre; at scale 2 it must still be under the pointer
    expect((point.x - v.x) / v.scale).toBeCloseTo(point.x / 1);
    expect((point.y - v.y) / v.scale).toBeCloseTo(point.y / 1);
  });

  it('pans only as far as the picture goes', () => {
    const fitted = fittedSize(viewport, 2);
    expect(panBy(FIT_VIEW, 100, 100, viewport, fitted)).toEqual(FIT_VIEW);
    expect(panBy({ scale: 2, x: 0, y: 0 }, 100, -50, viewport, fitted)).toEqual({ scale: 2, x: 100, y: -50 });
  });

  it('turns the wheel into a zoom factor: up zooms in, down out, big jumps capped', () => {
    expect(wheelFactor(-100)).toBeGreaterThan(1);
    expect(wheelFactor(100)).toBeLessThan(1);
    expect(wheelFactor(-100) * wheelFactor(100)).toBeCloseTo(1);
    expect(wheelFactor(-10000)).toBeCloseTo(wheelFactor(-240));
    // Firefox sends lines
    expect(wheelFactor(-3, 1)).toBeCloseTo(wheelFactor(-48));
  });

  it('knows the scale of «100 %» and how far it can go', () => {
    expect(oneToOneScale(4000, 1000)).toBe(4);
    expect(oneToOneScale(4000, 1000, 2)).toBe(2);
    expect(oneToOneScale(500, 1000)).toBe(1);
    expect(oneToOneScale(0, 1000)).toBe(1);
    expect(maxScaleFor(16000, 1000)).toBe(64);
    expect(maxScaleFor(1000, 1000)).toBe(16);
    expect(zoomPercent(2.504)).toBe(250);
    // relative to the photo's own pixels: the «100 %» button and the number agree (R1-3)
    expect(zoomPercent(3.7, 3.7)).toBe(100);
    expect(zoomPercent(1, 4)).toBe(25);
    expect(viewTransform({ scale: 2, x: 10, y: -5 })).toBe('translate(10px, -5px) scale(2)');
  });
});

describe('the before / after divider shared by the slider and the handle', () => {
  it('stays inside the usable range', () => {
    expect(clampSplit(-1)).toBe(SPLIT_MIN);
    expect(clampSplit(2)).toBe(1);
    expect(clampSplit(Number.NaN)).toBe(0.5);
    expect(splitFromPointer(150, 100, 200)).toBe(0.25);
    expect(splitFromPointer(0, 100, 0)).toBe(0.5);
  });

  it('moves with the arrows, faster with Shift, and jumps with Home / End', () => {
    expect(splitFromKey(0.5, 'ArrowRight')).toBeCloseTo(0.52);
    expect(splitFromKey(0.5, 'ArrowLeft', true)).toBeCloseTo(0.4);
    expect(splitFromKey(0.5, 'Home')).toBe(SPLIT_MIN);
    expect(splitFromKey(0.5, 'End')).toBe(1);
    expect(splitFromKey(0.5, 'a')).toBeNull();
  });

  it('tells every listener when it moves, and only then', () => {
    let calls = 0;
    const stop = subscribeSplit(() => calls++);
    setSplit(0.3);
    setSplit(0.3);
    setSplit((v) => (v ?? 0) + 0.1);
    expect(getSplit()).toBeCloseTo(0.4);
    setSplit(null);
    stop();
    setSplit(0.7);
    expect(calls).toBe(3);
    setSplit(null);
  });
});

describe('one comparison at a time: the look and a step of the history share the divider (R1-6)', () => {
  it('a step comparison turns the divider on, moving the line keeps it, and turning the divider off ends it', () => {
    setSplit(null);
    setCompareStep('s1');
    expect(getSplit()).toBe(0.5);
    expect(getCompareStep()).toBe('s1');
    setSplit(0.3);
    expect(getCompareStep()).toBe('s1');
    setSplit(null);
    expect(getCompareStep()).toBeNull();
  });

  it('«Antes / después» of the look ends the step comparison and keeps the line; stopping a step takes the line off', () => {
    setSplit(0.7);
    setCompareStep('s2');
    expect(getSplit()).toBe(0.7);
    setCompareStep(null);
    expect(getSplit()).toBe(0.7);
    expect(getCompareStep()).toBeNull();
    setCompareStep('s3');
    stopCompareStep();
    expect(getSplit()).toBeNull();
    expect(getCompareStep()).toBeNull();
  });
});

describe('«Borrar objetos»: chained removals and their undo', () => {
  const op = (id: string): EraseOp => ({ id, maskWidth: 1, maskHeight: 1, mask: '0,1' }) as EraseOp;
  type Sel = string[];
  const empty: Sel = [];

  it('«Seguir quitando» keeps the removal and selects the next object on its result', () => {
    let h = startHistory<Sel, string, { after: string }>(empty);
    h = withSelection(h, ['car']);
    h = patchNow(h, { reply: 'mask-car' });
    // nothing to keep until it was tried
    expect(keepRemoving(h, empty)).toBe(h);
    h = patchNow(h, { pair: { after: 'without-car.png' }, op: op('a') });
    h = keepRemoving(h, empty);
    expect(h.now.sel).toEqual([]);
    expect(h.now.pair).toBeNull();
    expect(chainOps(h.now).map((o) => o.id)).toEqual(['a']);
    expect(chainResult(h.now)).toEqual({ after: 'without-car.png' });

    h = withSelection(h, ['bin']);
    h = patchNow(h, { reply: 'mask-bin', pair: { after: 'without-both.png' }, op: op('b') });
    expect(opsToApply(h.now).map((o) => o.id)).toEqual(['a', 'b']);
    // a selection not tried yet is not applied, and the dialog says so (R1-9)
    const untried = withSelection(h, ['x']);
    expect(opsToApply(untried.now).map((o) => o.id)).toEqual(['a']);
    expect(pendingSelection(untried.now, true)).toBe(true);
    expect(pendingSelection(h.now, true)).toBe(false);
  });

  it('after an undo, «Aplicar» saves the removal exactly as it made the result on screen (R1-10)', () => {
    const high = { ...op('a'), quality: 'high', seed: 7, grow: 16 } as EraseOp;
    let h = startHistory<Sel, string, { after: string }>(empty);
    h = patchNow(withSelection(h, ['car']), { reply: 'm', pair: { after: 'variant-2.png' }, op: high });
    h = keepRemoving(h, empty);
    h = patchNow(withSelection(h, ['bin']), { reply: 'm2', pair: { after: '2.png' }, op: op('b') });
    h = undo(undo(h));
    // back on the first result: what is applied is the high-quality variant that made it, whatever the controls say now
    expect(h.now.pair).toEqual({ after: 'variant-2.png' });
    expect(opsToApply(h.now)).toEqual([high]);
  });

  it('undo walks back through each removal, and redo forward again', () => {
    let h = startHistory<Sel, string, { after: string }>(empty);
    h = patchNow(withSelection(h, ['car']), { reply: 'm', pair: { after: '1.png' }, op: op('a') });
    h = keepRemoving(h, empty);
    h = patchNow(withSelection(h, ['bin']), { reply: 'm2', pair: { after: '2.png' }, op: op('b') });
    h = keepRemoving(h, empty);
    expect(chainOps(h.now)).toHaveLength(2);

    h = undo(h);
    expect(chainOps(h.now)).toHaveLength(1);
    expect(h.now.pair).toEqual({ after: '2.png' });
    h = undo(h);
    expect(h.now.sel).toEqual([]);
    h = undo(h);
    expect(chainOps(h.now)).toHaveLength(0);
    expect(h.now.pair).toEqual({ after: '1.png' });
    h = redo(redo(redo(h)));
    expect(chainOps(h.now)).toHaveLength(2);
    expect(redo(h)).toBe(h);
    expect(undo(startHistory(empty))).toEqual(startHistory(empty));
  });

  it('«Volver a la selección» is a step of its own: undo shows the result again', () => {
    let h = startHistory<Sel, string, { after: string }>(empty);
    h = patchNow(withSelection(h, ['car']), { reply: 'm', pair: { after: '1.png' } });
    h = record(h, { ...h.now, pair: null });
    expect(h.now.sel).toEqual(['car']);
    expect(undo(h).now.pair).toEqual({ after: '1.png' });
  });
});

describe('opening the big photo editor', () => {
  const clips = [
    { id: 'v1', kind: 'video' },
    { id: 'p1', kind: 'photo' },
    { id: 'm1', kind: 'map' },
    { id: 'p2', kind: 'photo' },
  ];

  it('opens only on photos', () => {
    expect(canEditPhoto(clips[1])).toBe(true);
    expect(canEditPhoto(clips[0])).toBe(false);
    expect(canEditPhoto(undefined)).toBe(false);
  });

  it('goes to the previous and next photo, skipping the rest', () => {
    expect(neighbourPhoto(clips, 'p1', 1)).toBe('p2');
    expect(neighbourPhoto(clips, 'p2', -1)).toBe('p1');
    expect(neighbourPhoto(clips, 'p1', -1)).toBeNull();
    expect(neighbourPhoto(clips, 'p2', 1)).toBeNull();
    expect(neighbourPhoto(clips, 'gone', 1)).toBeNull();
  });

  /** A tiny stand-in for a DOM element: `closest` walks up through the given ancestors. */
  const el = (chain: Record<string, string>[]): EventTarget =>
    ({
      closest(selector: string) {
        const [, name, op, value] = /^\[([a-z-]+)(\^=)?(?:"([^"]*)")?\]$/.exec(selector) ?? [];
        const hit = chain.find((attrs) => name! in attrs && (!op || attrs[name!]!.startsWith(value ?? '')));
        return hit ? { getAttribute: (n: string) => hit[n] ?? null } : null;
      },
    }) as unknown as EventTarget;

  it('finds the scene under a double click on the timeline and on «Escenas»', () => {
    expect(sceneIdFromTarget(el([{ class: 'thumb' }, { 'data-scene': 'p1' }]))).toBe('p1');
    expect(sceneIdFromTarget(el([{ 'data-stop': 'card:p2' }]))).toBe('p2');
    // the edges trim, the chips are transitions, the rest is empty space
    expect(sceneIdFromTarget(el([{ 'data-scene-edge': 'p1' }, { 'data-scene': 'p1' }]))).toBeNull();
    expect(sceneIdFromTarget(el([{ 'data-stop': 'chip:p1' }]))).toBeNull();
    expect(sceneIdFromTarget(el([]))).toBeNull();
    expect(sceneIdFromTarget(null)).toBeNull();
  });
});

describe('the big photo editor draws at the size it is looked at (R1-3)', () => {
  it('is as sharp as the screen when fitted, and grows with the zoom up to the photo\'s own pixels', () => {
    // a 1600 px wide frame on a 2x screen: 3200 px, rounded up to 3584
    expect(detailWidth(1600, 2, 1, 8000)).toBe(3584);
    // zoomed in, more pixels, never past the photo's own (4100 → 4608) nor the limit
    expect(detailWidth(1600, 2, 4, 4100)).toBe(4608);
    expect(detailWidth(1600, 2, 8, 20000)).toBe(DETAIL_MAX_WIDTH);
    // a small photo is still drawn at the screen's size, and never below the film's preview
    expect(detailWidth(1600, 1, 3, 800)).toBe(2048);
    expect(detailWidth(300, 1, 1, 400)).toBe(PREVIEW_WIDTH);
  });

  it('where the processor draws, no side of the reduced photo is a power of two, and nothing else changes', () => {
    expect(detailWidth(1500, 1, 1, 8000)).toBe(1536);
    // 3:2, upright or not: 1536 x 1024 would be another kind of texture
    expect(detailWidth(1500, 1, 1, 8000, 1600 / 1067)).toBe(1600);
    expect(detailWidth(1500, 1, 1, 8000, 2 / 3)).toBe(1600);
    expect(detailWidth(1500, 1, 1, 8000, 4 / 3)).toBe(1536);
    // 2048 is one itself; 1024 is not, the photo behind it is never under 1280
    expect(detailWidth(2000, 1, 1, 8000, 4 / 3)).toBe(2112);
    expect(detailWidth(1000, 1, 1, 8000, 4 / 3)).toBe(1024);
    expect(detailWidth(5120, 1, 1, 8000, 5 / 4)).toBe(DETAIL_MAX_WIDTH - 64);
  });
});
