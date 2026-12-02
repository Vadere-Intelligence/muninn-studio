import { describe, expect, it } from 'vitest';
import { CAMERA_PRESETS, cameraAt, midpoint, presetOf } from '../src/lib/camera';
import { splitPlacement, splitSlotOf } from '../src/lib/overlay';
import { describeTrack, offsetFor, sampleKeyframes, shiftPath, sourceOffset, sourceSecond, trackIsValid, withManualKeyframe, withoutKeyframe, type TrackSpec } from '../src/lib/track';
import type { Clip } from '../src/lib/types';

const track = (extra: Partial<TrackSpec> = {}): TrackSpec => ({
  clipId: 'c1',
  sourceIn: 2,
  keyframes: [
    { t: 0, x: 0.1, y: 0.5 },
    { t: 1, x: 0.5, y: 0.5 },
    { t: 2, x: 0.9, y: 0.7 },
  ],
  boxW: 0.1,
  boxH: 0.1,
  smoothing: 0.4,
  offsetX: 0,
  offsetY: 0,
  ...extra,
});

const video = (extra: Partial<Clip> = {}): Clip => ({ id: 'c1', kind: 'video', source: '/v.mp4', sourceWidth: 1920, sourceHeight: 1080, duration: 4, fit: 'contain-blur', in: 2, ...extra });

describe('tracked keyframes', () => {
  it('interpolate and hold at the ends', () => {
    const k = track().keyframes;
    expect(sampleKeyframes(k, 0.5)?.x).toBeCloseTo(0.3);
    expect(sampleKeyframes(k, -3)).toEqual({ x: 0.1, y: 0.5 });
    expect(sampleKeyframes(k, 9)).toEqual({ x: 0.9, y: 0.7 });
    expect(sampleKeyframes([], 1)).toBeNull();
  });

  it('follow the source time when the scene is trimmed or sped up', () => {
    expect(sourceOffset(video({ in: 3 }), track(), 0)).toBe(1);
    expect(sourceOffset(video({ in: 2, speed: 2 }), track(), 1.5)).toBe(3);
    expect(sourceOffset(video({ in: 2, freeze: true }), track(), 1.5)).toBe(0);
    expect(sourceSecond(video({ in: 2, speed: 0.5 }), 2)).toBe(3);
    expect(sourceSecond(video({ in: 2, freeze: true }), 2)).toBe(2);
  });

  it('a hand correction replaces the automatic points around it and survives re-sorting', () => {
    const fixed = withManualKeyframe(track(), 1.05, 0.6, 0.4);
    const near = fixed.keyframes.filter((k) => Math.abs(k.t - 1) < 0.12);
    expect(near).toHaveLength(1);
    expect(near[0]).toMatchObject({ x: 0.6, y: 0.4, manual: true });
    expect(fixed.keyframes.map((k) => k.t)).toEqual([...fixed.keyframes.map((k) => k.t)].sort((a, b) => a - b));
    // A second correction at the same moment replaces the first.
    const again = withManualKeyframe(fixed, 1.0, 0.7, 0.7);
    expect(again.keyframes.filter((k) => k.manual)).toHaveLength(1);
    expect(again.keyframes.find((k) => k.manual)).toMatchObject({ x: 0.7, y: 0.7 });
    // And the coordinates stay inside the picture.
    expect(withManualKeyframe(track(), 0.5, 3, -2).keyframes.find((k) => k.manual)).toMatchObject({ x: 1, y: 0 });
  });

  it('removes a point by its time', () => {
    expect(withoutKeyframe(track(), 1).keyframes).toHaveLength(2);
  });

  it('dragging changes the offset, not the object', () => {
    // The item is drawn at (0.55, 0.45) with an offset of (0.05, -0.05), so the object is at (0.5, 0.5).
    const moved = offsetFor(track({ offsetX: 0.05, offsetY: -0.05 }), { x: 0.55, y: 0.45 }, 0.6, 0.6);
    expect(moved.offsetX).toBeCloseTo(0.1);
    expect(moved.offsetY).toBeCloseTo(0.1);
    expect(moved.keyframes).toHaveLength(3);
    const shifted = shiftPath([{ t: 0, x: 0.2, y: 0.3 }], 0.05, -0.1)[0]!;
    expect(shifted.x).toBeCloseTo(0.25);
    expect(shifted.y).toBeCloseTo(0.2);
  });

  it('is valid only while its scene is a video that still exists', () => {
    expect(trackIsValid(track(), [video()])).toBe(true);
    expect(trackIsValid(track(), [])).toBe(false);
    expect(trackIsValid(track(), [video({ kind: 'photo' })])).toBe(false);
    expect(trackIsValid(track({ keyframes: [] }), [video()])).toBe(false);
    expect(trackIsValid(null, [video()])).toBe(false);
  });

  it('is described in plain Spanish, with where it was lost', () => {
    expect(describeTrack(track())).toBe('Siguiendo 2 s de vídeo');
    expect(describeTrack(track({ lostAt: 1.5 }))).toBe('Siguiendo 2 s de vídeo. Lo pierde hacia el segundo 1,5');
  });
});

