import { describe, expect, it } from 'vitest';
import { describeFrame, introTextAlpha, windowAt, type PlanClip, type RenderPlan } from '../src/plan.js';
import { encoderArgs } from '../src/host/encoder.js';

const clip = (id: string, startFrame: number, frames: number, kb = true): PlanClip => ({
  id, kind: 'photo', asset: `/x/${id}.png`, assetWidth: 100, assetHeight: 100, startFrame, frames, fit: 'cover',
  kenBurns: kb ? { from: { x: 0, y: 0, w: 1, h: 1 }, to: { x: 0.2, y: 0.1, w: 0.8, h: 0.8 }, easing: 'ease-in-out' } : null,
});

const plan: RenderPlan = {
  version: 1, filmId: 'f', width: 1920, height: 1080, fps: { num: 25, den: 1 }, totalFrames: 150, duration: 6,
  fadeInFrames: 10, fadeOutFrames: 10,
  clips: [clip('a', 0, 80), clip('b', 70, 80)],
  transitions: [{ fromClip: 'a', toClip: 'b', startFrame: 70, frames: 10, name: 'fade', params: {} }],
  titles: [{ text: 'Hello', startFrame: 20, frames: 40, fadeFrames: 10 }],
};

describe('describeFrame', () => {
  it('shows one layer outside transitions and two inside', () => {
    expect(describeFrame(plan, 30).layers.map((l) => l.clip.id)).toEqual(['a']);
    const s = describeFrame(plan, 75);
    expect(s.layers.map((l) => l.clip.id)).toEqual(['a', 'b']);
    expect(s.layers.map((l) => l.localFrame)).toEqual([75, 5]);
    expect(s.progress).toBeCloseTo(0.55, 6);
    expect(describeFrame(plan, 120).layers.map((l) => l.clip.id)).toEqual(['b']);
  });

  it('fades from and to black and shows the title card', () => {
    expect(describeFrame(plan, 0).fade).toBeLessThan(0.1);
    expect(describeFrame(plan, 75).fade).toBe(1);
    expect(describeFrame(plan, 149).fade).toBeLessThan(0.1);
    expect(describeFrame(plan, 40).title?.alpha).toBe(1);
    expect(describeFrame(plan, 21).title?.alpha).toBeLessThan(0.2);
    expect(describeFrame(plan, 100).title).toBeNull();
  });
});

describe('Ken Burns', () => {
  it('interpolates with easing and defaults to the full frame', () => {
    const c = clip('a', 0, 101);
    expect(windowAt(c, 0)).toEqual({ x: 0, y: 0, w: 1, h: 1 });
    const mid = windowAt(c, 50);
    expect(mid.w).toBeCloseTo(0.9, 6);
    expect(mid.x).toBeCloseTo(0.1, 6);
    expect(windowAt(c, 100).w).toBeCloseTo(0.8, 6);
    expect(windowAt(clip('n', 0, 10, false), 5)).toEqual({ x: 0, y: 0, w: 1, h: 1 });
  });
});

describe('encoder arguments', () => {
  it('builds libx264, vaapi and nvenc command lines', () => {
    const x264 = encoderArgs(plan, 'out.mp4', undefined, 18).join(' ');
    expect(x264).toContain('-c:v libx264');
    expect(x264).toContain('vflip');
    expect(x264).toContain('-framerate 25/1');
    expect(encoderArgs(plan, 'o.mp4', 'vaapi', 18).join(' ')).toContain('h264_vaapi');
    expect(encoderArgs(plan, 'o.mp4', 'nvenc', 18).join(' ')).toContain('h264_nvenc');
    const qsv = encoderArgs(plan, 'o.mp4', 'qsv', 18).join(' ');
    expect(qsv).toContain('h264_qsv');
    expect(qsv).toContain('-global_quality 20');
    expect(encoderArgs(plan, 'o.mp4', 'amf', 18, 'hevc').join(' ')).toContain('hevc_amf');
    expect(() => encoderArgs(plan, 'o.mp4', 'bogus', 18)).toThrow();
  });

  it('keeps the rational frame rate for Blu-ray', () => {
    const bd = { ...plan, fps: { num: 24000, den: 1001 } };
    expect(encoderArgs(bd, 'o.mp4', undefined, 18).join(' ')).toContain('-framerate 24000/1001');
  });
});

describe('opening slide', () => {
  const introPlan: RenderPlan = {
    ...plan,
    clips: [
      { ...clip('intro', 0, 100, false), fit: 'cover', intro: { place: 'Gijón', date: '12–15 de agosto de 2025' } },
      clip('a', 90, 80),
    ],
    transitions: [{ fromClip: 'intro', toClip: 'a', startFrame: 90, frames: 10, name: 'fade', params: {} }],
    totalFrames: 170,
    titles: [],
  };

  it('plays the intro alone, cross-fades into the first clip and carries its text in the plan', () => {
    expect(describeFrame(introPlan, 30).layers.map((l) => l.clip.id)).toEqual(['intro']);
    expect(describeFrame(introPlan, 30).layers[0]?.clip.intro?.place).toBe('Gijón');
    expect(describeFrame(introPlan, 95).layers.map((l) => l.clip.id)).toEqual(['intro', 'a']);
    expect(describeFrame(introPlan, 120).layers.map((l) => l.clip.id)).toEqual(['a']);
  });

  it('fades the text in after a short beat', () => {
    expect(introTextAlpha(0, 25)).toBe(0);
    expect(introTextAlpha(8, 25)).toBe(0);
    expect(introTextAlpha(20, 25)).toBeGreaterThan(0.2);
    expect(introTextAlpha(20, 25)).toBeLessThan(0.8);
    expect(introTextAlpha(60, 25)).toBe(1);
  });
});
