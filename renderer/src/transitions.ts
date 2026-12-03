// WebGL2 harness for gl-transitions shaders (GLSL ES 1.00 style: getFromColor / getToColor / progress / ratio).

export type ParamType = 'float' | 'int' | 'bool' | 'vec2' | 'vec3' | 'vec4' | 'ivec2';

export interface TransitionParamDef {
  type: ParamType;
  default: unknown;
}

export interface TransitionDef {
  name: string;
  license: string;
  author: string;
  /** Spanish display name and picker family (from transition-labels.es.json). */
  labelEs?: string | null;
  family?: string | null;
  tags: string[];
  params: Record<string, TransitionParamDef>;
  glsl: string;
  /** Catalogue only: mask file of a transition with an extra texture (relative to the lumas folder); the plan carries the real path. */
  texture?: string | null;
}

/** Name of the extra `sampler2D` a transition declares (luma, displacementMap...), or null when it needs none. */
export function textureSampler(def: TransitionDef): string | null {
  const stripped = def.glsl.replace(/\/\/[^\n]*/g, '').replace(/\/\*[\s\S]*?\*\//g, '');
  return /uniform\s+sampler2D\s+(\w+)\s*;/.exec(stripped)?.[1] ?? null;
}

/** Plain cross-fade: what a transition with a missing mask falls back to. */
export const FADE_FALLBACK: TransitionDef = {
  name: '_fadeFallback',
  license: 'MIT',
  author: 'Muninn',
  tags: [],
  params: {},
  glsl: 'vec4 transition(vec2 uv) { return mix(getFromColor(uv), getToColor(uv), progress); }',
};

export const VERTEX_SHADER = `#version 300 es
out vec2 _uv;
void main() {
  vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2));
  _uv = p;
  gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
}
`;

/** Wraps a gl-transitions body into a complete WebGL2 fragment shader. */
export function buildFragmentShader(def: TransitionDef): string {
  return `#version 300 es
precision highp float;
precision highp int;
uniform sampler2D _from;
uniform sampler2D _to;
uniform float progress;
uniform float ratio;
in vec2 _uv;
out vec4 _fragColor;
vec4 getFromColor(vec2 uv) { return texture(_from, uv); }
vec4 getToColor(vec2 uv) { return texture(_to, uv); }
#define texture2D texture
${def.glsl}
void main() {
  _fragColor = transition(_uv);
}
`;
}

export interface UniformCall {
  name: string;
  /** GL uniform function family: 'f' (float), 'i' (int), 'fv' (float vector), 'iv' (int vector). */
  kind: 'f' | 'i' | 'fv' | 'iv';
  values: number[];
}

const VECTOR_SIZE: Record<string, number> = { vec2: 2, vec3: 3, vec4: 4, ivec2: 2 };

/** Converts a JSON parameter value to the numbers a uniform call needs. */
export function coerceParam(type: ParamType, value: unknown): number[] {
  if (type === 'bool') {
    return [value === true || value === 1 || value === 'true' ? 1 : 0];
  }
  if (type === 'float' || type === 'int') {
    const n = Number(value);
    if (!Number.isFinite(n)) {
      throw new Error(`Invalid ${type} value: ${String(value)}`);
    }
    return [type === 'int' ? Math.round(n) : n];
  }
  const size = VECTOR_SIZE[type];
  if (size === undefined) {
    throw new Error(`Unsupported parameter type ${type}`);
  }
  if (!Array.isArray(value) || value.length !== size) {
    throw new Error(`Expected ${size} numbers for ${type}, got ${JSON.stringify(value)}`);
  }
  return value.map((v) => {
    const n = Number(v);
    if (!Number.isFinite(n)) {
      throw new Error(`Invalid number in ${type}: ${String(v)}`);
    }
    return type === 'ivec2' ? Math.round(n) : n;
  });
}

/** Uniform calls for a transition: plan overrides win over the shader defaults; unknown overrides are ignored. */
export function paramUniforms(def: TransitionDef, overrides: Record<string, unknown> = {}): UniformCall[] {
  const calls: UniformCall[] = [];
  for (const [name, p] of Object.entries(def.params)) {
    const raw = Object.prototype.hasOwnProperty.call(overrides, name) ? overrides[name] : p.default;
    const values = coerceParam(p.type, raw);
    let kind: UniformCall['kind'];
    if (p.type === 'float') {
      kind = 'f';
    } else if (p.type === 'int' || p.type === 'bool') {
      kind = 'i';
    } else if (p.type === 'ivec2') {
      kind = 'iv';
    } else {
      kind = 'fv';
    }
    calls.push({ name, kind, values });
  }
  return calls;
}

export function applyUniforms(gl: WebGL2RenderingContext, program: WebGLProgram, calls: UniformCall[]): void {
  for (const c of calls) {
    const loc = gl.getUniformLocation(program, c.name);
    if (!loc) {
      continue;
    }
    switch (c.kind) {
      case 'f':
        gl.uniform1f(loc, c.values[0] ?? 0);
        break;
      case 'i':
        gl.uniform1i(loc, c.values[0] ?? 0);
        break;
      case 'fv':
        if (c.values.length === 2) {
          gl.uniform2fv(loc, c.values);
        } else if (c.values.length === 3) {
          gl.uniform3fv(loc, c.values);
        } else {
          gl.uniform4fv(loc, c.values);
        }
        break;
      case 'iv':
        gl.uniform2iv(loc, c.values);
        break;
    }
  }
}
