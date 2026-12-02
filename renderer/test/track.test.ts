import { describe, expect, it } from 'vitest';
import { overlayPose } from '../src/overlay.js';
import { windowAt, type ActiveText, type OverlayItem, type PlanClip, type TextItem } from '../src/plan.js';
import { textLayerKey } from '../src/text.js';
import { pathAt, withTrackedPosition, type TrackPoint } from '../src/track.js';

const path: TrackPoint[] = [
  { t: 0, x: 0.2, y: 0.5 },
  { t: 1, x: 0.4, y: 0.5 },
  { t: 2, x: 0.8, y: 0.3 },
];

function overlay(extra: Partial<OverlayItem> = {}): OverlayItem {
  return {
    id: 'o1', kind: 'photo', source: '/x.png', sourceWidth: 400, sourceHeight: 400, in: 0, hdr: false, anchor: 'time', start: 0, duration: 2,
    x: 0.5, y: 0.5, width: 0.2, aspect: 1, rotation: 0, opacity: 1, fit: 'cover', focusX: 0.5, focusY: 0.5, zoom: 1, radius: 0,
    mask: { shape: 'none', feather: 0 }, border: 0, borderColor: '#fff', shadow: 0,
    key: { mode: 'none', color: '#00ff00', tolerance: 0.35, softness: 0.15, spill: 0.5, invert: false }, blend: 'normal',
    animation: { in: 'none', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none' }, ...extra,
  };
}

function text(extra: Partial<TextItem> = {}): TextItem {
  return {
    id: 't1', text: 'Hola', anchor: 'time', start: 0, duration: 2, font: 'Plus Jakarta Sans', weight: 700, italic: false, size: 0.07, color: '#fff', opacity: 1,
    uppercase: false, tracking: 0, lineHeight: 1.15, align: 'center', outline: 0, outlineColor: '#000', shadow: 0, boxOpacity: 0.5, boxPadding: 0.5, boxRadius: 0.25,
    barColor: null, boxColor: null, scrim: 0, x: 0.5, y: 0.5, maxWidth: 0.9, animation: { in: 'none', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none', easing: 'linear' }, ...extra,
  };
}

describe('tracked path', () => {
  it('is linear between points and held at both ends', () => {
    expect(pathAt(path, 0.5)?.x).toBeCloseTo(0.3);
    expect(pathAt(path, -1)).toEqual({ x: 0.2, y: 0.5 });
    expect(pathAt(path, 9)).toEqual({ x: 0.8, y: 0.3 });
    expect(pathAt(path, 1.5)?.y).toBeCloseTo(0.4);
  });

  it('is nothing without points', () => {
    expect(pathAt(null, 1)).toBeNull();
    expect(pathAt([], 1)).toBeNull();
  });

  it('puts the item on the object and leaves an untracked one alone', () => {
    const t = text({ path });
    expect(withTrackedPosition(t, 1)).toMatchObject({ x: 0.4, y: 0.5 });
    const plain = text();
    expect(withTrackedPosition(plain, 1)).toBe(plain);
  });
});

describe('overlays that follow an object', () => {
  it('centres the pose on the path, frame by frame', () => {
    const it = overlay({ path });
    const a = overlayPose(it, 400, 400, 0, 2, 1920, 1080);
    const b = overlayPose(it, 400, 400, 2, 2, 1920, 1080);
    expect(a.cx).toBeCloseTo(0.2 * 1920);
    expect(b.cx).toBeCloseTo(0.8 * 1920);
    expect(b.cy).toBeCloseTo(0.3 * 1080);
  });

  it('without a path keeps its own place', () => {
    const p = overlayPose(overlay(), 400, 400, 1, 2, 1920, 1080);
    expect(p.cx).toBeCloseTo(960);
  });

  it('a path beats the glide of its own motion', () => {
    const p = overlayPose(overlay({ path, motion: { x: 0.9, easing: 'linear' } }), 400, 400, 0, 2, 1920, 1080);
    expect(p.cx).toBeCloseTo(0.2 * 1920);
  });
});

describe('text layer key', () => {
  const active = (item: TextItem, t: number): ActiveText => ({ text: { id: item.id, startFrame: 0, frames: 50, item }, t, duration: 2 });

  it('changes with time for a tracked text, even when nothing else moves', () => {
    const tracked = text({ path });
    expect(textLayerKey(1920, 1080, [active(tracked, 0.5)])).not.toBe(textLayerKey(1920, 1080, [active(tracked, 0.6)]));
  });

  it('stays equal for a still text', () => {
    const plain = text();
    expect(textLayerKey(1920, 1080, [active(plain, 0.8)])).toBe(textLayerKey(1920, 1080, [active(plain, 1.2)]));
  });
});

describe('camera waypoints', () => {
  const clip = (via?: { x: number; y: number; w: number; h: number }[]): PlanClip => ({
    id: 'c', kind: 'photo', asset: '/x.jpg', assetWidth: 100, assetHeight: 100, startFrame: 0, frames: 101, fit: 'cover',
    kenBurns: { from: { x: 0, y: 0, w: 1, h: 1 }, to: { x: 0.2, y: 0.2, w: 0.6, h: 0.6 }, easing: 'linear', via },
  });

  it('go straight from the start to the end without waypoints', () => {
    expect(windowAt(clip(), 50).x).toBeCloseTo(0.1);
  });

  it('pass through the waypoint in the middle of the time', () => {
    const w = windowAt(clip([{ x: 0.5, y: 0.5, w: 0.5, h: 0.5 }]), 50);
    expect(w.x).toBeCloseTo(0.5);
    expect(w.w).toBeCloseTo(0.5);
    expect(windowAt(clip([{ x: 0.5, y: 0.5, w: 0.5, h: 0.5 }]), 0).w).toBeCloseTo(1);
    expect(windowAt(clip([{ x: 0.5, y: 0.5, w: 0.5, h: 0.5 }]), 100).w).toBeCloseTo(0.6);
    expect(windowAt(clip([{ x: 0.5, y: 0.5, w: 0.5, h: 0.5 }]), 25).x).toBeCloseTo(0.25);
  });
});
