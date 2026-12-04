import { describe, expect, it } from 'vitest';
import { pickTransition, randomizeTransitions } from '../src/lib/bulk';
import { randomTransition } from '../src/components/inspector/TransitionPicker';
import { getTransitionPrefs, prefState, setTransitionPrefs, togglePref, type TransitionPrefs } from '../src/lib/transitionPrefs';
import type { Project, TransitionInfo } from '../src/lib/types';

const info = (name: string, family: string): TransitionInfo => ({ name, family, tags: [], banned: false, weights: { soft: 1, travel: 1, energetic: 1 } }) as TransitionInfo;
const list = [info('fade', 'Fundidos'), info('cube', '3D'), info('flip', '3D'), info('wipe', 'Cortinillas')];
const prng = (seed: number) => () => ((seed = (seed * 1664525 + 1013904223) % 4294967296) / 4294967296);
const count = (prefs: TransitionPrefs, n = 2000): Record<string, number> => {
  const rng = prng(7);
  const out: Record<string, number> = {};
  for (let i = 0; i < n; i++) {
    const name = pickTransition(list, 'soft', new Set(), rng, prefs)!;
    out[name] = (out[name] ?? 0) + 1;
  }
  return out;
};

describe('transition preferences', () => {
  it('never picks a banned name or family', () => {
    expect(count({ favourite: [], banned: ['fade'] }).fade).toBeUndefined();
    const c = count({ favourite: [], banned: ['3D'] });
    expect(c.cube).toBeUndefined();
    expect(c.flip).toBeUndefined();
  });

  it('picks favourites more often', () => {
    const c = count({ favourite: ['wipe'], banned: [] });
    expect(c.wipe!).toBeGreaterThan(c.fade! * 2.5);
  });

  it('falls back to a fade when everything is banned', () => {
    expect(pickTransition(list, 'soft', new Set(), Math.random, { favourite: [], banned: ['3D', 'Fundidos', 'Cortinillas'] })).toBe('fade');
  });

  it('randomTransition and bulk randomize use the same prefs', () => {
    const prefs = { favourite: [], banned: ['3D', 'Cortinillas'] };
    for (let i = 0; i < 30; i++) {
      expect(randomTransition(list, 'soft', 'x', Math.random, prefs)).toBe('fade');
    }
    const clip = (id: string, last = false) => ({ id, kind: 'photo', transition: last ? null : { name: 'cube', duration: 1 } });
    const project = { films: [{ tracks: { visual: [clip('a'), clip('b', true)], audio: [] } }] } as unknown as Project;
    const next = randomizeTransitions(project, ['a'], list, 'soft', Math.random, prefs);
    expect(next.films[0]!.tracks.visual[0]!.transition!.name).toBe('fade');
  });

  it('toggles, keeps a name in one list only, and stores', () => {
    let p = togglePref({ favourite: [], banned: [] }, 'cube', 'favourite');
    p = togglePref(p, 'cube', 'banned');
    expect(p).toEqual({ favourite: [], banned: ['cube'] });
    expect(prefState(p, 'flip', '3D')).toBe('none');
    expect(prefState({ favourite: [], banned: ['3D'] }, 'flip', '3D')).toBe('banned');
    const store = new Map<string, string>();
    (globalThis as { localStorage?: unknown }).localStorage = { getItem: (k: string) => store.get(k) ?? null, setItem: (k: string, v: string) => void store.set(k, v) };
    setTransitionPrefs(p);
    expect(JSON.parse(store.get('muninn.transitionPrefs')!)).toEqual(p);
    expect(getTransitionPrefs()).toEqual(p);
    setTransitionPrefs({ favourite: [], banned: [] });
  });
});
