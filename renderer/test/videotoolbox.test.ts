import { describe, expect, it } from 'vitest';
import { encoderArgs, videotoolboxRate } from '../src/host/encoder.js';
import { type RenderPlan } from '../src/plan.js';

const plan = (width: number, height: number): RenderPlan => ({
  version: 1, filmId: 'f', width, height, fps: { num: 25, den: 1 }, totalFrames: 100, duration: 4,
  fadeInFrames: 5, fadeOutFrames: 5, clips: [], transitions: [], titles: [],
});

describe('VideoToolbox encoder arguments', () => {
  it('uses a quality on Apple Silicon and a bitrate on Intel', () => {
    expect(videotoolboxRate(plan(1920, 1080), 18, false, true)).toEqual(['-q:v', '62']);
    expect(videotoolboxRate(plan(1920, 1080), 24, false, true)).toEqual(['-q:v', '47']);
    const intel = videotoolboxRate(plan(1920, 1080), 18, false, false);
    expect(intel[0]).toBe('-b:v');
    expect(Number.parseInt(intel[1]!, 10)).toBeGreaterThan(10000);
    const hevc = videotoolboxRate(plan(1920, 1080), 18, true, false);
    expect(Number.parseInt(hevc[1]!, 10)).toBeLessThan(Number.parseInt(intel[1]!, 10));
  });

  it('builds HEVC 10-bit for HDR10 with the hvc1 tag', () => {
    const args = encoderArgs(plan(1920, 1080), 'o.mp4', 'videotoolbox', 18, 'hevc', true);
    expect(args).toContain('hevc_videotoolbox');
    expect(args).toContain('main10');
    expect(args).toContain('hvc1');
    expect(args.join(' ')).toContain('format=p010le');
  });

  it('rejects unknown back ends', () => {
    expect(() => encoderArgs(plan(1920, 1080), 'o.mp4', 'nope', 18)).toThrow(/videotoolbox/);
  });
});
