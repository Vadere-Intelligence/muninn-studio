// Muninn's own "X*" transitions: the classic wipe / slice / cover / reveal / squeeze / soft-fade families that FFmpeg's `xfade` offers and the
// gl-transitions catalogue lacks. Written from scratch in GLSL from the visual idea (gl-transitions style: `vec4 transition(vec2 uv)`, uv origin
// bottom-left, `ratio` = width / height, exactly A at progress 0 and exactly B at progress 1). Merged by vendor-transitions.mjs; MIT like the project.

const def = (name, labelEs, family, tags, glsl) => ({ name, license: 'MIT', author: 'Muninn', labelEs, family, tags, params: {}, glsl });

// Diagonal hard-edge wipes from one corner, 45 degrees on screen whatever the aspect ratio.
const CORNERS = [
  ['TL', 'Diagonal desde arriba a la izquierda', 0, 1],
  ['TR', 'Diagonal desde arriba a la derecha', 1, 1],
  ['BL', 'Diagonal desde abajo a la izquierda', 0, 0],
  ['BR', 'Diagonal desde abajo a la derecha', 1, 0],
];
const diagonals = CORNERS.map(([id, label, cx, cy]) =>
  def(`XDiag${id}`, label, 'Deslizamientos', ['wipe', 'diagonal'], `
vec4 transition(vec2 uv) {
  vec2 corner = vec2(${cx}.0, ${cy}.0);
  vec2 n = normalize(vec2(${cx === 0 ? '1.0' : '-1.0'}, ${cy === 0 ? '1.0' : '-1.0'}));
  vec2 v = vec2((uv.x - corner.x) * ratio, uv.y - corner.y);
  float total = (ratio + 1.0) * 0.70710678;
  float c = dot(v, n) / total;
  float e = 0.008;
  float a = progress * (1.0 + 2.0 * e) - e;
  float m = smoothstep(a - e, a + e, c);
  return mix(getToColor(uv), getFromColor(uv), m);
}`));

// Staggered slices: strips of B grow one after another, alternating direction. Columns grow vertically, rows horizontally.
const slice = (id, label, columns, reverse, tag) =>
  def(`XSlice${id}`, label, 'Deslizamientos', ['slices', 'stripes', 'wipe', tag], `
vec4 transition(vec2 uv) {
  float n = ${columns ? '12.0' : '7.0'};
  float k = 0.9;
  float cell = ${columns ? 'uv.x' : 'uv.y'} * n;
  float i = floor(cell);
  float t = (i + 0.5) / n;
  float s = ${reverse ? '1.0 - t' : 't'};
  float local = clamp(progress * (1.0 + k) - s * k, 0.0, 1.0);
  local = local * local * (3.0 - 2.0 * local);
  bool odd = mod(i, 2.0) > 0.5;
  float along = ${columns ? 'uv.y' : 'uv.x'};
  if (odd) {
    along = 1.0 - along;
  }
  bool isB = along >= 1.0 - local && local > 0.0;
  return isB ? getToColor(uv) : getFromColor(uv);
}`);
const slices = [
  slice('HL', 'Tiras verticales desde la izquierda', true, false, 'vertical'),
  slice('HR', 'Tiras verticales desde la derecha', true, true, 'vertical'),
  slice('VU', 'Tiras horizontales desde abajo', false, false, 'horizontal'),
  slice('VD', 'Tiras horizontales desde arriba', false, true, 'horizontal'),
];

// Cover: B slides in over a still A (soft shadow on A). Reveal: A slides away from a still B (shadow on B). `s` = side the motion starts from.
const SIDES = [
  ['Left', 'hacia la izquierda', 1, 0, 'horizontal'],
  ['Right', 'hacia la derecha', -1, 0, 'horizontal'],
  ['Up', 'hacia arriba', 0, -1, 'vertical'],
  ['Down', 'hacia abajo', 0, 1, 'vertical'],
];
const HEAD = (sx, sy) => `
vec4 transition(vec2 uv) {
  vec2 s = vec2(${sx}.0, ${sy}.0);
  float along = dot(uv - 0.5, s) + 0.5;
  float e = 1.0 - progress;
  float fade = smoothstep(0.0, 0.08, progress) * smoothstep(0.0, 0.08, 1.0 - progress);`;
