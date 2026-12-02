// Lot 6g: image effects, particles, 3D transitions and imported shaders (logic that needs no GL context).
import { describe, expect, it } from 'vitest';
import { checkShaderSource, customEffectSource, FX_BY_ID, FX_CUSTOM_INDEX, FX_FAMILIES, FX_LIST, fxGlsl, parseShaderParams } from '../src/effects.js';
import { isNeutral, resolveLook } from '../src/look.js';
import { MAX_PARTICLES, PARTICLE_STYLES, particleCount, particleSpecOf } from '../src/particles.js';
import { listTransitions } from '../src/transitionLibrary.js';
import { buildFragmentShader } from '../src/transitions.js';
import { registerCustomShaders } from '../src/customShaders.js';
import { getTransition } from '../src/transitionLibrary.js';

describe('image effects', () => {
  it('there are more than 40, with unique ids and indices, grouped in the five families', () => {
    expect(FX_LIST.length).toBeGreaterThanOrEqual(40);
    expect(new Set(FX_LIST.map((f) => f.id)).size).toBe(FX_LIST.length);
    expect(FX_LIST.map((f) => f.index)).toEqual(FX_LIST.map((_, i) => i + 1));
    for (const f of FX_LIST) {
      expect(FX_FAMILIES).toContain(f.family);
      expect(f.label.length).toBeGreaterThan(2);
    }
    for (const family of FX_FAMILIES) {
      expect(FX_LIST.filter((f) => f.family === family).length).toBeGreaterThanOrEqual(5);
    }
  });

  it('every effect index has a branch in the shader', () => {
    const glsl = fxGlsl();
    for (const f of FX_LIST) {
      expect(glsl).toContain(`uFx == ${f.index}`);
    }
  });

  it('a clip choice wins over the film, "none" clears it and an unknown id does nothing', () => {
    const film = resolveLook(null, { fx: 'sketch', fxAmount: 0.4 });
    expect(film.fx).toBe(FX_BY_ID.get('sketch')?.index);
    expect(film.fxAmount).toBeCloseTo(0.4);
    const clip = resolveLook({ fx: 'kaleido-6' }, { fx: 'sketch', fxAmount: 0.4 });
    expect(clip.fx).toBe(FX_BY_ID.get('kaleido-6')?.index);
    expect(clip.fxAmount).toBe(FX_BY_ID.get('kaleido-6')?.amount);
    const none = resolveLook({ fx: 'none' }, { fx: 'sketch' });
    expect(none.fx).toBe(0);
    expect(resolveLook({ fx: 'nonsense' }, null).fx).toBe(0);
  });

  it('an effect makes the look non-neutral; an imported one uses the custom index', () => {
    expect(isNeutral(resolveLook(null, null))).toBe(true);
    expect(isNeutral(resolveLook({ fx: 'oil' }, null))).toBe(false);
    const custom = resolveLook({ fx: 'user:mi-efecto' }, null);
    expect(custom.fx).toBe(FX_CUSTOM_INDEX);
    expect(custom.fxCustom).toBe('user:mi-efecto');
  });
});

describe('imported shaders', () => {
  const good = `// @name Prueba
uniform float strength; // = 0.5
vec4 effect(vec2 uv) {
  vec4 c = getColor(uv);
  return vec4(mix(c.rgb, 1.0 - c.rgb, strength), 1.0);
}`;

  it('accepts a normal effect and finds its parameters', () => {
    expect(checkShaderSource(good).ok).toBe(true);
    expect(parseShaderParams(good)).toEqual([{ type: 'float', name: 'strength', default: 0.5 }]);
  });

  it('rejects directives, samplers, unbounded loops, discard, builtins and huge files', () => {
    const bad = (code: string): boolean => checkShaderSource(code).ok;
    expect(bad('#extension GL_OES_foo : enable\nvec4 effect(vec2 uv){return vec4(1.0);}')).toBe(false);
    expect(bad('uniform sampler2D tex;\nvec4 effect(vec2 uv){return texture(tex, uv);}')).toBe(false);
    expect(bad('vec4 effect(vec2 uv){ while (true) {} return vec4(1.0);}')).toBe(false);
    expect(bad('vec4 effect(vec2 uv){ for (int i = 0; i < n; i++) {} return vec4(1.0);}')).toBe(false);
    expect(bad('vec4 effect(vec2 uv){ discard; return vec4(1.0);}')).toBe(false);
    expect(bad('vec4 effect(vec2 uv){ return gl_FragCoord; }')).toBe(false);
    expect(bad('//' + 'x'.repeat(30000))).toBe(false);
    expect(bad('vec4 effect(vec2 uv){ for (int i = 0; i < 8; i++) {} return vec4(1.0);}')).toBe(true);
  });

  it('builds the effect source with its constants and the entry point', () => {
    const src = customEffectSource(good, parseShaderParams(good));
    expect(src).toContain('const float strength = 0.5;');
    expect(src).toContain('vec3 fxCustomApply');
    expect(fxGlsl(src)).toContain('getColor');
  });

  it('an imported transition is known to the renderer once registered and becomes a valid fragment shader', () => {
    const code = `uniform float amount; // = 0.3\nvec4 transition(vec2 uv) { return mix(getFromColor(uv), getToColor(uv), progress); }`;
    registerCustomShaders([{ id: 'user:mezcla', kind: 'transition', label: 'Mezcla', glsl: code }]);
    const def = getTransition('user:mezcla');
    expect(def.family).toBe('Mis efectos');
    expect(def.params.amount?.default).toBe(0.3);
    expect(buildFragmentShader(def)).toContain('transition(vec2 uv)');
  });
});

describe('particles', () => {
  it('has the eight styles with Spanish names and distinct shader indices', () => {
    expect(PARTICLE_STYLES.map((s) => s.id)).toEqual(['snow', 'rain', 'confetti', 'sparks', 'bubbles', 'petals', 'dust', 'hearts']);
    expect(new Set(PARTICLE_STYLES.map((s) => s.index)).size).toBe(8);
    expect(PARTICLE_STYLES.every((s) => s.label.length > 3)).toBe(true);
  });

  it('clamps what the user sets and counts particles from the density', () => {
    const spec = particleSpecOf('particles:rain', { density: 9, speed: 0, size: 100, seed: 4.7 });
    expect(spec).toMatchObject({ style: 'rain', density: 1, speed: 0.2, size: 2.5, seed: 4 });
    expect(particleCount(spec)).toBe(MAX_PARTICLES);
    expect(particleCount(particleSpecOf('particles:snow', { density: 0 }))).toBe(0);
    expect(particleSpecOf('particles:nope', null).style).toBe('snow');
  });
});

describe('3D transitions', () => {
  it('are in the library under the family "3D", tagged and with a Spanish name', () => {
    const list = listTransitions().filter((t) => t.family === '3D');
    expect(list.map((t) => t.labelEs)).toEqual(expect.arrayContaining(['Cubo 3D', 'Giro 3D', 'Rizo de página', 'Puerta 3D', 'Globo', 'Persiana 3D', 'Carrusel', 'Atravesar la foto', 'Tapa']));
    for (const t of list) {
      expect(t.tags).toContain('3d');
      expect(buildFragmentShader(t)).toContain('vec4 transition(vec2 uv)');
    }
  });
});