describe('camera movements', () => {
  it('has distinct presets that inside the picture', () => {
    expect(new Set(CAMERA_PRESETS.map((p) => p.id)).size).toBe(CAMERA_PRESETS.length);
    for (const p of CAMERA_PRESETS) {
      for (const r of [p.move.from, ...(p.move.via ?? []), p.move.to]) {
        expect(r.w).toBeCloseTo(r.h);
        expect(r.x).toBeGreaterThanOrEqual(-1e-9);
        expect(r.y).toBeGreaterThanOrEqual(-1e-9);
        expect(r.x + r.w).toBeLessThanOrEqual(1 + 1e-9);
        expect(r.y + r.h).toBeLessThanOrEqual(1 + 1e-9);
      }
    }
  });

  it('recognises a preset again and a waypoint is passed through', () => {
    const pulse = CAMERA_PRESETS.find((p) => p.id === 'pulse')!;
    expect(presetOf({ ...pulse.move })?.id).toBe('pulse');
    expect(presetOf({ from: { x: 0, y: 0, w: 0.5, h: 0.5 }, to: { x: 0.5, y: 0.5, w: 0.5, h: 0.5 }, easing: 'linear' })).toBeNull();
    expect(cameraAt(pulse.move, 0.5)).toEqual(pulse.move.via![0]);
    expect(cameraAt(pulse.move, 0)).toEqual(pulse.move.from);
    expect(cameraAt(pulse.move, 1)).toEqual(pulse.move.to);
  });

  it('a middle point starts halfway', () => {
    const m = midpoint({ from: { x: 0, y: 0, w: 1, h: 1 }, to: { x: 0.2, y: 0.4, w: 0.6, h: 0.6 }, easing: 'linear' });
    expect(m).toEqual({ x: 0.1, y: 0.2, w: 0.8, h: 0.8 });
  });
});

describe('split screen', () => {
  const frame = { width: 1920, height: 1080 };
  it('halves fill exactly half of the frame', () => {
    const left = splitPlacement('left', frame);
    expect(left.width! * frame.width).toBeCloseTo(960);
    expect((left.width! * frame.width) / left.aspect!).toBeCloseTo(1080);
    const top = splitPlacement('top', frame);
    expect(top.width! * frame.width).toBeCloseTo(1920);
    expect((top.width! * frame.width) / top.aspect!).toBeCloseTo(540);
    expect(top.y).toBe(0.25);
  });

  it('recognises the slot it fills, also in a vertical frame', () => {
    for (const f of [frame, { width: 1080, height: 1920 }]) {
      for (const slot of ['left', 'right', 'top', 'bottom', 'full'] as const) {
        const p = splitPlacement(slot, f);
        expect(splitSlotOf({ x: p.x!, y: p.y!, width: p.width!, aspect: p.aspect! }, f)).toBe(slot);
      }
    }
    expect(splitSlotOf({ x: 0.8, y: 0.72, width: 0.3, aspect: 0 }, frame)).toBeNull();
  });
});
