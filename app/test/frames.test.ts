import { describe, expect, it } from 'vitest';
import { frameAtTime, stepFrameTime } from '../src/player/frames';

describe('preview time to frame (review #14)', () => {
  it('every frame time maps back to its own frame at the usual rates', () => {
    for (const fps of [24, 25, 30, 50, 60, 30000 / 1001]) {
      for (let f = 0; f < 20000; f++) {
        expect(frameAtTime(f / fps, fps, 20000)).toBe(f);
      }
    }
  });

  it('stepping frame by frame always moves one frame', () => {
    for (const fps of [25, 30]) {
      let t = 0;
      for (let i = 1; i <= 500; i++) {
        t = stepFrameTime(t, fps, 1000, 1);
        expect(frameAtTime(t, fps, 1000)).toBe(i);
      }
      expect(frameAtTime(stepFrameTime(t, fps, 1000, -1), fps, 1000)).toBe(499);
    }
  });

  it('stays inside the film', () => {
    expect(frameAtTime(-1, 25, 100)).toBe(0);
    expect(frameAtTime(100, 25, 100)).toBe(99);
    expect(stepFrameTime(0, 25, 100, -1)).toBe(0);
  });
});
