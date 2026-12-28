// Image effects ("Efectos"): 46 one-click looks organised by family (colour, drawing, lens, mirror, retro). Each is plain data here plus GLSL (FX_GLSL)
// that the layer shader of renderer.ts includes, so the live preview, the thumbnails of the picker and the export draw exactly the same pixels.
// Some effects move the sampling coordinate (`fxWarp`: mirror, kaleidoscope, swirl, glitch...), the others recolour or filter the graded pixel
// (`fxColor`: duotone, sketch, oil, halftone...). Everything is deterministic: the only inputs are the picture, the effect amount, the clip time and the frame number.

import { rtext } from './locale.js';
import { withoutComments } from './shaderText.js';

export type FxFamily = 'Color' | 'Dibujo' | 'Lente' | 'Espejo' | 'Retro';

export interface FxDef {
  id: string;
  /** Spanish name shown in the app. */
  label: string;
  family: FxFamily;
  /** Index the shader switches on (1-based; 0 is "no effect"). */
  index: number;
  /** Amount the effect starts with (0..1). Colour effects blend with the picture by it, geometric ones scale their strength with it. */
  amount: number;
  /** The effect moves pixels (`fxWarp`), so it needs no neighbour taps of its own. */
  warp?: boolean;
}

export const FX_FAMILIES: FxFamily[] = ['Color', 'Dibujo', 'Lente', 'Espejo', 'Retro'];

const F = (index: number, id: string, label: string, family: FxFamily, amount = 1, warp = false): FxDef => ({ id, label, family, index, amount, warp });

export const FX_LIST: FxDef[] = [
  // Color
  F(1, 'duo-ocean', 'Dúo océano', 'Color', 1),
  F(2, 'duo-sunset', 'Dúo atardecer', 'Color', 1),
  F(3, 'duo-forest', 'Dúo bosque', 'Color', 1),
  F(4, 'posterize', 'Posterizar', 'Color', 1),
  F(5, 'solarize', 'Solarizar', 'Color', 1),
  F(6, 'negative', 'Negativo', 'Color', 1),
  F(7, 'thermal', 'Térmico', 'Color', 1),
  F(8, 'night', 'Visión nocturna', 'Color', 1),
  F(9, 'blueprint', 'Plano azul', 'Color', 1),
  F(10, 'cross', 'Proceso cruzado', 'Color', 1),
  F(11, 'popart', 'Pop art', 'Color', 1),
  F(12, 'bleach', 'Cine desteñido', 'Color', 1),
  // Dibujo
  F(13, 'sketch', 'Lápiz', 'Dibujo', 1),
  F(14, 'edges', 'Contornos', 'Dibujo', 1),
  F(15, 'neon', 'Neón', 'Dibujo', 1),
  F(16, 'emboss', 'Relieve', 'Dibujo', 1),
  F(17, 'comic', 'Cómic', 'Dibujo', 1),
  F(18, 'hatch', 'Rayado', 'Dibujo', 1),
  F(19, 'oil', 'Óleo', 'Dibujo', 1),
  F(20, 'watercolor', 'Acuarela', 'Dibujo', 1),
  F(21, 'halftone', 'Tramado', 'Dibujo', 1),
  F(22, 'pixel', 'Píxeles', 'Dibujo', 0.6, true),
  F(23, 'tiles', 'Baldosas', 'Dibujo', 1),
  F(24, 'dots', 'Puntos de color', 'Dibujo', 1),
  // Lente
  F(25, 'tiltshift', 'Maqueta', 'Lente', 1),
  F(26, 'chroma', 'Aberración', 'Lente', 0.7),
  F(27, 'fisheye', 'Ojo de pez', 'Lente', 0.7, true),
  F(28, 'bulge', 'Lupa', 'Lente', 0.7, true),
  F(29, 'pinch', 'Pellizco', 'Lente', 0.7, true),
  F(30, 'swirl', 'Remolino', 'Lente', 0.7, true),
  F(31, 'zoomblur', 'Zoom radial', 'Lente', 0.7),
  F(32, 'motion', 'Movimiento', 'Lente', 0.7),
  F(33, 'ripple', 'Ondas', 'Lente', 0.7, true),
  F(34, 'dream', 'Ensueño', 'Lente', 0.8),
  // Espejo
  F(35, 'mirror-h', 'Espejo horizontal', 'Espejo', 1, true),
  F(36, 'mirror-v', 'Espejo vertical', 'Espejo', 1, true),
  F(37, 'mirror-4', 'Espejo cuádruple', 'Espejo', 1, true),
  F(38, 'kaleido-6', 'Caleidoscopio', 'Espejo', 1, true),
  F(39, 'kaleido-8', 'Caleidoscopio fino', 'Espejo', 1, true),
  F(40, 'tile', 'Mosaico 2×2', 'Espejo', 1, true),
  // Retro
  F(41, 'glitch', 'Glitch', 'Retro', 0.7, true),
  F(42, 'vhs', 'VHS', 'Retro', 0.8, true),
  F(43, 'tv', 'Televisor', 'Retro', 0.8, true),
  F(44, 'rgbsplit', 'Fantasma RGB', 'Retro', 0.7),
  F(45, 'ghost', 'Doble exposición', 'Retro', 0.8),
  F(46, 'led', 'Pantalla LED', 'Retro', 1),
];

