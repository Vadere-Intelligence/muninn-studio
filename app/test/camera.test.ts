import { describe, expect, it } from 'vitest';
import { CAMERA_PRESETS, facesMove, insertAfter, pointName, pointsOf, reorder, smooth, speedIdOf, withPoints, zoomRect } from '../src/lib/camera';
import { sameKenBurns } from '../src/lib/edit';

const r = (x: number, y: number, w: number) => ({ x, y, w, h: w });

describe('camera path points', () => {
  it('reads and writes the points with their timing', () => {
    const move = withPoints({ from: r(0, 0, 1), to: r(0, 0, 1), easing: 'ease-in-out' }, [
      { rect: r(0, 0, 1), hold: 0, speed: 1 },
      { rect: r(0.3, 0.2, 0.5), hold: 1, speed: 0.5 },
      { rect: r(0.1, 0.1, 0.7), hold: 0, speed: 2 },
    ]);
    expect(move.via).toEqual([r(0.3, 0.2, 0.5)]);
    expect(move.timing).toEqual([{}, { hold: 1, speed: 0.5 }, { speed: 2 }]);
    expect(pointsOf(move).map((p) => [p.hold, p.speed])).toEqual([[0, 1], [1, 0.5], [0, 2]]);
  });

  it('an old move reads as points with no pause and normal speed, and smoothing keeps its geometry', () => {
    const old = CAMERA_PRESETS.find((p) => p.id === 'pulse')!.move;
    expect(pointsOf(old).every((p) => p.hold === 0 && p.speed === 1)).toBe(true);
    const next = smooth(old);
    expect(next.via).toEqual(old.via);
    expect(next.timing).toHaveLength(3);
  });

  it('inserts halfway to the next point, reorders keeping the timing and names the points', () => {
    const pts = pointsOf(withPoints({ from: r(0, 0, 1), to: r(0, 0, 1), easing: 'linear' }, [
      { rect: r(0, 0, 1), hold: 0, speed: 1 },
      { rect: r(0.4, 0.4, 0.5), hold: 2, speed: 0.5 },
      { rect: r(0, 0, 0.5), hold: 0, speed: 2 },
    ]));
    const more = insertAfter(pts, 0);
    expect(more).toHaveLength(4);
    expect(more[1]!.rect.x).toBeCloseTo(0.2, 9);
    const swapped = reorder(pts, 1, 2);
    expect(swapped[2]!.hold).toBe(2);
    expect([0, 1, 2].map((i) => pointName(i, 3))).toEqual(['Inicio', 'Punto 2', 'Final']);
    expect([0.5, 1, 2].map(speedIdOf)).toEqual(['slow', 'normal', 'fast']);
  });

  it('zooms inside the picture', () => {
    const z = zoomRect(r(0.7, 0.7, 0.3), 0.5);
    expect(z.x + z.w).toBeLessThanOrEqual(1 + 1e-12);
    expect(zoomRect(r(0.4, 0.4, 0.2), 10).w).toBeGreaterThanOrEqual(0.15);
  });

  it('«Ir a las caras» goes whole, each face with a pause, whole again; null without faces', () => {
    expect(facesMove([])).toBeNull();
    const move = facesMove([{ x: 0.6, y: 0.3, w: 0.1, h: 0.14 }, { x: 0.2, y: 0.3, w: 0.1, h: 0.14 }])!;
    const pts = pointsOf(move);
    expect(pts).toHaveLength(4);
    expect(pts[1]!.rect.x).toBeLessThan(pts[2]!.rect.x);
    expect(pts[1]!.hold).toBeGreaterThan(0);
    expect(pts[3]!.rect.w).toBe(1);
    for (const p of pts) {
      expect(p.rect.x).toBeGreaterThanOrEqual(0);
      expect(p.rect.x + p.rect.w).toBeLessThanOrEqual(1 + 1e-12);
    }
  });

  it('a path with pauses is not the automatic move even with the same ends', () => {
    const base = { from: r(0, 0, 1), to: r(0.1, 0.1, 0.8), easing: 'ease-in-out' as const };
    expect(sameKenBurns(base, { ...base })).toBe(true);
    expect(sameKenBurns(base, { ...base, via: [r(0.5, 0.5, 0.4)] })).toBe(false);
    expect(sameKenBurns(base, { ...base, timing: [{ hold: 1 }, {}] })).toBe(false);
    expect(sameKenBurns(base, { ...base, timing: [{}, {}] })).toBe(true);
  });
});
