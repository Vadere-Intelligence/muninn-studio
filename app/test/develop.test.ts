import { describe, expect, it } from 'vitest';
import { addCurvePoint, canAddMask, cleanCurve, cleanMasks, curvePoints, developState, moveCurvePoint, newMask, removeCurvePoint, setHslValue, targetedAdjust, withCurveChannel } from '../src/lib/develop';
import { tidyLook } from '../src/lib/look';

describe('develop helpers', () => {
  it('keeps the curve end points and never folds the curve back', () => {
    let pts = curvePoints(null, 'master');
    expect(pts).toHaveLength(2);
    const added = addCurvePoint(pts, 0.5, 0.6);
    pts = added.points;
    expect(pts).toHaveLength(3);
    const moved = moveCurvePoint(pts, added.index, 2, 0.7);
    expect(moved[1]!.x).toBeLessThan(1);
    expect(moveCurvePoint(pts, 0, 0.5, 0.2)[0]!.x).toBe(0);
    expect(removeCurvePoint(pts, 0)).toHaveLength(3);
    expect(removeCurvePoint(pts, 1)).toHaveLength(2);
  });

  it('drops identity curves and empty states', () => {
    expect(cleanCurve({ master: [{ x: 0, y: 0 }, { x: 1, y: 1 }] })).toBeNull();
    const c = withCurveChannel(null, 'red', [{ x: 0, y: 0 }, { x: 0.5, y: 0.6 }, { x: 1, y: 1 }]);
    expect(c?.red).toHaveLength(3);
    expect(developState({ curve: c }).curve).toBe(true);
    expect(developState({}).curve).toBe(false);
  });

  it('adjusts one hsl band and the targeted picker finds the band of a colour', () => {
    const hsl = setHslValue(null, 'blue', 's', -0.5);
    expect(hsl?.blue?.s).toBe(-0.5);
    const t = targetedAdjust(null, [0.1, 0.2, 0.9], 's', -0.3);
    expect(t?.blue?.s).toBeLessThan(0);
  });

  it('creates masks with ids and caps them at 8', () => {
    let masks: ReturnType<typeof newMask>[] = [];
    for (let i = 0; i < 8; i++) {
      masks = [...masks, newMask(i % 2 ? 'radial' : 'linear', masks)];
    }
    expect(new Set(masks.map((m) => m.id)).size).toBe(8);
    expect(canAddMask(masks)).toBe(false);
    expect(cleanMasks([{ ...newMask('radial', []), adjust: { exposure: 0 } }])![0]!.adjust).toBeNull();
  });

  it('tidyLook keeps develop fields and removes empty ones', () => {
    const look = tidyLook({ masks: [newMask('radial', [])], curve: { master: [{ x: 0, y: 0 }, { x: 1, y: 1 }] } });
    expect(look?.masks).toHaveLength(1);
    expect(look?.curve).toBeUndefined();
  });
});