const covers = SIDES.map(([id, label, sx, sy, tag]) =>
  def(`XCover${id}`, `Tapar ${label}`, 'Deslizamientos', ['slide', 'cover', tag], `${HEAD(sx, sy)}
  if (along >= e) {
    return getToColor(clamp(uv - s * e, 0.0, 1.0));
  }
  float shade = 1.0 - 0.45 * fade * (1.0 - smoothstep(0.0, 0.14, e - along));
  return vec4(getFromColor(uv).rgb * shade, 1.0);
}`));
const reveals = SIDES.map(([id, label, sx, sy, tag]) =>
  def(`XReveal${id}`, `Destapar ${label}`, 'Deslizamientos', ['slide', 'reveal', tag], `${HEAD(sx, sy)}
  if (along < e) {
    return getFromColor(clamp(uv + s * progress, 0.0, 1.0));
  }
  float shade = 1.0 - 0.45 * fade * (1.0 - smoothstep(0.0, 0.14, along - e));
  return vec4(getToColor(uv).rgb * shade, 1.0);
}`));

// Soft wipes: a wide gradient edge travels across the picture.
const smooth = SIDES.map(([id, label, sx, sy, tag]) =>
  def(`XSmooth${id}`, `Barrido difuminado ${label}`, 'Deslizamientos', ['wipe', 'blend', tag], `
vec4 transition(vec2 uv) {
  vec2 s = vec2(${sx}.0, ${sy}.0);
  float c = 1.0 - (dot(uv - 0.5, s) + 0.5);
  float w = 0.4;
  float a = progress * (1.0 + w);
  float m = clamp((a - c) / w, 0.0, 1.0);
  m = m * m * (3.0 - 2.0 * m);
  return mix(getFromColor(uv), getToColor(uv), m);
}`));

// Squeeze: A is squeezed to a line through the centre while B settles from a slight zoom behind it.
const squeeze = (id, label, tag, axis) =>
  def(`XSqueeze${id}`, label, 'Distorsión', ['squeeze', tag], `
vec4 transition(vec2 uv) {
  if (progress >= 1.0) {
    return getToColor(uv);
  }
  float p = progress * progress * (3.0 - 2.0 * progress);
  float k = max(1.0 - p, 0.0001);
  vec2 q = uv;
  q.${axis} = (uv.${axis} - 0.5) / k + 0.5;
  if (q.${axis} >= 0.0 && q.${axis} <= 1.0) {
    return getFromColor(q);
  }
  float z = 1.0 + 0.12 * (1.0 - p);
  return vec4(getToColor(clamp((uv - 0.5) / z + 0.5, 0.0, 1.0)).rgb, 1.0);
}`);
const squeezes = [squeeze('H', 'Encoger a lo ancho', 'horizontal', 'x'), squeeze('V', 'Encoger a lo alto', 'vertical', 'y')];

const fades = [
  def('XFadeFast', 'Fundido rápido', 'Fundidos', ['fade', 'blend'], `
vec4 transition(vec2 uv) {
  float m = 1.0 - pow(1.0 - progress, 3.0);
  return mix(getFromColor(uv), getToColor(uv), m);
}`),
  def('XFadeSlow', 'Fundido lento', 'Fundidos', ['fade', 'blend'], `
vec4 transition(vec2 uv) {
  float m = smoothstep(0.15, 0.85, progress);
  return mix(getFromColor(uv), getToColor(uv), m);
}`),
];

export const TRANSITIONS_X = [...diagonals, ...slices, ...covers, ...reveals, ...smooth, ...squeezes, ...fades];
