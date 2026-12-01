import { describe, expect, it } from 'vitest';
import { coverRect, isWidePhoto, panoramaMove, panoramaOf, setPanorama } from '../src/lib/panorama';
import { markTheme, onColor } from '../src/lib/themes';
import type { Clip, Project } from '../src/lib/types';

const photo = (id: string, w: number, h: number, extra: Partial<Clip> = {}): Clip => ({ id, kind: 'photo', source: `/p/${id}.jpg`, sourceWidth: w, sourceHeight: h, duration: 5, fit: 'contain-blur', ...extra });

const project = (clips: Clip[]): Project => ({
  version: 1,
  name: 'x',
  seed: 1,
  style: 'soft',
  output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
  films: [{ id: 'f', name: 'x', tracks: { visual: clips, audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }],
});

describe('panoramas', () => {
  it('a photo is a panorama from 2.2 to 1 wide', () => {
    expect(isWidePhoto(6000, 2000)).toBe(true);
    expect(isWidePhoto(4400, 2000)).toBe(true);
    expect(isWidePhoto(4300, 2000)).toBe(false);
    expect(isWidePhoto(1920, 1080)).toBe(false);
    expect(isWidePhoto(100, 0)).toBe(false);
  });

  it('the pan goes from the left edge of the picture to its right edge at full frame height', () => {
    const move = panoramaMove('pan', 8000, 2000, 1920, 1080)!;
    const rect = coverRect(8000, 2000, 1920, 1080);
    expect(rect.w).toBeCloseTo(4 / (16 / 9), 6);
    expect(move.from).toEqual({ x: expect.closeTo(rect.x, 3), y: 0, w: 1, h: 1 });
    expect(move.to.x).toBeCloseTo(rect.x + rect.w - 1, 3);
    expect(move.to.x).toBeGreaterThan(move.from.x);
    const back = panoramaMove('pan', 8000, 2000, 1920, 1080, true)!;
    expect(back.from).toEqual(move.to);
    expect(back.to).toEqual(move.from);
  });

  it('it matches the director: the same numbers for the same picture', () => {
    // 9000x2000 into 1920x1080: the picture is 9000/2000 / (1920/1080) = 2.53125 frames wide, centred.
    const move = panoramaMove('pan', 9000, 2000, 1920, 1080)!;
    expect(move.from.x).toBeCloseTo(-0.7656, 3);
    expect(move.to.x).toBeCloseTo(0.7656, 3);
  });

  it('a picture that is not wider than the frame has nothing to pan', () => {
    expect(panoramaMove('pan', 1920, 1080, 1920, 1080)).toBeNull();
    expect(panoramaMove('off', 8000, 2000, 1920, 1080)).toBeNull();
  });

  it('a 360 degree sweep uses a tighter window across the same width', () => {
    const move = panoramaMove('sweep', 8000, 4000, 1920, 1080)!;
    expect(move.from.w).toBe(0.5);
    expect(move.to.x).toBeGreaterThan(move.from.x);
    expect(move.from.y).toBe(move.to.y);
  });

  it('wide photos pan by themselves and the user can show them whole', () => {
    expect(panoramaOf(photo('a', 8000, 2000))).toBe('pan');
    expect(panoramaOf(photo('a', 1920, 1080))).toBe('off');
    expect(panoramaOf(photo('a', 8000, 2000, { panorama: 'off' }))).toBe('off');
    expect(panoramaOf({ ...photo('a', 8000, 2000), kind: 'video' })).toBe('off');
  });

  it('setPanorama fills the frame and moves, or shows the photo whole and still', () => {
    const p = project([photo('a', 8000, 2000), photo('b', 1920, 1080)]);
    const panned = setPanorama(p, 'a', 'pan');
    const a = panned.films[0]!.tracks.visual[0]!;
    expect(a.fit).toBe('cover');
    expect(a.panorama).toBe('pan');
    expect(a.kenBurns?.from.w).toBe(1);
    expect(panned.films[0]!.tracks.visual[1]).toBe(p.films[0]!.tracks.visual[1]);
    const whole = setPanorama(panned, 'a', 'off').films[0]!.tracks.visual[0]!;
    expect(whole.fit).toBe('contain-blur');
    expect(whole.kenBurns).toBeNull();
    const reversed = setPanorama(p, 'a', 'pan', true).films[0]!.tracks.visual[0]!;
    expect(reversed.kenBurns!.from.x).toBeGreaterThan(reversed.kenBurns!.to.x);
  });
});

describe('themes in the project', () => {
  it('marking a theme changes only the film theme and is a no-op when it is already set', () => {
    const p = project([photo('a', 1920, 1080)]);
    const themed = markTheme(p, 'boda');
    expect(themed.films[0]!.theme).toBe('boda');
    expect(markTheme(themed, 'boda')).toBe(themed);
    expect(markTheme(p, null)).toBe(p);
    expect(markTheme(themed, null).films[0]!.theme).toBeNull();
  });

  it('text over a thumbnail is dark on light colours and white on dark ones', () => {
    expect(onColor('#f6e9e4')).toBe('#1a1a1a');
    expect(onColor('#111418')).toBe('#ffffff');
    expect(onColor('#1f6fb2')).toBe('#ffffff');
  });
});
