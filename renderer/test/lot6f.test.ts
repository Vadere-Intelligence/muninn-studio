import { describe, expect, it } from 'vitest';
import { encoderArgs } from '../src/host/encoder.js';
import { type RenderPlan } from '../src/plan.js';
import { safeRect } from '../src/text.js';

const plan = (width: number, height: number): RenderPlan => ({
  version: 1, filmId: 'f', width, height, fps: { num: 25, den: 1 }, totalFrames: 100, duration: 4,
  fadeInFrames: 5, fadeOutFrames: 5, clips: [], transitions: [], titles: [],
});

describe('HDR10 encoder arguments', () => {
  it('maps the SDR picture to PQ at 203 nits, BT.2020, 10 bit, and signals it', () => {
    const soft = encoderArgs(plan(3840, 2160), 'o.mp4', undefined, 18, 'hevc', true).join(' ');
    expect(soft).toContain('zscale=t=linear:npl=203');
    expect(soft).toContain('zscale=p=bt2020:t=smpte2084:m=bt2020nc:r=tv:npl=203');
    expect(soft).toContain('format=yuv420p10le');
    expect(soft).toContain('libx265');
    expect(soft).toContain('transfer=smpte2084');
    expect(soft).toContain('master-display=');
    expect(soft).toContain('max-cll=203,100');
    expect(soft).toContain('-colorspace bt2020nc -color_primaries bt2020 -color_trc smpte2084');
    expect(soft).toContain('hvc1');
    expect(soft).not.toContain('-color_trc bt709');
  });

  it('uses 10-bit surfaces and the Main10 profile on the graphics card', () => {
    const nv = encoderArgs(plan(1920, 1080), 'o.mp4', 'nvenc', 18, 'hevc', true).join(' ');
    expect(nv).toContain('format=p010le');
    expect(nv).toContain('hevc_nvenc');
    expect(nv).toContain('-profile:v main10');
    expect(nv).toContain('-color_trc smpte2084');
    const va = encoderArgs(plan(1920, 1080), 'o.mp4', 'vaapi', 18, 'hevc', true).join(' ');
    expect(va).toContain('format=p010,hwupload');
    expect(va).toContain('-profile:v main10');
  });

  it('refuses HDR10 without HEVC and leaves the normal export untouched', () => {
    expect(() => encoderArgs(plan(1920, 1080), 'o.mp4', undefined, 18, 'h264', true)).toThrow(/hevc/);
    const sdr = encoderArgs(plan(1920, 1080), 'o.mp4', undefined, 18, 'hevc').join(' ');
    expect(sdr).toContain('-color_trc bt709');
    expect(sdr).toContain('scale=out_color_matrix=bt709:out_range=tv,format=yuv420p');
    expect(sdr).not.toContain('smpte2084');
  });

  it('encodes 8K frames', () => {
    const args = encoderArgs(plan(7680, 4320), 'o.mp4', 'nvenc', 18, 'hevc').join(' ');
    expect(args).toContain('-s 7680x4320');
    expect(args).toContain('hevc_nvenc');
  });
});

describe('safe area per canvas', () => {
  it('keeps the phone controls free only on tall frames', () => {
    const tall = safeRect(1080, 1920);
    const square = safeRect(1080, 1080);
    const portrait45 = safeRect(1080, 1350);
    const wide = safeRect(1920, 1080);
    expect((tall.y + tall.h) / 1920).toBeCloseTo(0.8, 3);
    expect((square.y + square.h) / 1080).toBeCloseTo(0.9, 3);
    expect((portrait45.y + portrait45.h) / 1350).toBeCloseTo(0.9, 3);
    expect((wide.y + wide.h) / 1080).toBeCloseTo(0.93, 3);
    expect(wide.x / 1920).toBeCloseTo(0.06, 3);
  });
});
