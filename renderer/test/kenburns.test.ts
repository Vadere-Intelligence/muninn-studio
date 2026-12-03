import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { naturalSeconds, cameraPathAt } from '../src/kenburns.js';
import { windowAt, type KenBurns, type PlanClip } from '../src/plan.js';

interface Case {
  name: string;
  frames: number;
  fps: number;
  kenBurns: KenBurns;
  naturalSeconds: number;
  expected: { frame: number; x: number; y: number; w: number; h: number }[];
}

const fixture = JSON.parse(readFileSync(new URL('../../tests/fixtures/kenburns-parity.json', import.meta.url), 'utf8')) as { cases: Case[] };

const r = (x: number, y: number, w: number) => ({ x, y, w, h: w });

describe('Ken Burns path: parity with Muninn.Core (KenBurnsPath.cs)', () => {
  for (const c of fixture.cases) {
    it(c.name, () => {
      for (const e of c.expected) {
        const w = cameraPathAt(c.kenBurns, e.frame, c.frames, c.fps);
        expect(w.x).toBeCloseTo(e.x, 9);
        expect(w.y).toBeCloseTo(e.y, 9);
        expect(w.w).toBeCloseTo(e.w, 9);
        expect(w.h).toBeCloseTo(e.h, 9);
      }
      expect(naturalSeconds(c.kenBurns)).toBeCloseTo(c.naturalSeconds, 9);
    });
  }
});

describe('Ken Burns path: behaviour', () => {
  const kb: KenBurns = { from: r(0, 0, 1), via: [r(0.3, 0.2, 0.5)], to: r(0.1, 0.1, 0.7), easing: 'ease-in-out', timing: [{}, { hold: 1 }, {}] };
  const clip = (k: KenBurns | null, frames = 151): PlanClip => ({ id: 'a', kind: 'photo', asset: '/x.png', assetWidth: 100, assetHeight: 100, startFrame: 0, frames, fit: 'cover', kenBurns: k });

  it('windowAt uses the old equal split when there is no timing', () => {
    const old: KenBurns = { from: r(0, 0, 1), via: [r(0.5, 0.5, 0.4)], to: r(0.2, 0.1, 0.8), easing: 'linear' };
    const w = windowAt(clip(old, 101), 50);
    expect(w.x).toBeCloseTo(0.5, 9);
    expect(w.w).toBeCloseTo(0.4, 9);
  });

  it('holds the window still for the pause', () => {
    let still = 0;
    let prev = windowAt(clip(kb), 0, 25);
    for (let f = 1; f < 151; f++) {
      const w = windowAt(clip(kb), f, 25);
      if (w.x === prev.x && w.y === prev.y && w.w === prev.w) {
        still++;
      }
      prev = w;
    }
    expect(still).toBeGreaterThanOrEqual(24);
    expect(still).toBeLessThanOrEqual(26);
  });

  it('a slow stretch takes longer than a normal one and a long pan longer than a tiny one', () => {
    const base: KenBurns = { from: r(0, 0, 0.5), to: r(0.5, 0, 0.5), easing: 'linear', timing: [{}, {}] };
    const slow: KenBurns = { ...base, timing: [{}, { speed: 0.5 }] };
    const tiny: KenBurns = { ...base, to: r(0.02, 0, 0.5) };
    expect(naturalSeconds(slow)).toBeGreaterThan(naturalSeconds(base));
    expect(naturalSeconds(base)).toBeGreaterThan(2 * naturalSeconds(tiny));
  });

  it('stays inside the picture', () => {
    const turn: KenBurns = { from: r(0, 0, 0.4), via: [r(0.6, 0.6, 0.4), r(0, 0.6, 0.4)], to: r(0.6, 0, 0.4), easing: 'ease-in-out', timing: [{}, { speed: 2 }, { speed: 0.5 }, {}] };
    for (let f = 0; f < 401; f++) {
      const w = cameraPathAt(turn, f, 401, 25);
      expect(w.x).toBeGreaterThanOrEqual(0);
      expect(w.y).toBeGreaterThanOrEqual(0);
      expect(w.x + w.w).toBeLessThanOrEqual(1 + 1e-12);
      expect(w.y + w.h).toBeLessThanOrEqual(1 + 1e-12);
    }
  });
});
