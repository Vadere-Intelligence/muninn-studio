import { describe, expect, it } from 'vitest';
import { applyTransitionToAll, cutTransitions, randomizeTransitions, setCameraBulk, setTransitionSeconds, setTransitions, transitionIds, transitionSummary, unlockTransitions } from '../src/lib/bulk';
import type { Clip, KenBurns, Project, TransitionInfo } from '../src/lib/types';

const kb = (x: number): KenBurns => ({ from: { x: 0, y: 0, w: 1, h: 1 }, to: { x, y: 0, w: 0.5, h: 0.5 }, easing: 'linear' }) as KenBurns;
const clip = (id: string, last = false, kind: 'photo' | 'video' = 'photo'): Clip =>
  ({ id, kind, source: `/p/${id}.jpg`, sourceWidth: 100, sourceHeight: 100, duration: 5, fit: 'cover', kenBurns: kb(0.1), transition: last ? null : { name: 'fade', duration: 1 } }) as unknown as Clip;

const project = (): Project =>
  ({
    version: 1,
    name: 'x',
    seed: 1,
    style: 'soft',
    output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
    films: [{ id: 'f', name: 'x', tracks: { visual: [clip('a'), clip('b'), clip('c', false, 'video'), clip('d', true)], audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }],
  }) as unknown as Project;

const info = (name: string, w = 1): TransitionInfo => ({ name, banned: false, weights: { soft: w, travel: w, energetic: w } }) as TransitionInfo;
const list = [info('fade'), info('wipe'), info('slide'), info('zoom')];
const clips = (p: Project): Clip[] => p.films[0]!.tracks.visual;

describe('bulk transitions', () => {
  it('skips the last scene of the film', () => {
    expect(transitionIds(project().films[0]!, ['b', 'd'])).toEqual(['b']);
    const p = setTransitions(project(), ['c', 'd'], { name: 'wipe' });
    expect(clips(p)[3]!.transition).toBeNull();
    expect(clips(p)[2]!.transition).toEqual({ name: 'wipe', duration: 1, locked: true });
  });

  it('sets one name for all and locks them, leaving the rest alone', () => {
    const p = setTransitions(project(), ['a', 'b'], { name: 'zoom' });
    expect(clips(p).map((c) => c.transition?.name)).toEqual(['zoom', 'zoom', 'fade', undefined]);
    expect(clips(p)[0]!.transition!.locked).toBe(true);
    expect(clips(p)[2]!.transition!.locked).toBeUndefined();
  });

  it('sets the duration, cuts and unlocks', () => {
    const p = setTransitionSeconds(project(), ['a', 'b'], 2);
    expect(clips(p).slice(0, 2).map((c) => [c.transition!.duration, c.transition!.locked])).toEqual([[2, true], [2, true]]);
    const cut = cutTransitions(project(), ['a']);
    expect(clips(cut)[0]!.transition).toMatchObject({ duration: 0, locked: true });
    expect(clips(unlockTransitions(p, ['a']))[0]!.transition!.locked).toBe(false);
  });

  it('randomizes without repeating the neighbour and locks', () => {
    for (let i = 0; i < 30; i++) {
      const p = randomizeTransitions(project(), ['a', 'b', 'c'], list, 'soft');
      const names = clips(p).slice(0, 3).map((c) => c.transition!.name);
      expect(names.every((n) => n !== 'fade')).toBe(true);
      expect(names[0]).not.toBe(names[1]);
      expect(names[1]).not.toBe(names[2]);
      expect(clips(p).slice(0, 3).every((c) => c.transition!.locked)).toBe(true);
    }
  });

  it('summarises count and distinct names', () => {
    const p = setTransitions(project(), ['a'], { name: 'wipe' });
    expect(transitionSummary(p.films[0]!, ['a', 'b', 'c', 'd'])).toMatchObject({ count: 3, distinct: 2, seconds: 1 });
  });

  it('applies one transition to the whole film but not the last scene', () => {
    const p = applyTransitionToAll(project(), { name: 'wipe', duration: 0.5, params: { softness: 0.1 } });
    expect(clips(p).map((c) => c.transition?.name)).toEqual(['wipe', 'wipe', 'wipe', undefined]);
    expect(clips(p)[1]!.transition).toEqual({ name: 'wipe', duration: 0.5, params: { softness: 0.1 }, locked: true });
  });
});

describe('bulk camera', () => {
  const auto = new Map<string, KenBurns | null>([['a', kb(0.9)], ['b', null]]);
  it('restores the automatic move and leaves videos alone', () => {
    const p = setCameraBulk(project(), ['a', 'b', 'c'], 'auto', auto);
    expect(clips(p)[0]!.kenBurns).toEqual(kb(0.9));
    expect(clips(p)[1]!.kenBurns).toBeNull();
    expect(clips(p)[2]!.kenBurns).toEqual(kb(0.1));
  });
  it('removes the move', () => {
    expect(setCameraBulk(project(), ['a', 'b'], 'off', auto).films[0]!.tracks.visual.map((c) => c.kenBurns)).toEqual([null, null, kb(0.1), kb(0.1)]);
  });
  it('uses faces per photo and falls back to automatic', () => {
    const p = setCameraBulk(project(), ['a', 'b'], 'faces', auto, new Map([['a', kb(0.3)], ['b', null]]));
    expect(clips(p)[0]!.kenBurns).toEqual(kb(0.3));
    expect(clips(p)[1]!.kenBurns).toBeNull();
  });
});
