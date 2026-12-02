import { describe, expect, it } from 'vitest';
import { blurCell, blurRadius, drawBounds, overlayDraw } from '../src/overlay.js';
import { planetSample, planetView } from '../src/planet.js';
import type { OverlayItem, PlanOverlay } from '../src/plan.js';

const item = (extra: Partial<OverlayItem> = {}): OverlayItem => ({
  id: 'o001', kind: 'blur', source: 'blur:soft', sourceWidth: 0, sourceHeight: 0, in: 0, hdr: false, anchor: 'time', start: 0, duration: 4,
  x: 0.5, y: 0.5, width: 0.2, aspect: 1, rotation: 0, opacity: 1, fit: 'contain', focusX: 0.5, focusY: 0.5, zoom: 1, strength: 0.6, radius: 0, mask: { shape: 'circle', feather: 0.2 },
  border: 0.01, borderColor: '#ffffff', shadow: 0.7, key: { mode: 'none', color: '#00ff00', tolerance: 0.35, softness: 0.15, spill: 0.5, invert: false }, blend: 'normal',
  animation: { in: 'none', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none' }, ...extra,
});

const plan = (i: OverlayItem): PlanOverlay => ({ id: i.id, startFrame: 0, frames: 100, asset: '', assetWidth: 0, assetHeight: 0, item: i });

describe('blur overlay draw', () => {
  it('blur and mosaic are told apart by the source', () => {
    expect(overlayDraw(plan(item()), 1, 1, 0, 4, 1920, 1080).blurMode).toBe(1);
    expect(overlayDraw(plan(item({ source: 'blur:mosaic' })), 1, 1, 0, 4, 1920, 1080).blurMode).toBe(2);
    expect(overlayDraw(plan(item({ kind: 'sticker', source: 'sticker:heart' })), 1, 1, 0, 4, 1920, 1080).blurMode).toBe(0);
  });

  it('never draws a shadow or a border under the patch', () => {
    const d = overlayDraw(plan(item()), 1, 1, 0, 4, 1920, 1080);
    expect(d.shadow).toBe(0);
    expect(d.border).toBe(0);
  });

  it('a stronger blur reaches further, and the box grows to cover what it reads', () => {
    const soft = overlayDraw(plan(item({ strength: 0.1 })), 1, 1, 0, 4, 1920, 1080);
    const hard = overlayDraw(plan(item({ strength: 1 })), 1, 1, 0, 4, 1920, 1080);
    expect(hard.blurPx).toBeGreaterThan(soft.blurPx);
    expect(blurRadius(1, 810)).toBeGreaterThan(blurRadius(0.1, 810));
    expect(blurCell(1, 810)).toBeGreaterThan(blurCell(0.1, 810));
    const a = drawBounds(soft, 1920, 1080);
    const b = drawBounds(hard, 1920, 1080);
    expect(b.w).toBeGreaterThan(a.w);
    // The scratch copy the shader reads must hold the whole disc of the blur around the shape.
    expect(b.x).toBeLessThanOrEqual(Math.floor(hard.cx - hard.w / 2 - hard.blurPx));
  });

  it('follows its path like any other overlay', () => {
    const tracked = item({ path: [{ t: 0, x: 0.2, y: 0.3 }, { t: 1, x: 0.8, y: 0.3 }] });
    const d = overlayDraw(plan(tracked), 1, 1, 0, 4, 1000, 500);
    expect(d.cx).toBeCloseTo(200, 0);
    expect(d.cy).toBeCloseTo(150, 0);
  });
});

describe('tiny planet', () => {
  it('looks straight down and spins slowly', () => {
    const a = planetView('planet', 0);
    const b = planetView('planet', 1);
    expect(a.elevation).toBeCloseTo(-Math.PI / 2, 6);
    expect(a.d).toBe(1);
    expect(b.yaw).toBeGreaterThan(a.yaw);
    expect(b.scale).toBeLessThan(a.scale);
  });

  it('the unfolding holds the planet, then opens to a normal view and stays there', () => {
    const start = planetView('unfold', 0);
    const early = planetView('unfold', 0.1);
    const end = planetView('unfold', 1);
    expect(early.elevation).toBeCloseTo(start.elevation, 6);
    expect(early.d).toBeCloseTo(1, 6);
    expect(end.d).toBeLessThan(0.1);
    expect(end.elevation).toBeGreaterThan(-0.2);
    expect(end.scale).toBeLessThan(1);
    expect(planetView('unfold', 0.85)).toEqual(planetView('unfold', 0.85));
  });

  it('the middle of a planet shows the ground (bottom of the picture) and the rim of the disc the horizon', () => {
    const view = planetView('planet', 0);
    const centre = planetSample(view, 0.5, 0.5, 16 / 9);
    expect(centre.v).toBeCloseTo(1, 3);
    // Horizon: stereographic radius of a 90 degree angle is 2, in frame units that is 2 / scale from the centre.
    const rim = planetSample(view, 0.5, 0.5 - 2 / view.scale / 2, 16 / 9);
    expect(rim.v).toBeCloseTo(0.5, 2);
    const above = planetSample(view, 0.5, 0.02, 16 / 9);
    expect(above.v).toBeLessThan(0.5);
  });

  it('the normal view is not mirrored: what is on the right of the frame is further east in the picture', () => {
    const view = { elevation: 0, d: 0, scale: 0.7, yaw: 0 };
    const left = planetSample(view, 0.2, 0.5, 16 / 9);
    const right = planetSample(view, 0.8, 0.5, 16 / 9);
    expect(right.u).toBeGreaterThan(left.u);
    expect(left.v).toBeCloseTo(0.5, 6);
  });
});