export const FX_BY_ID: ReadonlyMap<string, FxDef> = new Map(FX_LIST.map((f) => [f.id, f]));

/** Prefix of the id of an effect imported by the user ("Mis efectos"). */
export const USER_FX_PREFIX = 'user:';

/**
 * Declarations and functions of the effects (WebGL2 / GLSL ES 3.00). Needs LOOK_GLSL, `uSrc`, `gLod`, `tone()` and the globals `gE`
 * (layout coordinate, 0..1, top-left origin) and `uOutAspect`. `fxCustom` is replaced by the code of an imported effect (see `customEffectSource`).
 */
export const FX_GLSL = `
uniform int uFx;
uniform float uFxAmount;
vec2 gE = vec2(0.5);

float fxL(vec2 tc) {
  return lkLuma(srcLod(tc, gLod).rgb);
}
vec3 fxTap(vec2 tc) {
  return tone(srcLod(tc, gLod).rgb);
}
// Size of one step of a neighbourhood effect: 1/720 of the picture height, so a thumbnail and the export draw the same strokes.
vec2 fxStep() {
  return vec2(uTexSize.y / uTexSize.x, 1.0) / 720.0;
}
float fxEdge(vec2 tc, vec2 st) {
  float tl = fxL(tc + vec2(-st.x, -st.y));
  float t = fxL(tc + vec2(0.0, -st.y));
  float tr = fxL(tc + vec2(st.x, -st.y));
  float l = fxL(tc + vec2(-st.x, 0.0));
  float r = fxL(tc + vec2(st.x, 0.0));
  float bl = fxL(tc + vec2(-st.x, st.y));
  float b = fxL(tc + vec2(0.0, st.y));
  float br = fxL(tc + vec2(st.x, st.y));
  float gx = (tr + 2.0 * r + br) - (tl + 2.0 * l + bl);
  float gy = (bl + 2.0 * b + br) - (tl + 2.0 * t + tr);
  return length(vec2(gx, gy));
}
vec3 fxDuo(vec3 g, vec3 lo, vec3 hi) {
  return mix(lo, hi, smoothstep(0.04, 0.96, lkLuma(g)));
}
vec3 fxHeat(float l) {
  vec3 c = mix(vec3(0.02, 0.0, 0.25), vec3(0.55, 0.0, 0.55), smoothstep(0.0, 0.25, l));
  c = mix(c, vec3(0.95, 0.15, 0.1), smoothstep(0.25, 0.5, l));
  c = mix(c, vec3(1.0, 0.85, 0.1), smoothstep(0.5, 0.78, l));
  return mix(c, vec3(1.0), smoothstep(0.78, 1.0, l));
}
// Kuwahara filter: the mean of the quietest of four quadrants gives the flat, brushed look of paint.
vec3 fxKuwahara(vec2 tc, vec2 st, float spread) {
  vec3 best = vec3(0.0);
  float bestVar = 1e9;
  for (int q = 0; q < 4; q++) {
    vec2 sg = vec2(q == 0 || q == 3 ? -1.0 : 1.0, q < 2 ? -1.0 : 1.0);
    vec3 sum = vec3(0.0);
    float sum2 = 0.0;
    for (int i = 0; i < 3; i++) {
      for (int j = 0; j < 3; j++) {
        vec3 s = fxTap(tc + sg * vec2(float(i), float(j)) * st * spread);
        sum += s;
        float l = lkLuma(s);
        sum2 += l * l;
      }
    }
    vec3 mean = sum / 9.0;
    float lm = lkLuma(mean);
    float v = sum2 / 9.0 - lm * lm;
    if (v < bestVar) {
      bestVar = v;
      best = mean;
    }
  }
  return best;
}

// Moves the sampling coordinate (layout space, 0..1, top-left origin) for the effects that distort the picture.
vec2 fxWarp(vec2 e) {
  if (uFx == 0) {
    return e;
  }
  float a = uFxAmount;
  vec2 asp = vec2(uOutAspect, 1.0);
  vec2 d = (e - 0.5) * asp;
  float rmax = 0.5 * length(asp);
  float rn = clamp(length(d) / rmax, 0.0, 1.0);
  vec2 res = e;
  if (uFx == 22) {
    float cells = mix(260.0, 22.0, a);
    vec2 g = vec2(cells * uOutAspect, cells);
    res = (floor(e * g) + 0.5) / g;
  } else if (uFx == 27) {
    res = 0.5 + d * pow(max(rn, 1e-4), a * 0.5) / asp;
  } else if (uFx == 28) {
    res = 0.5 + d * (1.0 - a * 0.7 * (1.0 - rn) * (1.0 - rn)) / asp;
  } else if (uFx == 29) {
    res = 0.5 + d * (1.0 + a * 0.9 * (1.0 - rn) * (1.0 - rn)) / asp;
  } else if (uFx == 30) {
    float ang = a * 1.8 * (1.0 - rn) * (1.0 - rn);
    float cs = cos(ang);
    float sn = sin(ang);
    res = 0.5 + vec2(cs * d.x - sn * d.y, sn * d.x + cs * d.y) / asp;
  } else if (uFx == 33) {
    res = e + vec2(sin(e.y * 34.0 + uTime * 3.0), cos(e.x * 34.0 * uOutAspect + uTime * 3.0)) * 0.011 * a;
  } else if (uFx == 35) {
    res.x = 0.5 - abs(e.x - 0.5);
  } else if (uFx == 36) {
    res.y = 0.5 - abs(e.y - 0.5);
  } else if (uFx == 37) {
    res = 0.5 - abs(e - 0.5);
  } else if (uFx == 38 || uFx == 39) {
    float n = uFx == 38 ? 6.0 : 8.0;
    float seg = 6.2831853 / n;
    float ang = atan(d.y, d.x) + uTime * 0.12;
    ang = abs(mod(ang, seg) - seg * 0.5);
    float r = length(d) * 0.85;
    res = 0.5 + vec2(cos(ang), sin(ang)) * r / asp;
  } else if (uFx == 40) {
    res = fract(e * 2.0);
  } else if (uFx == 41) {
    float t = floor(uTime * 9.0);
    float row = floor(e.y * 26.0);
    float h = lkHash(vec2(row, t * 3.0));
    float slice = step(1.0 - 0.28 * a, h);
    res.x += slice * (lkHash(vec2(row, t * 5.0 + 1.0)) - 0.5) * 0.22 * a;
    float big = step(0.93, lkHash(vec2(floor(e.y * 5.0), t * 7.0)));
    res.x += big * (lkHash(vec2(floor(e.y * 5.0), t * 11.0 + 3.0)) - 0.5) * 0.1 * a;
  } else if (uFx == 42) {
    float band = fract(uTime * 0.17);
    float nearBand = exp(-pow((e.y - band) * 18.0, 2.0));
    res.x += sin(e.y * 60.0 + uTime * 9.0) * 0.0016 * a + (lkHash(vec2(floor(e.y * 140.0), floor(uTime * 25.0))) - 0.5) * 0.006 * a * (0.25 + 3.0 * nearBand);
  } else if (uFx == 43) {
    float k = dot(d, d) * 0.22 * a;
    res = 0.5 + d * (1.0 + k) / asp;
  }
  return res;
}

//@CUSTOM@

// Recolours / filters the graded pixel g found at tc (texture coordinate, bottom-left origin). Geometric effects return it untouched.
vec3 fxColor(vec3 g, vec2 tc) {
  if (uFx == 0) {
    return g;
  }
  float a = uFxAmount;
  if (uFx == 1000) {
    return mix(g, fxCustomApply(gE, g), min(1.0, a));
  }
  vec2 st = fxStep();
  vec3 r = g;
  if (uFx == 1) {
    r = fxDuo(g, vec3(0.03, 0.08, 0.26), vec3(1.0, 0.84, 0.58));
  } else if (uFx == 2) {
    r = fxDuo(g, vec3(0.16, 0.02, 0.34), vec3(1.0, 0.66, 0.24));
  } else if (uFx == 3) {
    r = fxDuo(g, vec3(0.02, 0.13, 0.08), vec3(0.98, 0.9, 0.46));
  } else if (uFx == 4) {
    r = floor(g * 6.0 + 0.5) / 6.0;
  } else if (uFx == 5) {
    r = mix(g, 1.0 - g, step(0.5, g));
  } else if (uFx == 6) {
    r = 1.0 - g;
  } else if (uFx == 7) {
    r = fxHeat(lkLuma(g));
  } else if (uFx == 8) {
    float l = clamp(lkLuma(g) * 1.7, 0.0, 1.0);
    float n = lkHash(floor(tc * uTexSize * 0.5) + vec2(uFrameNo * 13.0, 5.0)) - 0.5;
    vec2 v = gE - 0.5;
    r = vec3(0.12, 1.0, 0.3) * clamp(l + n * 0.16, 0.0, 1.0) * (1.0 - 0.9 * dot(v, v));
  } else if (uFx == 9) {
    float edge = clamp(fxEdge(tc, st * 1.4) * 2.2, 0.0, 1.0);
    r = mix(vec3(0.03, 0.17, 0.5) + lkLuma(g) * 0.12, vec3(0.92, 0.97, 1.0), edge);
  } else if (uFx == 10) {
    r = vec3(smoothstep(0.0, 1.0, g.r * 1.12 - 0.04), g.g * 0.92 + 0.06, 0.18 + g.b * 0.62);
    r = (r - 0.5) * 1.12 + 0.5;
  } else if (uFx == 11) {
    float l = lkLuma(g);
    r = floor(clamp(l + (g - l) * 1.9, 0.0, 1.0) * 4.0 + 0.5) / 4.0;
  } else if (uFx == 12) {
    float l = lkLuma(g);
    r = (mix(g, vec3(l), 0.55) - 0.5) * 1.5 + 0.5;
  } else if (uFx == 13) {
    float e = fxEdge(tc, st * 1.2);
    float pencil = clamp(1.0 - e * 3.2, 0.0, 1.0);
    float shade = 1.0 - (1.0 - lkLuma(g)) * 0.35;
    r = vec3(0.97, 0.955, 0.92) * pencil * shade;
  } else if (uFx == 14) {
    r = g * clamp(fxEdge(tc, st * 1.2) * 3.5, 0.0, 1.0);
  } else if (uFx == 15) {
    float e = clamp(fxEdge(tc, st * 1.3) * 3.0, 0.0, 1.0);
    float l = lkLuma(g);
    vec3 hue = clamp((g - l) * 3.0 + 0.5 + 0.5 * normalize(g + 0.001), 0.0, 1.0);
    r = g * 0.1 + hue * e * 1.5;
  } else if (uFx == 16) {
    vec2 o = st * 1.5;
    float d = fxL(tc + o) - fxL(tc - o);
    float h = 0.5 + d * 3.0;
    r = mix(vec3(h), g * h * 1.7, 0.25);
  } else if (uFx == 17) {
    vec3 p = floor(g * 4.0 + 0.5) / 4.0;
    p = mix(vec3(lkLuma(p)), p, 1.4);
    float e = smoothstep(0.35, 0.6, fxEdge(tc, st * 1.2));
    r = mix(p, vec3(0.05, 0.04, 0.05), e);
  } else if (uFx == 18) {
    float l = lkLuma(g);
    vec2 p = tc * vec2(uTexSize.x / uTexSize.y, 1.0) * 150.0;
    float s1 = step(0.5, fract(p.x + p.y));
    float s2 = step(0.5, fract(p.x - p.y));
    float ink = 0.0;
    ink += s1 * step(l, 0.75);
    ink += s2 * step(l, 0.5);
    ink += step(0.5, fract(p.y * 1.0)) * step(l, 0.28);
    r = mix(vec3(0.96, 0.94, 0.88), vec3(0.1, 0.09, 0.12), clamp(ink * 0.85, 0.0, 1.0));
  } else if (uFx == 19) {
    r = fxKuwahara(tc, st, 1.6);
    r = clamp((r - 0.5) * 1.12 + 0.52, 0.0, 1.0);
    r = mix(vec3(lkLuma(r)), r, 1.18);
  } else if (uFx == 20) {
    vec3 k = fxKuwahara(tc, st, 1.1);
    float paper = lkHash(floor(tc * uTexSize * 0.4)) * 0.05 + lkHash(floor(tc * 40.0)) * 0.04;
    float e = fxEdge(tc, st * 1.6);
    k = mix(k, vec3(lkLuma(k)), 0.18);
    k = 1.0 - (1.0 - k) * 0.85;
    r = clamp(k * (1.0 - e * 0.5) + (paper - 0.045), 0.0, 1.0);
  } else if (uFx == 21) {
    vec2 asp = vec2(uTexSize.x / uTexSize.y, 1.0);
    float cell = 1.0 / 95.0;
    mat2 rot = mat2(0.7071, -0.7071, 0.7071, 0.7071);
    vec2 p = rot * (tc * asp);
    vec2 id = floor(p / cell);
    vec2 centre = (id + 0.5) * cell;
    vec2 back = transpose(rot) * centre / asp;
    float l = lkLuma(fxTap(back));
    float rad = sqrt(1.0 - clamp(l, 0.0, 0.98)) * 0.72 * cell;
    float dd = length(p - centre);
    float spot = 1.0 - smoothstep(rad - cell * 0.04, rad + cell * 0.04, dd);
    r = mix(vec3(0.96, 0.95, 0.91), vec3(0.07, 0.06, 0.09), spot);
  } else if (uFx == 23) {
    vec2 asp = vec2(uTexSize.x / uTexSize.y, 1.0);
    float cell = 1.0 / 26.0;
    vec2 p = tc * asp;
    vec2 id = floor(p / cell);
    vec2 f = fract(p / cell);
    vec3 c = fxTap((id + 0.5) * cell / asp);
    float shade = 0.9 + 0.2 * lkHash(id);
    float grout = smoothstep(0.0, 0.06, min(min(f.x, 1.0 - f.x), min(f.y, 1.0 - f.y)));
    r = mix(vec3(0.12, 0.11, 0.1), c * shade, grout);
  } else if (uFx == 24) {
    vec2 asp = vec2(uTexSize.x / uTexSize.y, 1.0);
    float cell = 1.0 / 60.0;
    vec2 p = tc * asp;
    vec2 id = floor(p / cell);
    vec2 centre = (id + 0.5) * cell;
    vec3 c = fxTap(centre / asp);
    float rad = (0.28 + 0.24 * lkLuma(c)) * cell;
    float spot = 1.0 - smoothstep(rad - cell * 0.05, rad + cell * 0.05, length(p - centre));
    r = mix(vec3(0.05, 0.05, 0.07), clamp(c * 1.12, 0.0, 1.0), spot);
  } else if (uFx == 25) {
    float m = smoothstep(0.1, 0.42, abs(gE.y - 0.5));
    float lod = m * 3.6;
    vec2 px = exp2(gLod + lod) / uTexSize * 0.7;
    vec3 s = tone(srcLod(tc, gLod + lod).rgb) * 0.4;
    s += tone(srcLod(tc + vec2(px.x, 0.0), gLod + lod).rgb) * 0.15;
    s += tone(srcLod(tc - vec2(px.x, 0.0), gLod + lod).rgb) * 0.15;
    s += tone(srcLod(tc + vec2(0.0, px.y), gLod + lod).rgb) * 0.15;
    s += tone(srcLod(tc - vec2(0.0, px.y), gLod + lod).rgb) * 0.15;
    float l = lkLuma(s);
    r = clamp(l + (s - l) * 1.35, 0.0, 1.0);
    r = (r - 0.5) * 1.1 + 0.5;
  } else if (uFx == 26) {
    vec2 off = (gE - 0.5) * 0.03 * a * vec2(1.0, -1.0);
    r = vec3(fxTap(tc + off).r, g.g, fxTap(tc - off).b);
  } else if (uFx == 31) {
    vec3 s = vec3(0.0);
    for (int i = 0; i < 12; i++) {
      float k = float(i) / 11.0;
      s += fxTap(tc + (vec2(0.5) - tc) * a * 0.16 * k);
    }
    r = s / 12.0;
  } else if (uFx == 32) {
    vec3 s = vec3(0.0);
    for (int i = 0; i < 11; i++) {
      float k = float(i) / 10.0 - 0.5;
      s += fxTap(tc + vec2(k * a * 0.05, 0.0));
    }
    r = s / 11.0;
  } else if (uFx == 34) {
    vec3 wide = tone(srcLod(tc, gLod + 4.6).rgb);
    vec3 glow = 1.0 - (1.0 - g) * (1.0 - wide * 1.15);
    r = clamp(glow * 1.04 + 0.02, 0.0, 1.0);
    r = mix(vec3(lkLuma(r)), r, 1.1);
  } else if (uFx == 41) {
    float t = floor(uTime * 9.0);
    float row = floor(gE.y * 26.0);
    float h = lkHash(vec2(row, t * 3.0));
    float shift = (step(1.0 - 0.28 * a, h) * 0.02 + 0.003) * a;
    r = vec3(fxTap(tc + vec2(shift, 0.0)).r, g.g, fxTap(tc - vec2(shift, 0.0)).b);
  } else if (uFx == 42) {
    vec3 s = vec3(fxTap(tc + vec2(0.004 * a, 0.0)).r, g.g, fxTap(tc - vec2(0.004 * a, 0.0)).b);
    float l = lkLuma(s);
    s = mix(vec3(l), s, 0.78) * 0.94 + 0.04;
    float line = 0.93 + 0.07 * sin(gE.y * 540.0 * 3.14159);
    float noise = step(0.985, lkHash(vec2(floor(gE.y * 260.0), floor(uTime * 24.0))));
    r = s * line + noise * 0.35 * a;
  } else if (uFx == 43) {
    float line = 0.82 + 0.18 * sin(gE.y * 360.0 * 6.28318);
    vec3 mask = 0.88 + 0.12 * sin(gE.x * 480.0 * 6.28318 + vec3(0.0, 2.094, 4.188));
    vec2 v = gE - 0.5;
    r = g * line * mask * 1.1 * (1.0 - 1.6 * dot(v, v));
  } else if (uFx == 44) {
    vec2 o = vec2(0.012 * a, 0.0);
    r = vec3(fxTap(tc + o).r, fxTap(tc).g, fxTap(tc - o).b);
    r = max(r, g * 0.55);
  } else if (uFx == 45) {
    vec3 other = fxTap(vec2(1.0 - tc.x, tc.y));
    r = 1.0 - (1.0 - g) * (1.0 - other * 0.9);
  } else if (uFx == 46) {
    vec2 asp = vec2(uTexSize.x / uTexSize.y, 1.0);
    float cell = 1.0 / 90.0;
    vec2 p = tc * asp;
    vec2 id = floor(p / cell);
    vec2 f = fract(p / cell);
    vec3 c = fxTap((id + 0.5) * cell / asp);
    vec3 sub = vec3(smoothstep(0.0, 0.1, f.x) * (1.0 - smoothstep(0.3, 0.37, f.x)), smoothstep(0.3, 0.4, f.x) * (1.0 - smoothstep(0.63, 0.7, f.x)), smoothstep(0.63, 0.73, f.x) * (1.0 - smoothstep(0.93, 1.0, f.x)));
    float gap = smoothstep(0.02, 0.14, f.y) * (1.0 - smoothstep(0.82, 0.96, f.y));
    r = c * (0.18 + 1.35 * sub) * gap;
  }
  return mix(g, clamp(r, 0.0, 1.0), min(1.0, a));
}
`;

