import type { EraseOp } from 'muninn-renderer';
import { describe, expect, it } from 'vitest';
import { chainOps, chainResult, keepRemoving, opsToApply, patchNow, record, redo, startHistory, undo, withSelection } from '../src/lib/eraseChain';
import { canEditPhoto, neighbourPhoto, sceneIdFromTarget } from '../src/lib/photoEditor';
import { clampSplit, getSplit, setSplit, splitFromKey, splitFromPointer, SPLIT_MIN, subscribeSplit } from '../src/lib/splitView';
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

describe('«Borrar objetos»: chained removals and their undo', () => {
  const op = (id: string): EraseOp => ({ id, maskWidth: 1, maskHeight: 1, mask: '0,1' }) as EraseOp;
  type Sel = string[];
  const empty: Sel = [];

  it('«Seguir quitando» keeps the removal and selects the next object on its result', () => {
    let h = startHistory<Sel, string, { after: string }>(empty);
    h = withSelection(h, ['car']);
    h = patchNow(h, { reply: 'mask-car' });
    // nothing to keep until it was tried
    expect(keepRemoving(h, op('a'), empty)).toBe(h);
    h = patchNow(h, { pair: { after: 'without-car.png' } });
    h = keepRemoving(h, op('a'), empty);
    expect(h.now.sel).toEqual([]);
    expect(h.now.pair).toBeNull();
    expect(chainOps(h.now).map((o) => o.id)).toEqual(['a']);
    expect(chainResult(h.now)).toEqual({ after: 'without-car.png' });

    h = withSelection(h, ['bin']);
    h = patchNow(h, { reply: 'mask-bin', pair: { after: 'without-both.png' } });
    expect(opsToApply(h.now, op('b')).map((o) => o.id)).toEqual(['a', 'b']);
    // a selection not tried yet is not applied
    expect(opsToApply(withSelection(h, ['x']).now, op('c')).map((o) => o.id)).toEqual(['a']);
  });

  it('undo walks back through each removal, and redo forward again', () => {
    let h = startHistory<Sel, string, { after: string }>(empty);
    h = patchNow(withSelection(h, ['car']), { reply: 'm', pair: { after: '1.png' } });
    h = keepRemoving(h, op('a'), empty);
    h = patchNow(withSelection(h, ['bin']), { reply: 'm2', pair: { after: '2.png' } });
    h = keepRemoving(h, op('b'), empty);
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
