import { describe, expect, it } from 'vitest';
import { buildFragmentShader, coerceParam, paramUniforms } from '../src/transitions.js';
import { getTransition, listTransitions } from '../src/transitionLibrary.js';

describe('transition library', () => {
  it('only ships permissive licences and no extra-texture shaders', () => {
    const lib = listTransitions();
    expect(lib.length).toBeGreaterThan(100);
    for (const t of lib) {
      expect(t.license).toMatch(/^(MIT|BSD [23] Clause)$/);
      expect(t.glsl).not.toMatch(/uniform\s+sampler2D/);
    }
    expect(lib.find((t) => t.name === 'luma')).toBeUndefined();
    expect(lib.find((t) => t.name === 'displacement')).toBeUndefined();
  });

  it('wraps a shader in a GLSL ES 3.00 harness', () => {
    const src = buildFragmentShader(getTransition('fade'));
    expect(src.startsWith('#version 300 es')).toBe(true);
    expect(src).toContain('getFromColor');
    expect(src).toContain('vec4 transition');
    expect(src).toContain('transition(_uv)');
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
