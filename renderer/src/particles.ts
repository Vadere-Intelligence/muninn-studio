// Particle overlays (snow, rain, confetti, sparks, bubbles, petals, dust, hearts). Stateless on purpose: the position of particle i at time t is a pure
// function of (seed, i, t), computed in the vertex shader, so the live preview, a thumbnail and the export draw the same frame and a seek costs nothing.

export type ParticleStyle = 'snow' | 'rain' | 'confetti' | 'sparks' | 'bubbles' | 'petals' | 'dust' | 'hearts';

export interface ParticleSpec {
  style: ParticleStyle;
  /** 0..1, how many particles (up to MAX_PARTICLES). */
  density: number;
  /** 0.2..3, how fast they move (1 = natural). */
  speed: number;
  /** 0.4..2.5, how big they are (1 = natural). */
  size: number;
  /** `#rrggbb`; null/empty = the style's own colours. */
  color?: string | null;
  /** Makes two particle layers differ; the same seed always gives the same particles. */
  seed: number;
}

export interface ParticleStyleDef {
  id: ParticleStyle;
  /** Spanish name shown in the app. */
  label: string;
  /** Shader switch value. */
  index: number;
  density: number;
  speed: number;
  size: number;
  /** Colour the style starts with (the colour picker's default); null = multicolour. */
  color: string | null;
  /** Particles add light (sparks) instead of covering the picture. */
  additive: boolean;
}

export const MAX_PARTICLES = 420;

export const PARTICLE_STYLES: ParticleStyleDef[] = [
  { id: 'snow', label: 'Nieve', index: 0, density: 0.55, speed: 1, size: 1, color: '#ffffff', additive: false },
  { id: 'rain', label: 'Lluvia', index: 1, density: 0.7, speed: 1, size: 1, color: '#bcd4ee', additive: false },
  { id: 'confetti', label: 'Confeti', index: 2, density: 0.3, speed: 1, size: 1, color: null, additive: false },
  { id: 'sparks', label: 'Chispas', index: 3, density: 0.4, speed: 1, size: 1, color: '#ffb347', additive: true },
  { id: 'bubbles', label: 'Burbujas', index: 4, density: 0.18, speed: 1, size: 1, color: '#d9f1ff', additive: false },
  { id: 'petals', label: 'Pétalos', index: 5, density: 0.22, speed: 1, size: 1, color: '#ffb7c9', additive: false },
  { id: 'dust', label: 'Motas de polvo', index: 6, density: 0.45, speed: 1, size: 1, color: '#fff2cf', additive: true },
  { id: 'hearts', label: 'Corazones', index: 7, density: 0.1, speed: 1, size: 1, color: '#ff4d6d', additive: false },
];

export const PARTICLE_BY_ID: ReadonlyMap<string, ParticleStyleDef> = new Map(PARTICLE_STYLES.map((s) => [s.id, s]));

/** Source string of a particle overlay item. */
export const PARTICLE_PREFIX = 'particles:';

export function particleSpecOf(source: string, spec: Partial<ParticleSpec> | null | undefined): ParticleSpec {
  const id = (spec?.style ?? source.replace(PARTICLE_PREFIX, '')) as ParticleStyle;
  const def = PARTICLE_BY_ID.get(id) ?? (PARTICLE_STYLES[0] as ParticleStyleDef);
  const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));
  return {
    style: def.id,
    density: clamp(spec?.density ?? def.density, 0, 1),
    speed: clamp(spec?.speed ?? def.speed, 0.2, 3),
    size: clamp(spec?.size ?? def.size, 0.4, 2.5),
    color: spec?.color ?? null,
    seed: Math.trunc(spec?.seed ?? 1),
  };
}

export function particleCount(spec: ParticleSpec): number {
  return Math.round(spec.density * MAX_PARTICLES);
}

