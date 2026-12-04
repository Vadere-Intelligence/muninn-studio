import { describe, expect, it } from 'vitest';
import { buildFragmentShader, coerceParam, FADE_FALLBACK, paramUniforms, textureSampler } from '../src/transitions.js';
import { getTransition, getTransitionMask, listTransitions, registerTransitionMasks } from '../src/transitionLibrary.js';

describe('transition library', () => {
  it('only ships permissive licences; extra textures only on luma-style transitions that name a mask', () => {
    const lib = listTransitions();
    expect(lib.length).toBeGreaterThan(100);
    for (const t of lib) {
      expect(t.license).toMatch(/^(MIT|BSD [23] Clause|CC0-1\.0)$/);
      if (/uniform\s+sampler2D/.test(t.glsl)) {
        expect(t.texture).toMatch(/^lumas\/[\w-]+\.png$/);
      } else {
        expect(t.texture ?? null).toBeNull();
      }
    }
  });

  it('ships luma, displacement and the Cortinillas family with one sampler each', () => {
    expect(textureSampler(getTransition('luma'))).toBe('luma');
    expect(textureSampler(getTransition('displacement'))).toBe('displacementMap');
    const family = listTransitions().filter((t) => t.family === 'Cortinillas');
    expect(family.length).toBeGreaterThanOrEqual(30);
    for (const t of family) {
      expect(textureSampler(t)).toBe('luma');
      expect(t.labelEs).toBeTruthy();
      expect(buildFragmentShader(t)).toContain('uniform sampler2D luma;');
    }
    expect(textureSampler(getTransition('fade'))).toBeNull();
    expect(textureSampler(FADE_FALLBACK)).toBeNull();
  });

  it('keeps the mask paths of the plan', () => {
    registerTransitionMasks({ LumaSpiral: '/masks/spiral.png' });
    expect(getTransitionMask('LumaSpiral')).toBe('/masks/spiral.png');
    expect(getTransitionMask('nope')).toBeNull();
  });

  it('wraps a shader in a GLSL ES 3.00 harness', () => {
    const src = buildFragmentShader(getTransition('fade'));
    expect(src.startsWith('#version 300 es')).toBe(true);
    expect(src).toContain('getFromColor');
    expect(src).toContain('vec4 transition');
    expect(src).toContain('transition(_uv)');
  });

  it('ships the 24 own xfade-style X* transitions with unique names and labels and the wipe-like GLSL entry point', () => {
    const lib = listTransitions();
    const x = lib.filter((t) => /^X[A-Z]/.test(t.name));
    expect(x).toHaveLength(24);
    expect(lib).toHaveLength(196);
    expect(new Set(lib.map((t) => t.name)).size).toBe(lib.length);
    expect(new Set(lib.map((t) => t.labelEs)).size).toBe(lib.length);
    for (const t of x) {
      expect(t.author).toBe('Muninn');
      expect(t.license).toBe('MIT');
      expect(['Deslizamientos', 'Distorsión', 'Fundidos']).toContain(t.family);
      expect(t.tags.length).toBeGreaterThan(0);
      expect(t.glsl).toContain('vec4 transition(vec2 uv)');
      expect(buildFragmentShader(t)).toContain('transition(_uv)');
    }
  });

  it('has valid defaults for every parameter', () => {
    for (const t of listTransitions()) {
      expect(() => paramUniforms(t)).not.toThrow();
    }
  });
});

describe('parameter coercion', () => {
  it('handles scalars, bools and vectors', () => {
    expect(coerceParam('float', 1.5)).toEqual([1.5]);
    expect(coerceParam('int', 2.6)).toEqual([3]);
    expect(coerceParam('bool', true)).toEqual([1]);
    expect(coerceParam('bool', false)).toEqual([0]);
    expect(coerceParam('vec2', [0, 1])).toEqual([0, 1]);
    expect(coerceParam('ivec2', [2.2, 3.7])).toEqual([2, 4]);
  });

  it('rejects wrong shapes', () => {
    expect(() => coerceParam('vec2', [1])).toThrow();
    expect(() => coerceParam('float', 'x')).toThrow();
  });

  it('lets plan overrides win over defaults', () => {
    const def = getTransition('Directional');
    expect(paramUniforms(def)[0]).toMatchObject({ name: 'direction', kind: 'fv', values: [0, 1] });
    expect(paramUniforms(def, { direction: [1, 0] })[0]?.values).toEqual([1, 0]);
  });
});