const FX_FORBIDDEN = [/#\s*(extension|include|pragma|version|define|undef|if|ifdef|ifndef|else|elif|endif)/, /\bsampler\w*\b/, /\bimage\w*\b/, /\bwhile\b/, /\bdo\s*\{/, /\bdiscard\b/, /\bgl_FragCoord\b/, /\bgl_\w+/];

export interface ShaderCheck {
  ok: boolean;
  problems: string[];
}

/** Static checks every imported shader goes through before it is compiled (the compile itself is checked in WebGL by the app). */
export function checkShaderSource(source: string, maxChars = 24000): ShaderCheck {
  const problems: string[] = [];
  if (source.length > maxChars) {
    problems.push(rtext('tooBig'));
  }
  const stripped = withoutComments(source) ?? source;
  for (const re of FX_FORBIDDEN) {
    if (re.test(stripped)) {
      problems.push(rtext('notAllowed', { token: (re.exec(stripped) ?? [''])[0] }));
    }
  }
  const forLoops = stripped.match(/\bfor\s*\([^)]*\)/g) ?? [];
  for (const loop of forLoops) {
    if (!/[<>]=?\s*(\d+|[A-Z][A-Z0-9_]*)\s*;/.test(loop)) {
      problems.push(rtext('forLimit'));
      break;
    }
  }
  return { ok: problems.length === 0, problems };
}

