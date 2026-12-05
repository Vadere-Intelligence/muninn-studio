import { describe, expect, it } from 'vitest';
import { editOf, isFrozen, meanSpeed, rampIntegral, rampOf, rampSpeedAt, sliceRamp, sourceRate } from '../src/lib/clipSpeed';
import { freezeFrame, splitClip } from '../src/lib/edit';
import type { Clip, Project } from '../src/lib/types';
import {
  canSplitAt,
  isDefaultEdit,
  looksShaky,
  maxVisible,
  offsetInScene,
  RAMP_PRESETS,
  rampPresetOf,
  soundDroppedFor,
  tidyRamp,
  setVideoEdit,
  soundDropped,
  speedName,
  speedOf,
  turned,
  visibleAfterSpeedChange,
} from '../src/lib/video';

const clip: Clip = { id: 'v', kind: 'video', source: '/v.mp4', sourceWidth: 1920, sourceHeight: 1080, duration: 6, fit: 'cover', transition: { name: 'fade', duration: 1 } };
const project = (): Project => ({
  version: 1,
  name: 'x',
  seed: 1,
  style: 'soft',
  output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
  films: [{ id: 'f', name: 'x', tracks: { visual: [clip], audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }],
});

describe('speed', () => {
  it('keeps the same part of the source on screen when the speed changes', () => {
    expect(visibleAfterSpeedChange(4, 1, 0.5, 100, 0)).toBeCloseTo(8);
    expect(visibleAfterSpeedChange(4, 1, 4, 100, 0)).toBeCloseTo(1);
    expect(visibleAfterSpeedChange(8, 0.5, 2, 100, 0)).toBeCloseTo(2);
  });

  it('never goes under half a second nor past the end of the source', () => {
    expect(visibleAfterSpeedChange(1, 1, 16, 100, 0)).toBe(0.5);
    expect(visibleAfterSpeedChange(6, 1, 0.25, 4, 0)).toBeCloseTo(16);
    expect(maxVisible(10, 4, 0.5)).toBeCloseTo(12);
    expect(maxVisible(10, 4, 4)).toBeCloseTo(1.5);
  });

  it('names the speed in plain Spanish', () => {
    expect(speedName(0.5)).toEqual({ name: 'Cámara lenta', factor: '0,5×' });
    expect(speedName(1)).toEqual({ name: 'Velocidad normal', factor: '' });
    expect(speedName(2)).toEqual({ name: 'Rápida', factor: '2×' });
    expect(speedName(16)).toEqual({ name: 'Time-lapse', factor: '16×' });
    expect(speedName(0.25).factor).toBe('0,25×');
  });

  it('drops the sound only above 4x', () => {
    expect(soundDropped(0.25)).toBe(false);
    expect(soundDropped(4)).toBe(false);
    expect(soundDropped(8)).toBe(true);
  });

  it('clamps the speed of a clip', () => {
    expect(speedOf({ video: { speed: 99 } })).toBe(16);
    expect(speedOf({ video: { speed: 0.01 } })).toBe(0.25);
    expect(speedOf({})).toBe(1);
  });
});

describe('video edit', () => {
  it('merges changes and forgets the edit when everything is back to default', () => {
    const slow = setVideoEdit(project(), 'v', { speed: 0.5, stabilize: 'soft' });
    expect(slow.films[0]!.tracks.visual[0]!.video).toEqual({ speed: 0.5, stabilize: 'soft' });
    const still = setVideoEdit(slow, 'v', { speed: 1, stabilize: 'off' });
    expect(still.films[0]!.tracks.visual[0]!.video).toBeNull();
  });

  it('knows what a default edit is, like the server', () => {
    expect(isDefaultEdit(null)).toBe(true);
    expect(isDefaultEdit({ speed: 1, deinterlace: true, denoise: 'off' })).toBe(true);
    expect(isDefaultEdit({ reverse: true })).toBe(false);
    expect(isDefaultEdit({ deinterlace: false })).toBe(false);
    expect(isDefaultEdit({ slowQuality: 'flow' })).toBe(false);
  });

  it('turns by quarters in both directions', () => {
    expect(turned(undefined, 1)).toBe(90);
    expect(turned(270, 1)).toBe(0);
    expect(turned(0, -1)).toBe(270);
    expect(turned(90, -1)).toBe(0);
  });
});

describe('cutting', () => {
  it('finds the playhead inside a scene', () => {
    expect(offsetInScene(10.5, 10, 6)).toBeCloseTo(0.5);
    expect(offsetInScene(16, 10, 6)).toBeCloseTo(6);
    expect(offsetInScene(9, 10, 6)).toBeNull();
    expect(offsetInScene(16.5, 10, 6)).toBeNull();
  });

  it('allows a cut only with a piece on each side', () => {
    expect(canSplitAt(2, 6)).toBe(true);
    expect(canSplitAt(0.1, 6)).toBe(false);
    expect(canSplitAt(5.9, 6)).toBe(false);
    expect(canSplitAt(null, 6)).toBe(false);
  });

  it('cuts a reversed video so the first half plays the end of the window', () => {
    const p = setVideoEdit(project(), 'v', { reverse: true });
    const r = splitClip(p, 'v', 2)!;
    const [a, b] = r.project.films[0]!.tracks.visual;
    expect(a!.in).toBeCloseTo(4); // window of 6 s: the first 2 s shown are its last 2 s
    expect(b!.in ?? 0).toBe(0);
  });

  it('cuts a video at double speed so the source advances twice as fast', () => {
    const p = setVideoEdit(project(), 'v', { speed: 2 });
    const second = splitClip(p, 'v', 2)!.project.films[0]!.tracks.visual[1]!;
    expect(second.in).toBeCloseTo(4);
  });

  it('freezes a frame in the middle: video, still, video', () => {
    const r = freezeFrame(project(), 'v', 2, { path: '/s/a.png', width: 1920, height: 1080 }, 2.5)!;
    const kinds = r.project.films[0]!.tracks.visual.map((c) => c.kind);
    expect(kinds).toEqual(['video', 'photo', 'video']);
    expect(r.durations[r.ids[1]!]).toBe(2.5);
    expect(r.project.films[0]!.tracks.visual[1]!.source).toBe('/s/a.png');
  });

  it('freezes at the start before the scene and at the end after it, handing over the transition', () => {
    const start = freezeFrame(project(), 'v', 0, { path: '/s/a.png', width: 10, height: 10 }, 2)!;
    expect(start.project.films[0]!.tracks.visual.map((c) => c.kind)).toEqual(['photo', 'video']);
    const end = freezeFrame(project(), 'v', 6, { path: '/s/a.png', width: 10, height: 10 }, 2)!;
    const visual = end.project.films[0]!.tracks.visual;
    expect(visual.map((c) => c.kind)).toEqual(['video', 'photo']);
    expect(visual[0]!.transition!.duration).toBe(0);
    expect(visual[1]!.transition!.duration).toBe(1);
  });
});

describe('one set of video fields', () => {
  it('reads the flat fields of lot 6d projects through and moves them into `video` with the first edit', () => {
    const legacy: Clip = { ...clip, speed: 0.5, stabilize: true, freeze: false };
    expect(editOf(legacy)).toEqual({ speed: 0.5, stabilize: 'normal' });
    expect(speedOf(legacy)).toBe(0.5);
    expect(sourceRate({ ...clip, freeze: true })).toBe(0);
    expect(isFrozen({ ...clip, video: { freeze: true } })).toBe(true);
    const p = project();
    p.films[0]!.tracks.visual[0] = legacy;
    const after = setVideoEdit(p, 'v', { reverse: true }).films[0]!.tracks.visual[0]!;
    expect(after.video).toEqual({ speed: 0.5, stabilize: 'normal', reverse: true });
    expect(after.speed).toBeUndefined();
    expect(after.stabilize).toBeUndefined();
    expect(after.freeze).toBeUndefined();
  });

  it('a frozen picture is an edit', () => {
    expect(isDefaultEdit({ freeze: true })).toBe(false);
  });
});

describe('shake', () => {
  it('reads the analysis reasons', () => {
    expect(looksShaky(['best segment 1.0-6.0 s (score 0.5: sharp, shaky, good aesthetic)'])).toBe(true);
    expect(looksShaky(['best segment 1.0-6.0 s (score 0.5: sharp, stable)'])).toBe(false);
    expect(looksShaky(undefined)).toBe(false);
  });
});

describe('speed ramps', () => {
  const centre = RAMP_PRESETS[1].keys.map((k) => ({ ...k }));
  const rampClip = (keys: { at: number; speed: number }[], extra: Partial<Clip> = {}): Clip => ({ ...clip, duration: 5, video: { ramp: keys }, ...extra });

  it('cleans a ramp like the server', () => {
    const keys = rampOf({ video: { ramp: [{ at: 0.8, speed: 99 }, { at: 0.2, speed: 0.01 }] } })!;
    expect(keys[0]!.at).toBe(0);
    expect(keys[keys.length - 1]!.at).toBe(1);
    expect(keys.every((k) => k.speed >= 0.25 && k.speed <= 16)).toBe(true);
    expect(rampOf({ video: { ramp: [{ at: 0, speed: 2 }] } })).toBeNull();
    expect(rampOf({ video: { ramp: centre, freeze: true } })).toBeNull();
    expect(tidyRamp([{ at: 1, speed: 2 }, { at: 0, speed: 1 }, { at: 0.3, speed: 1 }, { at: 0.5, speed: 1 }, { at: 0.7, speed: 1 }])!.length).toBeLessThanOrEqual(4);
  });

  it('integrates the speed curve like the C# maths', () => {
    const line = [{ at: 0, speed: 1 }, { at: 1, speed: 3 }];
    expect(rampSpeedAt(line, 0.5)).toBeCloseTo(2);
    expect(meanSpeed(line)).toBeCloseTo(2);
    expect(rampIntegral(line, 0.5)).toBeCloseTo(0.75);
    expect(meanSpeed(centre)).toBeCloseTo(0.4 * 0.65 * 2 + 0.2 * 0.3);
  });

  it('uses the mean speed to say how much source a ramped scene consumes', () => {
    expect(speedOf(rampClip([{ at: 0, speed: 1 }, { at: 1, speed: 3 }]))).toBeCloseTo(2);
    expect(visibleAfterSpeedChange(5, 1, speedOf(rampClip(centre)), 100, 0)).toBeCloseTo(5 / meanSpeed(centre));
  });

  it('recognises the presets and drops the sound', () => {
    for (const p of RAMP_PRESETS) {
      expect(rampPresetOf(p.keys.map((k) => ({ ...k })))).toBe(p.id);
    }
    expect(rampPresetOf([{ at: 0, speed: 1 }, { at: 1, speed: 1.1 }])).toBeNull();
    expect(soundDroppedFor(rampClip(centre))).toBe(true);
    expect(soundDroppedFor(clip)).toBe(false);
    expect(isDefaultEdit({ ramp: centre })).toBe(false);
    expect(isDefaultEdit({ ramp: [] })).toBe(true);
  });

  it('cuts a ramped scene so the two halves together are the same picture', () => {
    const p = project();
    p.films[0]!.tracks.visual[0] = rampClip(centre);
    const [a, b] = splitClip(p, 'v', 2)!.project.films[0]!.tracks.visual;
    const whole = 5 * meanSpeed(centre);
    const partA = 2 * meanSpeed(rampOf(a!)!);
    const partB = 3 * meanSpeed(rampOf(b!)!);
    expect(partA + partB).toBeCloseTo(whole, 2);
    expect(b!.in).toBeCloseTo(5 * rampIntegral(centre, 0.4), 3);
    expect(sliceRamp(centre, 0, 0.4)[sliceRamp(centre, 0, 0.4).length - 1]!.speed).toBeCloseTo(0.3);
  });

  it('cuts a reversed ramped scene so the first half plays the end of the curve', () => {
    const p = project();
    p.films[0]!.tracks.visual[0] = rampClip(centre, { video: { ramp: centre, reverse: true } });
    const [a, b] = splitClip(p, 'v', 2)!.project.films[0]!.tracks.visual;
    expect(a!.in).toBeCloseTo(5 * rampIntegral(centre, 0.6), 3);
    expect(b!.in ?? 0).toBe(0);
    expect(rampOf(a!)![0]!.speed).toBeCloseTo(rampSpeedAt(centre, 0.6));
  });
});

describe('slow-motion quality (RIFE)', () => {
  it('automatic is the default; any other quality is an edit', () => {
    expect(isDefaultEdit({ slowQuality: 'auto' })).toBe(true);
    expect(isDefaultEdit({ slowQuality: 'rife' })).toBe(false);
    expect(isDefaultEdit({ slowQuality: 'blend' })).toBe(false);
    expect(isDefaultEdit({ slowQuality: 'flow' })).toBe(false);
  });
});