export const PARTICLE_VS = `#version 300 es
precision highp float;
precision highp int;
uniform vec2 uFrame;
uniform float uTime;
uniform float uSpeed;
uniform float uSize;
uniform float uSeed;
uniform int uStyle;
uniform int uCount;
out vec2 vq;
out vec4 vRand;
out float vAlpha;
out float vLife;

float h1(float n) {
  uint x = uint(int(n) + 7919) * 2654435761u;
  x ^= x >> 16;
  x *= 0x7feb352du;
  x ^= x >> 15;
  x *= 0x846ca68bu;
  x ^= x >> 16;
  return float(x) * (1.0 / 4294967295.0);
}
vec2 rot(vec2 p, float a) {
  float c = cos(a);
  float s = sin(a);
  return vec2(c * p.x - s * p.y, s * p.x + c * p.y);
}
void main() {
  int id = gl_InstanceID;
  vec2 corner = vec2(float(gl_VertexID & 1), float((gl_VertexID >> 1) & 1)) * 2.0 - 1.0;
  vq = corner;
  float fi = float(id);
  float base = uSeed * 100003.0 + fi * 8.0;
  vec4 r = vec4(h1(base), h1(base + 1.0), h1(base + 2.0), h1(base + 3.0));
  vRand = r;
  vAlpha = id < uCount ? 1.0 : 0.0;
  float aspect = uFrame.x / uFrame.y;
  float t = uTime * uSpeed;
  vec2 pos;
  vec2 size;
  float angle = 0.0;
  float unit = 0.011 * uSize;
  vLife = 1.0;
  if (uStyle == 0) {
    float depth = 0.35 + 0.65 * r.z;
    float fall = 0.07 + 0.09 * depth;
    pos.y = fract(r.y + t * fall);
    pos.x = r.x + 0.03 * sin(t * (0.6 + r.w) + r.x * 40.0) * depth;
    size = vec2(unit * (0.35 + 1.0 * depth));
    vAlpha *= 0.45 + 0.55 * depth;
  } else if (uStyle == 1) {
    float fall = 0.9 + 0.5 * r.z;
    pos.y = fract(r.y + t * fall);
    pos.x = fract(r.x + t * fall * 0.12);
    size = vec2(unit * 0.11, unit * (2.0 + 1.8 * r.w));
    angle = -0.12;
    vAlpha *= 0.45 + 0.4 * r.z;
  } else if (uStyle == 2) {
    float fall = 0.14 + 0.1 * r.z;
    pos.y = fract(r.y + t * fall);
    pos.x = r.x + 0.05 * sin(t * 1.3 * (0.6 + r.w) + r.z * 30.0);
    float flip = cos(t * (2.0 + 3.0 * r.w) + r.z * 20.0);
    size = vec2(unit * 0.55 * (0.25 + 0.75 * abs(flip)), unit * 0.95);
    angle = r.w * 6.283 + t * (r.z - 0.5) * 3.0;
  } else if (uStyle == 3) {
    float life = fract(t * (0.2 + 0.25 * r.z) + r.y);
    pos.y = 1.0 - 0.05 - life * (0.45 + 0.4 * r.w);
    pos.x = r.x + (r.z - 0.5) * 0.18 * life + 0.025 * sin(life * 12.0 + r.w * 20.0);
    size = vec2(unit * (0.9 + 1.4 * r.w) * (1.0 - 0.5 * life));
    vAlpha *= (1.0 - life) * smoothstep(0.0, 0.06, life);
  } else if (uStyle == 4) {
    float rise = 0.06 + 0.09 * r.z;
    pos.y = fract(r.y - t * rise);
    pos.x = r.x + 0.03 * sin(t * (0.7 + r.w) + r.x * 25.0);
    size = vec2(unit * (1.0 + 2.6 * r.w));
    vAlpha *= 0.65;
  } else if (uStyle == 5) {
    float fall = 0.09 + 0.07 * r.z;
    pos.y = fract(r.y + t * fall);
    pos.x = r.x + 0.07 * sin(t * (0.5 + r.w) + r.z * 40.0);
    float flip = 0.55 + 0.45 * cos(t * (1.5 + 2.0 * r.w) + r.x * 30.0);
    size = vec2(unit * 1.5 * flip, unit * 0.95);
    angle = r.w * 6.283 + sin(t * (0.8 + r.z)) * 1.2;
  } else if (uStyle == 6) {
    pos = vec2(r.x + 0.04 * sin(t * (0.15 + 0.2 * r.z) + r.y * 30.0), r.y + 0.04 * cos(t * (0.12 + 0.2 * r.w) + r.x * 30.0));
    pos = fract(pos);
    size = vec2(unit * (0.6 + 1.7 * r.w));
    vAlpha *= (0.35 + 0.65 * (0.5 + 0.5 * sin(t * (0.7 + r.z * 1.5) + r.x * 60.0))) * (0.35 + 0.65 * r.z);
  } else {
    float rise = 0.07 + 0.08 * r.z;
    pos.y = fract(r.y - t * rise);
    pos.x = r.x + 0.04 * sin(t * (0.8 + r.w) + r.z * 40.0);
    size = vec2(unit * (0.8 + 1.1 * r.w));
    angle = sin(t * (0.9 + r.z) + r.x * 20.0) * 0.4;
    vAlpha *= smoothstep(0.0, 0.08, pos.y) * (1.0 - smoothstep(0.82, 1.0, pos.y)) * 0.9;
  }
  // pos: x 0..1 left to right, y 0..1 top to bottom; size is in units of the frame height.
  vec2 local = rot(corner * size, angle);
  vec2 ndc = vec2(pos.x * 2.0 - 1.0, 1.0 - pos.y * 2.0) + vec2(local.x / aspect, -local.y) * 2.0;
  gl_Position = vec4(ndc, 0.0, 1.0);
}
`;

