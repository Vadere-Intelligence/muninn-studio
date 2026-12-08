import { describe, expect, it } from 'vitest';
import { DEPTH3D_DEFAULT_AMOUNT, depth3dAmount, depth3dAutoOn, depth3dBlock, depth3dCount, depth3dMotion, depth3dOn, setDepth3d } from '../src/lib/depth3d';
import type { Clip, PairSpec, Project } from '../src/lib/types';

const photo = (id: string, extra: Partial<Clip> = {}): Clip => ({ id, kind: 'photo', source: `/p/${id}.jpg`, sourceWidth: 4000, sourceHeight: 3000, duration: 4, fit: 'cover', ...extra });

const project = (clips: Clip[], depth3dAuto?: boolean): Project => ({
  version: 1,
  name: 'x',
  seed: 1,
  style: 'soft',
  output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
  films: [{ id: 'f', name: 'x', tracks: { visual: clips, audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [], ...(depth3dAuto === undefined ? {} : { depth3dAuto }) }],
});

const second: PairSpec = { source: '/p/q.jpg', sourceWidth: 1200, sourceHeight: 1800, fit: 'cover' };

describe('3D photos in the editor', () => {
  it('only a single photo can have the effect, and says why when it cannot', () => {
    expect(depth3dBlock(photo('a'))).toBeNull();
    expect(depth3dBlock(photo('a', { pair: second }))).toBe('pair');
    expect(depth3dBlock(photo('a', { kind: 'video' }))).toBe('video');
    expect(depth3dBlock(photo('a', { kind: 'collage' }))).toBe('collage');
    expect(depth3dBlock(photo('a', { panorama: 'pan' }))).toBe('panorama');
    expect(depth3dBlock(photo('a', { panorama: 'off' }))).toBeNull();
  });

  it('turning it on writes the setting and turning it off takes the field away', () => {
    const on = setDepth3d(project([photo('a'), photo('b')]), 'a', { enabled: true });
    const clip = on.films[0]!.tracks.visual[0]!;
    expect(clip.depth3d).toEqual({ enabled: true });
    expect(clip.locked).toBe(true);
    expect(depth3dOn(clip)).toBe(true);
    expect(depth3dAmount(clip)).toBe(DEPTH3D_DEFAULT_AMOUNT);
    expect(depth3dMotion(clip)).toBe('orbit');
    expect(on.films[0]!.tracks.visual[1]!.depth3d).toBeUndefined();

    const off = setDepth3d(on, 'a', null);
    expect('depth3d' in off.films[0]!.tracks.visual[0]!).toBe(false);
    // a scene that was never chosen by the director just loses the field
    expect(off.films[0]!.tracks.visual[0]!.depth3d).toBeUndefined();
  });

  it('keeps the other settings when one changes, and a hand edit is no longer automatic', () => {
    const auto = project([photo('a', { depth3d: { enabled: true, auto: true, motion: 'dolly' } })]);
    const edited = setDepth3d(auto, 'a', { amount: 0.8 });
    const clip = edited.films[0]!.tracks.visual[0]!;
    expect(clip.depth3d).toEqual({ enabled: true, motion: 'dolly', amount: 0.8 });
    expect(depth3dMotion(clip)).toBe('dolly');
    expect(depth3dAmount(clip)).toBe(0.8);
  });

  it('turning off a scene the director chose keeps it off, so the automatic mode does not pick it again', () => {
    const chosen = project([photo('a', { depth3d: { enabled: true, auto: true, motion: 'slide' } })]);
    const off = setDepth3d(chosen, 'a', null).films[0]!.tracks.visual[0]!;
    expect(depth3dOn(off)).toBe(false);
    expect(off.depth3d).toEqual({ enabled: false, motion: 'slide', auto: null });
    expect(off.locked).toBe(true);
  });

  it('clamps the amount and ignores a motion it does not know', () => {
    expect(depth3dAmount(photo('a', { depth3d: { enabled: true, amount: 4 } }))).toBe(1);
    expect(depth3dAmount(photo('a', { depth3d: { enabled: true, amount: -1 } }))).toBe(0);
    expect(depth3dMotion(photo('a', { depth3d: { enabled: true, motion: null } }))).toBe('orbit');
  });

  it('a scene with the effect switched off keeps its settings but is not in 3D', () => {
    const clip = photo('a', { depth3d: { enabled: false, amount: 0.9 } });
    expect(depth3dOn(clip)).toBe(false);
    expect(depth3dOn(photo('a'))).toBe(false);
  });

  it('counts the scenes in 3D and the ones the director chose; older films read as off', () => {
    const p = project([photo('a', { depth3d: { enabled: true, auto: true } }), photo('b', { depth3d: { enabled: true } }), photo('c'), photo('d', { depth3d: { enabled: false, auto: true } })], true);
    expect(depth3dCount(p.films[0])).toEqual({ all: 2, auto: 1 });
    expect(depth3dAutoOn(p.films[0])).toBe(true);
    expect(depth3dAutoOn(project([photo('a')]).films[0])).toBe(false);
    expect(depth3dCount(undefined)).toEqual({ all: 0, auto: 0 });
  });
});