export interface ShaderParam {
  type: 'float' | 'int' | 'bool' | 'vec2' | 'vec3' | 'vec4';
  name: string;
  default: number | number[];
}

/** Declared uniforms of an imported shader, in the gl-transitions way: `uniform float strength; // = 0.5` (anything else keeps its zero default). */
export function parseShaderParams(source: string): ShaderParam[] {
  const out: ShaderParam[] = [];
  const re = /uniform\s+(float|int|bool|vec2|vec3|vec4)\s+(\w+)\s*;\s*(?:\/\/\s*=\s*([^\n]*))?/g;
  let m: RegExpExecArray | null;
  while ((m = re.exec(source)) !== null) {
    const type = m[1] as ShaderParam['type'];
    const size = type === 'vec2' ? 2 : type === 'vec3' ? 3 : type === 'vec4' ? 4 : 1;
    const nums = (m[3] ?? '')
      .replace(/vec[234]|\(|\)|true|false/g, (t) => (t === 'true' ? '1' : t === 'false' ? '0' : ' '))
      .split(/[\s,]+/)
      .filter((s) => s.length > 0)
      .map(Number)
      .filter((n) => Number.isFinite(n));
    const values = Array.from({ length: size }, (_, i) => nums[i] ?? nums[0] ?? 0);
    out.push({ type, name: m[2] as string, default: size === 1 ? (values[0] as number) : values });
  }
  return out;
}