export const PARTICLE_FS = `#version 300 es
precision highp float;
precision highp int;
uniform int uStyle;
uniform vec3 uColor;
uniform float uUseColor;
uniform float uAlpha;
in vec2 vq;
in vec4 vRand;
in float vAlpha;
out vec4 o;
vec3 hue(float h) {
  return clamp(abs(fract(h + vec3(0.0, 0.6667, 0.3333)) * 6.0 - 3.0) - 1.0, 0.0, 1.0);
}
void main() {
  if (vAlpha <= 0.0) {
    discard;
  }
  float d = length(vq);
  float a = 0.0;
  vec3 col = mix(vec3(1.0), uColor, uUseColor);
  if (uStyle == 0 || uStyle == 6) {
    a = smoothstep(1.0, uStyle == 0 ? 0.35 : 0.0, d);
  } else if (uStyle == 1) {
    a = smoothstep(1.0, 0.2, abs(vq.x)) * smoothstep(1.0, 0.6, abs(vq.y));
  } else if (uStyle == 2) {
    a = 1.0;
    col = mix(hue(vRand.w * 3.7 + vRand.x), uColor, uUseColor);
    col *= 0.85 + 0.15 * vq.y;
  } else if (uStyle == 3) {
    a = smoothstep(1.0, 0.0, d);
    a = a * a;
    col = mix(vec3(1.0, 0.8 + 0.2 * vRand.z, 0.45 + 0.3 * vRand.w), uColor, uUseColor);
  } else if (uStyle == 4) {
    float ring = smoothstep(0.82, 0.96, d) * (1.0 - smoothstep(0.96, 1.0, d));
    float body = (1.0 - smoothstep(0.9, 1.0, d)) * 0.14;
    float glint = smoothstep(0.3, 0.0, length(vq - vec2(-0.38, -0.4))) * 0.9;
    a = clamp(ring * 0.75 + body + glint, 0.0, 1.0);
  } else if (uStyle == 5) {
    vec2 p = vq;
    float e = length(vec2(p.x * 0.9, p.y * 1.15 - 0.05 * p.x * p.x)) ;
    a = smoothstep(1.0, 0.9, e);
    col = mix(col, vec3(1.0), 0.25 * (1.0 - e));
    col *= 0.85 + 0.15 * vRand.z;
  } else {
    vec2 p = vec2(vq.x * 1.15, -vq.y * 1.15 + 0.25);
    float x = abs(p.x);
    float heart = pow(x * x + p.y * p.y - 0.62, 3.0) - x * x * p.y * p.y * p.y;
    a = 1.0 - smoothstep(-0.02, 0.05, heart);
    col *= 0.9 + 0.2 * vRand.z;
  }
  a *= vAlpha * uAlpha;
  o = vec4(col * a, a);
}
`;
