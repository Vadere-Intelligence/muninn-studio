import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { registerCustomShaders } from '../src/customShaders.js';
import { checkShaderSource, customEffectSource, fxGlsl, parseShaderParams } from '../src/effects.js';
import { withoutComments } from '../src/shaderText.js';
import { getTransition } from '../src/transitionLibrary.js';

const cases = JSON.parse(readFileSync(new URL('../../tests/fixtures/shader-text.json', import.meta.url), 'utf8')) as { code: string; plain: string | null }[];

describe('the text of an imported shader', () => {
  it.each(cases)('loses its comments as the engine reads them: $code', ({ code, plain }) => {
    expect(withoutComments(code)).toBe(plain);
  });

  it('is drawn without comments, so nothing hidden from the check gets there', () => {
    const effect = 'uniform float x; /*\nfloat z(){ while(true){} return 1.0; }\n// */\nvec4 effect(vec2 uv) { return vec4(x); } // while';
    expect(customEffectSource(effect, parseShaderParams(effect))).not.toContain('while');
    registerCustomShaders([{ id: 'user:oculto', kind: 'transition', glsl: 'uniform float x; // = 0.3\nvec4 transition(vec2 uv) { return getToColor(uv); } /* while */' }]);
    expect(getTransition('user:oculto').glsl).not.toContain('while');
    expect(getTransition('user:oculto').params.x?.default).toBe(0.3);
  });

  it('keeps what follows a parameter in its line', () => {
    const effect = 'uniform float x; float twice(float v) { return v * 2.0; }\nvec4 effect(vec2 uv) { return vec4(twice(x)); }';
    const source = customEffectSource(effect, parseShaderParams(effect));
    expect(source).toContain('float twice(float v)');
    expect(source).not.toContain('uniform float x');
  });

  it('goes in as it is written', () => {
    expect(fxGlsl("a $& b $' c $$")).toContain("a $& b $' c $$");
  });

  it('is what the first check looks at too', () => {
    expect(checkShaderSource('/* // */ float z(){ while(true){} return 1.0; }').ok).toBe(false);
    expect(checkShaderSource('wh\\\nile').ok).toBe(false);
  });
});