/** The effect shader code with the stub or the code of an imported effect (`vec4 effect(vec2 uv)`, see `customEffectSource`) in place. */
export function fxGlsl(custom?: string | null): string {
  return FX_GLSL.replace('//@CUSTOM@', () => custom ?? 'vec3 fxCustomApply(vec2 uv, vec3 g) {\n  return g;\n}\n');
}

/** Index the shader switches on for an imported effect. */
export const FX_CUSTOM_INDEX = 1000;

/**
 * GLSL of an imported image effect: the user writes `vec4 effect(vec2 uv)` and may call `getColor(uv)`; `amount`, `time` and `ratio` are provided as macros that are
 * undefined again after the user's code, so they never rewrite the rest of the layer shader. The engine reads the code changed in these same ways before it takes it
 * (`UserShaders.Check`): a change here goes there too.
 */
export function customEffectSource(userCode: string, params: ShaderParam[]): string {
  const decls = params
    .map((p) => {
      const v = Array.isArray(p.default) ? p.default : [p.default];
      const f = (x: number): string => (Number.isInteger(x) ? `${x}.0` : `${x}`);
      const lit = p.type === 'float' ? f(v[0] as number) : p.type === 'int' ? `${Math.round(v[0] as number)}` : p.type === 'bool' ? ((v[0] as number) ? 'true' : 'false') : `${p.type}(${v.map((x) => f(x)).join(', ')})`;
      return `const ${p.type} ${p.name} = ${lit};`;
    })
    .join('\n');
  const body = (withoutComments(userCode) ?? '').replace(/uniform\s+(float|int|bool|vec2|vec3|vec4)\s+\w+\s*;/g, ' ');
  return `
#define amount uFxAmount
#define time uTime
#define ratio uOutAspect
${decls}
vec4 getColor(vec2 uv) {
  vec2 s = lookGeo(clamp(uv, 0.0, 1.0));
  return vec4(tone(srcLod(vec2(s.x, 1.0 - s.y), gLod).rgb), 1.0);
}
${body}
#undef amount
#undef time
#undef ratio
vec3 fxCustomApply(vec2 uv, vec3 g) {
  return clamp(effect(uv).rgb, 0.0, 1.0);
}
`;
}

const customEffects = new Map<string, string>();

/** Remembers the ready-to-inject GLSL of an imported effect under its id. */
export function setCustomEffect(id: string, glsl: string): void {
  customEffects.set(id, glsl);
}

export function customEffectFor(id: string): string | null {
  return customEffects.get(id) ?? null;
}
