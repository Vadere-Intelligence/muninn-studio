// Checks of imported shaders: link errors are reported like compile errors, and the macros of an imported effect do not leak into the rest of the layer shader.
import { describe, expect, it } from 'vitest';
import { customEffectSource } from '../src/effects.js';
import { programError } from '../src/shaderCheck.js';

/** A WebGL2 stand-in whose compiler and linker give the answers asked for. */
function fakeGl(answers: { compile?: boolean; compileLog?: string; link?: boolean; linkLog?: string }): { gl: WebGL2RenderingContext; linked: () => number; deleted: () => number } {
  let links = 0;
  let deletes = 0;
  const gl = {
    VERTEX_SHADER: 1,
    FRAGMENT_SHADER: 2,
    COMPILE_STATUS: 3,
    LINK_STATUS: 4,
    createShader: () => ({}),
    shaderSource: () => undefined,
    compileShader: () => undefined,
    getShaderParameter: () => answers.compile ?? true,
    getShaderInfoLog: () => answers.compileLog ?? '',
    deleteShader: () => {
      deletes++;
    },
    createProgram: () => ({}),
    attachShader: () => undefined,
    linkProgram: () => {
      links++;
    },
    getProgramParameter: () => answers.link ?? true,
    getProgramInfoLog: () => answers.linkLog ?? '',
    deleteProgram: () => undefined,
  };
  return { gl: gl as unknown as WebGL2RenderingContext, linked: () => links, deleted: () => deletes };
}

describe('programError', () => {
  it('links the program and reports a link error (a function declared but never defined)', () => {
    const { gl, linked, deleted } = fakeGl({ link: false, linkLog: "ERROR: Function 'helper' declared but not defined\n" });
    expect(programError(gl, 'vs', 'fs')).toBe("ERROR: Function 'helper' declared but not defined");
    expect(linked()).toBe(1);
    expect(deleted()).toBe(2);
  });

  it('reports the first error line of a compile error and does not link', () => {
    const { gl, linked } = fakeGl({ compile: false, compileLog: "WARNING: x\nERROR: 0:12: 'foo' : undeclared identifier\nERROR: 0:13: more\n" });
    expect(programError(gl, 'vs', 'fs')).toBe("ERROR: 0:12: 'foo' : undeclared identifier");
    expect(linked()).toBe(0);
  });

  it('is null when it compiles and links', () => {
    expect(programError(fakeGl({}).gl, 'vs', 'fs')).toBeNull();
  });
});

describe('imported effects', () => {
  it('undefines amount, time and ratio right after the user code', () => {
    const glsl = customEffectSource('vec4 effect(vec2 uv) {\n  return getColor(uv) * amount;\n}', []);
    const body = glsl.indexOf('return getColor(uv) * amount;');
    for (const name of ['amount', 'time', 'ratio']) {
      const define = glsl.indexOf(`#define ${name} `);
      const undef = glsl.indexOf(`#undef ${name}`);
      expect(define, name).toBeGreaterThanOrEqual(0);
      expect(define, name).toBeLessThan(body);
      expect(undef, name).toBeGreaterThan(body);
      expect(undef, name).toBeLessThan(glsl.indexOf('vec3 fxCustomApply'));
    }
  });
});
