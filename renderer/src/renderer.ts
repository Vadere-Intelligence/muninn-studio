import type { FrameState, PhotoDetail, PlanClip, PlanOverlay, Rect, RenderPlan } from './plan.js';
import { ensureFontFaces, ensureTextFonts, ensureFontsFor } from './fonts.js';
import { drawTexts, FALLBACK_FONTS, textLayerKey } from './text.js';
import { drawMapFrame, PALETTES } from './map/mapDraw.js';
import { loadGeo } from './map/geoData.js';
import { drawMapInsetBase, drawMapInsetTrack, miniMapPaintRect, miniMapState } from './map/miniMap.js';
import { loadTiles } from './map/tiles.js';
import { introTextAlpha, motionStillClip, motionVideoClip, pairClip, pairRegions, sceneIdOf, textLayout, windowAt } from './plan.js';
import { applyUniforms, buildFragmentShader, FADE_FALLBACK, paramUniforms, textureSampler, VERTEX_SHADER } from './transitions.js';
import { getTransition, getTransitionMask, registerTransitionMasks } from './transitionLibrary.js';
import { BLUR } from './blur.js';
import { DEPTH3D_FS, DEPTH3D_REFERENCE, depth3dBackgroundClip, depth3dCamera, depth3dClips, depth3dDepthClip, depth3dMotion, depth3dTargetSize } from './depth3d.js';
import { collageDraws, overlayDraw, parseColor, STICKER_CATALOG } from './overlay.js';
import { OverlayPass } from './overlayGl.js';
import { PLANET_GLSL, planetView } from './planet.js';
import { customEffectFor, fxGlsl } from './effects.js';
import { registerCustomShaders, type CustomShader } from './customShaders.js';
import { PARTICLE_BY_ID, PARTICLE_FS, PARTICLE_VS, particleCount, particleSpecOf } from './particles.js';
import { brushMaskSize, maskLayer, developIsNeutral } from './develop.js';
import { facesAt, FACE_GLSL, MAX_FACES, reframeCenterAt, styleCode } from './faceBlur.js';
import { BACKDROP_GLSL, backdropMap } from './backdrop.js';
import { geometryFit } from './geometry.js';
import { DetailTexture } from './detailTexture.js';
import { DETAIL_SUFFIX, detailClip, detailClips, detailIndexAt, detailParts, photoSize, photoSourceGlsl } from './photoSource.js';
import { VIEW_VERTEX_SHADER, type LiveDetail, type PhotoView } from './photoView.js';
import { effectiveAspect, isNeutral, LOOK_GLSL, resolveLook, type Look, type PlanLut, type ResolvedLook } from './look.js';
import { WeightedLru } from './lru.js';
import { type ContextPrograms, programsOf } from './programs.js';

/** Where pixels come from. Export implements it with ffmpeg + files; the live preview can use WebCodecs. */
export interface MediaProvider {
  /** Decoded, upright image of a photo clip (loaded once per clip). */
  loadImage(clip: PlanClip): Promise<TexImageSource>;
  /** RGBA pixels (asset size) of a video clip at a local frame. */
  getVideoFrame(clip: PlanClip, localFrame: number): Promise<{ data: Uint8Array; width: number; height: number }>;
  /**
   * Optional, live preview: a decoded video element / bitmap to upload directly (no pixel copy through JS). Return null to fall back to
   * `getVideoFrame`. The source must show the clip at `localFrame` when this resolves.
   */
  getVideoSource?(clip: PlanClip, localFrame: number): Promise<{ source: TexImageSource; width: number; height: number } | null>;
  /** Mask image of a luma / displacement transition (flipY baked in, like `loadImage`). Without it such transitions fall back to a fade. */
  loadMask?(file: string): Promise<TexImageSource>;
  /** The clip is no longer needed. */
  release(clip: PlanClip): void;
  /** Hint: these clips start soon. */
  prefetch?(clips: PlanClip[]): void;
  /** Live preview: frees whatever it holds for clips whose id is not in `keep` (also prefetched media that was never drawn). */
  retainOnly?(keep: Set<string>): void;
}

/** A part of the frame a scene is drawn into (pixels, origin bottom-left like the viewport): one half of a diptych. */
interface Region {
  x: number;
  y: number;
  w: number;
  h: number;
}

interface Target {
  fbo: WebGLFramebuffer;
  tex: WebGLTexture;
  width: number;
  height: number;
}

interface ClipTexture {
  clip?: PlanClip;
  tex: WebGLTexture;
  width: number;
  height: number;
  video: boolean;
}

export const layerFs = (custom?: string | null, detail = false): string => `#version 300 es
precision highp float;
precision highp sampler3D;
uniform sampler2D uSrc;
uniform vec2 uTexSize;
${photoSourceGlsl(detail)}uniform sampler2D uBlur;
uniform vec4 uWindow;
uniform float uSrcAspect;
uniform float uOutAspect;
uniform int uMode;
uniform float uBgGain;
uniform float uHasBg;
uniform int uLookOn;
uniform float uOutHeight;
uniform int uFrameStyle;
uniform vec4 uFrameRect;
uniform vec3 uFrameColor;
uniform float uFrameRadius;
uniform float uFrameBlur;
${LOOK_GLSL}
in vec2 _uv;
out vec4 o;
float gLod = 0.0;
${BACKDROP_GLSL}
// How far the cover crop sits from the middle of the picture (0 = centred: what every draw that never sets it gets).
uniform vec2 uCoverShift;
vec2 coverUv(vec2 q) {
  if (uSrcAspect > uOutAspect) {
    return vec2(0.5 + uCoverShift.x + (q.x - 0.5) * uOutAspect / uSrcAspect, q.y);
  }
  return vec2(q.x, 0.5 + uCoverShift.y + (q.y - 0.5) * uSrcAspect / uOutAspect);
}
vec2 containUv(vec2 q) {
  vec2 f = uSrcAspect > uOutAspect ? vec2(1.0, uOutAspect / uSrcAspect) : vec2(uSrcAspect / uOutAspect, 1.0);
  vec2 org = (1.0 - f) * 0.5;
  return (q - org) / f;
}
vec3 tone(vec3 c) {
  return lookLut(lookGrade(c));
}
// How much of this output pixel the contained photo covers (0..1), from the photo coordinate e and its change per pixel.
// A hard inside/outside test made the photo's edge jump a whole pixel at a time while the Ken Burns moved it (a vertical photo's
// sides crawled «a tirones»); with sub-pixel coverage the edge glides. Call it in uniform control flow (fwidth).
float photoCoverage(vec2 e) {
  vec2 w = max(fwidth(e), vec2(1e-6));
  vec2 c = clamp(min(e, 1.0 - e) / w + 0.5, 0.0, 1.0);
  return c.x * c.y;
}
${fxGlsl(custom)}
${PLANET_GLSL}
${FACE_GLSL}
// Faces hidden: the pixel's colour where it falls inside a face to hide, and how much of the pixel is inside one (0..1).
// The bound is a uniform so the compiler does not unroll the loop (it would make the shader very slow to compile).
vec3 faceHide(vec3 col, vec2 suv) {
  for (int i = 0; i < uFaceCount; i++) {
    float w = faceWeight(suv, uFace[i]);
    if (w > 0.0) {
      col = mix(col, faceColour(suv, uFace[i]), w);
    }
  }
  return col;
}
float faceCover(vec2 suv) {
  float c = 0.0;
  for (int i = 0; i < uFaceCount; i++) {
    c = max(c, faceWeight(suv, uFace[i]));
  }
  return c;
}
// A photo pixel with the look's local operations (denoise, sharpen, red-eye, dehaze) and tone applied.
vec3 photo(vec2 suv) {
  vec2 tc = vec2(suv.x, 1.0 - suv.y);
  vec3 c0 = srcTex(tc).rgb;
  float fw = uFaceCount > 0 ? faceCover(suv) : 0.0;
  if (uBlurFx > 0.0) {
    // Soft focus: five taps of a coarser level of the mip chain, from a slight softening to a haze.
    float l = gLod + uBlurFx * 5.5;
    vec2 px = exp2(l) / uTexSize * 0.7;
    c0 = 0.2 * (srcLod(tc, l).rgb + srcLod(tc + vec2(px.x, px.y), l).rgb + srcLod(tc + vec2(-px.x, px.y), l).rgb + srcLod(tc + vec2(px.x, -px.y), l).rgb + srcLod(tc + vec2(-px.x, -px.y), l).rgb);
  }
  float bd = 0.0;
  if (uLookOn != 0 && uBgOn != 0) {
    // Portrait-mode blur of what is behind the subject. It comes after the soft focus (the subject keeps the haze, the background keeps its blur) and holds back the steps below that read the sharp source.
    c0 = backdropBlur(c0, suv, tc);
    bd = backdropAmount(suv);
  }
  if (uFaceCount > 0) {
    // Hidden first, so every later operation works on the hidden picture; the ones that look at the unhidden source around the pixel are held back inside a face.
    c0 = faceHide(c0, suv);
  }
  if (uLookOn == 0) {
    return c0;
  }
  float scale = log2(uOutHeight / 1080.0);
  vec3 c = c0;
  if (uDenoise > 0.0) {
    vec3 b = srcLod(tc, gLod + 1.3).rgb;
    c = mix(c, b, uDenoise * (1.0 - fw) * (1.0 - bd) * (1.0 - smoothstep(0.015, 0.1, length(c - b))));
  }
  if (uSharpen > 0.0) {
    vec3 b = srcLod(tc, gLod + 1.0 + scale).rgb;
    c = clamp(c + uSharpen * 1.5 * (1.0 - fw) * (1.0 - bd) * (c - b), 0.0, 1.0);
  }
  if (uClarity != 0.0 || uTexture != 0.0) {
    float l0 = lkLuma(c);
    float dl = 0.0;
    if (uClarity != 0.0) {
      dl += devLocalContrast(l0, lkLuma(devBlur(tc, gLod + 4.2 + scale)), uClarity * 1.5, 1.0);
    }
    if (uTexture != 0.0) {
      dl += devLocalContrast(l0, lkLuma(devBlur(tc, gLod + 1.5 + scale)), uTexture * 1.2, 0.8);
    }
    c = clamp(c + dl, 0.0, 1.0);
  }
  for (int i = 0; i < 16; i++) {
    if (i < uRedEyeCount) {
      vec3 e = uRedEye[i];
      float d = length((suv - e.xy) * vec2(uTexSize.x / uTexSize.y, 1.0)) / max(e.z, 0.0001);
      float w = 1.0 - smoothstep(0.55, 1.0, d);
      // Turn the red of the pupil into a dark neutral: how red a pixel is (against its own green and blue) decides how much of it changes, so skin is left alone.
      float m = 0.5 * (c.g + c.b);
      float redness = smoothstep(0.45, 0.75, (c.r - m) / (c.r + 0.01));
      c = mix(c, vec3(min(c.r, m) * 0.85), w * redness);
    }
  }
  if (uDehaze > 0.0) {
    vec3 coarse = srcLod(tc, gLod + 5.0 + scale).rgb;
    float dark = min(coarse.r, min(coarse.g, coarse.b));
    float t = clamp(1.0 - uDehaze * 0.85 * dark / 0.95, 0.25, 1.0);
    c = clamp((c - 0.95) / t + 0.95, 0.0, 1.0);
  }
  vec3 g = tone(c);
  if (uGlow > 0.0) {
    vec3 wide = tone(srcLod(tc, gLod + 4.6 + scale).rgb);
    g = mix(g, 1.0 - (1.0 - g) * (1.0 - wide), uGlow * 0.75);
  }
  if (uMaskCount > 0) {
    g = devLocal(g, suv, tc, scale, gLod);
  }
  if (uFx != 0) {
    g = fxColor(g, tc);
  }
  if (uMaskOverlay > 0) {
    g = mix(g, vec3(1.0, 0.12, 0.2), 0.55 * devOverlayWeight(suv));
  }
  return g;
}
void main() {
  vec2 pt = vec2(_uv.x, 1.0 - _uv.y);
  if (uMode == 2) {
    // Opening slide backdrop: heavily blurred photo, darkened, with a soft vignette and the same dither as the blurred layout.
    vec2 q = uWindow.xy + pt * uWindow.zw;
    vec3 base = vec3(0.055, 0.065, 0.085);
    vec3 bg = mix(base, texture(uBlur, vec2(q.x, 1.0 - q.y)).rgb * uBgGain, uHasBg);
    vec2 d = q - 0.5;
    bg *= 1.0 - 0.55 * dot(d, d);
    float n1 = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))));
    float n2 = fract(52.9829189 * fract(dot(gl_FragCoord.xy + vec2(47.0, 13.0), vec2(0.00583715, 0.06711056))));
    bg += (n1 + n2 - 1.0) * (1.5 / 255.0);
    o = vec4(bg, 1.0);
    return;
  }
  // Frame: the picture lives in an inner rectangle of the output; the Ken Burns window moves inside it.
  vec2 ptIn = pt;
  if (uFrameStyle >= 2) {
    ptIn = (pt - uFrameRect.xy) / (uFrameRect.zw - uFrameRect.xy);
  }
  vec2 q = uWindow.xy + ptIn * uWindow.zw;
  vec2 e = uMode == 0 ? coverUv(q) : containUv(q);
  vec2 suv0 = lookGeo(e);
  gLod = max(0.0, log2(max(max(length(dFdx(suv0 * uTexSize)), length(dFdy(suv0 * uTexSize))), 1e-6)));
  gE = e;
  vec2 suvW = uFx == 0 ? suv0 : lookGeo(fxWarp(e));
  // Out here, not in the branches below, so the derivatives are taken by every pixel of the quad.
  float photoCover = photoCoverage(e);

  vec3 pic;
  if (uMode == 3) {
    pic = planetPixel(ptIn);
  } else if (uMode == 0) {
    pic = photo(suvW);
  } else {
    vec3 bg = texture(uBlur, vec2(q.x, 1.0 - q.y)).rgb * uBgGain;
    // Triangular dither (about 1.5 LSB) hides 8-bit banding of the smooth blur.
    // Interleaved gradient noise (no sin(): its precision is poor on some GPUs and leaves row-correlated patterns).
    float n1 = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))));
    float n2 = fract(52.9829189 * fract(dot(gl_FragCoord.xy + vec2(47.0, 13.0), vec2(0.00583715, 0.06711056))));
    bg += (n1 + n2 - 1.0) * (1.5 / 255.0);
    if (uLookOn != 0) {
      bg = tone(bg);
    }
    pic = photoCover >= 1.0 ? photo(suvW) : photoCover <= 0.0 ? bg : mix(bg, photo(suvW), photoCover);
  }
  if (uLookOn != 0) {
    pic = lookFinish(pic, ptIn, uOutAspect);
  }
  if (uSplit > 0.0 && uMode != 3) {
    // Before / after: the left of the divider shows the photo as it was (no look at all), with a thin line on the divider.
    if (pt.x < uSplit) {
      pic = srcTex(vec2(suv0.x, 1.0 - suv0.y)).rgb;
      if (uMode != 0) {
        pic = mix(texture(uBlur, vec2(q.x, 1.0 - q.y)).rgb * uBgGain, pic, photoCover);
      }
    }
    pic = mix(pic, vec3(1.0), 0.9 * (1.0 - smoothstep(0.0, 1.6, abs(pt.x - uSplit) * uOutHeight * uOutAspectReal)));
  }
  vec3 outc = pic;
  if (uFrameStyle == 1) {
    // Thin border drawn over the picture.
    float aspect = uOutAspectReal;
    float dEdge = min(min(pt.x * aspect, (1.0 - pt.x) * aspect), min(pt.y, 1.0 - pt.y));
    outc = mix(uFrameColor, outc, smoothstep(uFrameRadius - 0.0015, uFrameRadius, dEdge));
  } else if (uFrameStyle >= 2) {
    float realAspect = uOutAspectReal;
    vec2 hs = 0.5 * (uFrameRect.zw - uFrameRect.xy) * vec2(realAspect, 1.0);
    vec2 p = (ptIn - 0.5) * 2.0 * hs;
    float rad = uFrameRadius;
    vec2 dd = abs(p) - hs + rad;
    float sd = length(max(dd, 0.0)) + min(max(dd.x, dd.y), 0.0) - rad;
    // At least a pixel of soft edge at any output size (the fixed width was under half a pixel in a small preview).
    float aa = max(0.0012, 0.75 * fwidth(sd));
    float mask = 1.0 - smoothstep(-aa, aa, sd);
    vec3 back = uFrameColor;
    if (uFrameBlur > 0.5) {
      back = texture(uBlur, vec2(pt.x, 1.0 - pt.y)).rgb * 0.62;
      vec2 ps = p - vec2(0.0, -0.012);
      vec2 ds = abs(ps) - hs + rad;
      float shd = length(max(ds, 0.0)) + min(max(ds.x, ds.y), 0.0) - rad;
      back *= 1.0 - 0.6 * (1.0 - smoothstep(0.0, 0.045, shd));
    }
    outc = mix(back, outc, mask);
  }
  o = vec4(outc, 1.0);
  o.a = 1.0;
}
`;
const LAYER_FS = layerFs();
const LAYER_DETAIL_FS = layerFs(null, true);
/** Texture unit of the sharp part of a photo (0 to 4 are the photo, the blurred backdrop, the LUT, the curve and the masks). */
const DETAIL_UNIT = 7;

// Cover-fit copy of the source into a small target (the mip chain of uSrc does the downsampling).
export interface IntroStyle {
  place: string;
  date: string;
  placeWeight: number;
  dateWeight: number;
  italic: boolean;
  uppercase: boolean;
}

/** Looks of the opening slide: the font pair of the place and the date. */
export const INTRO_STYLES: Record<string, IntroStyle> = {
  classic: { place: 'Plus Jakarta Sans', date: 'Plus Jakarta Sans', placeWeight: 700, dateWeight: 400, italic: false, uppercase: false },
  serif: { place: 'Playfair Display', date: 'Cormorant Garamond', placeWeight: 600, dateWeight: 500, italic: true, uppercase: false },
  script: { place: 'Dancing Script', date: 'Plus Jakarta Sans', placeWeight: 700, dateWeight: 400, italic: false, uppercase: false },
  cinema: { place: 'Cinzel', date: 'Cinzel', placeWeight: 700, dateWeight: 400, italic: false, uppercase: true },
  typewriter: { place: 'Special Elite', date: 'Special Elite', placeWeight: 400, dateWeight: 400, italic: false, uppercase: false },
  bold: { place: 'Oswald', date: 'Plus Jakarta Sans', placeWeight: 700, dateWeight: 400, italic: false, uppercase: true },
};

/** Font of the place of the opening slide (the same string measures and draws it, so it is drawn at the width it was fitted to). */
export function introPlaceFont(style: IntroStyle, px: number): string {
  return `${style.italic ? 'italic ' : ''}${style.placeWeight} ${px}px "${style.place}", ${FALLBACK_FONTS}`;
}

/** Font of the date of the opening slide. */
export function introDateFont(style: IntroStyle, px: number): string {
  return `${style.dateWeight} ${px}px "${style.date}", ${FALLBACK_FONTS}`;
}

const COVER_FS = `#version 300 es
precision highp float;
precision highp sampler3D;
uniform sampler2D uSrc;
uniform vec2 uTexSize;
${photoSourceGlsl()}uniform float uSrcAspect;
uniform float uOutAspect;
${LOOK_GLSL}
in vec2 _uv;
out vec4 o;
void main() {
  vec2 q = vec2(_uv.x, 1.0 - _uv.y);
  vec2 uv;
  if (uSrcAspect > uOutAspect) {
    uv = vec2(0.5 + (q.x - 0.5) * uOutAspect / uSrcAspect, q.y);
  } else {
    uv = vec2(q.x, 0.5 + (q.y - 0.5) * uSrcAspect / uOutAspect);
  }
  uv = lookGeo(uv);
  o = texture(uSrc, vec2(uv.x, 1.0 - uv.y));
}
`;

const BLUR_FS = `#version 300 es
precision highp float;
uniform sampler2D uTex;
uniform vec2 uStep;
in vec2 _uv;
out vec4 o;
void main() {
  vec4 c = texture(uTex, _uv) * 0.2270270270;
  c += texture(uTex, _uv + uStep * 1.3846153846) * 0.3162162162;
  c += texture(uTex, _uv - uStep * 1.3846153846) * 0.3162162162;
  c += texture(uTex, _uv + uStep * 3.2307692308) * 0.0702702703;
  c += texture(uTex, _uv - uStep * 3.2307692308) * 0.0702702703;
  o = c;
}
`;

// Straight-alpha overlay (text of the opening slide) blended over the layer.
const OVERLAY_FS = `#version 300 es
precision highp float;
uniform sampler2D uTex;
uniform float uAlpha;
in vec2 _uv;
out vec4 o;
void main() {
  vec4 t = texture(uTex, _uv);
  o = vec4(t.rgb, t.a * uAlpha);
}
`;

const POST_FS = `#version 300 es
precision highp float;
uniform sampler2D uScene;
uniform sampler2D uTitle;
uniform sampler2D uText;
uniform float uFade;
uniform float uTitleAlpha;
uniform float uTextOn;
in vec2 _uv;
out vec4 o;
void main() {
  vec3 c = texture(uScene, _uv).rgb;
  if (uTitleAlpha > 0.0) {
    vec4 t = texture(uTitle, _uv);
    c = mix(c, t.rgb, t.a * uTitleAlpha);
  }
  if (uTextOn > 0.0) {
    vec4 u = texture(uText, _uv);
    c = mix(c, u.rgb, u.a);
  }
  o = vec4(c * uFade, 1.0);
}
`;

/** A frame was still being drawn when its renderer was disposed. Not a failure: another renderer took over. */
export class RendererDisposedError extends Error {
  constructor() {
    super('The renderer was disposed');
    this.name = 'RendererDisposedError';
  }
}

/**
 * Compiles the shaders every frame needs without stopping the page: the driver works on them and the promise resolves when they are ready, so a
 * `FrameRenderer` made afterwards on the same context starts at once. Resolves without waiting when they are ready already.
 */
export function warmUp(gl: WebGL2RenderingContext): Promise<void> | null {
  return programsOf(gl).warm([LAYER_FS, COVER_FS, BLUR_FS, POST_FS, OVERLAY_FS].map((fs) => [VERTEX_SHADER, fs] as const));
}

/** The same for what `renderView` draws with (a part of one photo, enlarged), however long it takes: until it is ready the whole frame stays on screen. */
export function warmUpView(gl: WebGL2RenderingContext): Promise<void> | null {
  return programsOf(gl).warm([[VIEW_VERTEX_SHADER, LAYER_DETAIL_FS]], Infinity);
}

/** Whether what `renderView` draws with is compiled on this context (by the player before this one, as a rule). */
export function viewReady(gl: WebGL2RenderingContext): boolean {
  return programsOf(gl).compiled(VIEW_VERTEX_SHADER, LAYER_DETAIL_FS);
}

/** Compiles the shader of one transition without stopping the page; resolves when it is ready. An unknown one is told when it is drawn. */
export function warmUpTransition(gl: WebGL2RenderingContext, name: string): Promise<void> | null {
  try {
    return programsOf(gl).warm([[VERTEX_SHADER, buildFragmentShader(getTransition(name))]]);
  } catch {
    return null;
  }
}

/** A part of the photo that no pixel falls in (there is no sharp part yet). */
const NOWHERE = { x: 4, y: 4, w: 1, h: 1 };

/**
 * What of a box of the frame (0..1, from the bottom-left corner) falls in the view: the pixels of the picture it takes and which part of the box they
 * are (both from the bottom-left corner). Null when none does.
 */
function viewOf(view: PhotoView, box: Region): { pixels: Region; uv: Region } | null {
  const bottom = 1 - view.y - view.h;
  const px = (v: number): number => Math.round(((v - view.x) / view.w) * view.width);
  const py = (v: number): number => Math.round(((v - bottom) / view.h) * view.height);
  const x0 = Math.max(0, px(box.x));
  const y0 = Math.max(0, py(box.y));
  const x1 = Math.min(view.width, px(box.x + box.w));
  const y1 = Math.min(view.height, py(box.y + box.h));
  if (x1 <= x0 || y1 <= y0) {
    return null;
  }
  const u = (p: number): number => (view.x + (p / view.width) * view.w - box.x) / box.w;
  const v = (p: number): number => (bottom + (p / view.height) * view.h - box.y) / box.h;
  return { pixels: { x: x0, y: y0, w: x1 - x0, h: y1 - y0 }, uv: { x: u(x0), y: v(y0), w: u(x1) - u(x0), h: v(y1) - v(y0) } };
}

const NEUTRAL_LOOK: ResolvedLook = resolveLook(null, null);
const lutSizes = new WeakMap<WebGLTexture, number>();

export class FrameRenderer {
  readonly width: number;
  readonly height: number;
  /** Final frame target: rows are bottom-up (OpenGL order). */
  readonly output: Target;

  private readonly gl: WebGL2RenderingContext;
  private readonly programs: ContextPrograms;
  private readonly plan: RenderPlan;
  private readonly vao: WebGLVertexArrayObject;
  private readonly layerProgram: WebGLProgram;
  private readonly coverProgram: WebGLProgram;
  private readonly blurProgram: WebGLProgram;
  private readonly postProgram: WebGLProgram;
  private readonly overlayProgram: WebGLProgram;
  private readonly transitionPrograms = new Map<string, WebGLProgram>();
  /** Transitions whose shader failed to compile here (drawn as a fade), and the ones already reported. */
  private readonly transitionFailures = new Map<string, Error>();
  private readonly transitionWarned = new Set<string>();
  private readonly maskTextures = new Map<string, WebGLTexture | null>();
  private readonly customLayerPrograms = new Map<string, WebGLProgram>();
  private particleProgram: WebGLProgram | null = null;
  private readonly scene: Target;
  private readonly fromTarget: Target;
  private readonly toTarget: Target;
  private readonly blurA: Target;
  private readonly blurB: Target;
  private readonly clipTextures = new Map<string, ClipTexture>();
  /** The picture a 3D scene is seen as by its camera, one per scene (drawn again every frame; freed with the scene). */
  private readonly depth3dTargets = new Map<string, { target: Target; entry: ClipTexture }>();
  private depth3dProgram: WebGLProgram | null = null;
  /** Recently used photo textures with their size, so a film with thousands of scenes cannot fill the GPU memory. */
  private readonly textureLru = new WeightedLru<string>();
  /** GPU memory the decoded photos may use before the least recently used ones are dropped (they are decoded again when needed). */
  textureBudgetBytes = 640 * 1024 * 1024;
  private readonly loading = new Map<string, Promise<ClipTexture>>();
  /** Frame-sized text of the chapter cards and the opening slides, by text: only the ones drawn in the current frame are kept (each is shown for one span). */
  private readonly titleTextures = new Map<string, WebGLTexture>();
  private readonly introTextures = new Map<string, WebGLTexture>();
  private readonly introsDrawn = new Set<string>();
  /** Photo textures drawn in the current frame: the texture budget never drops them while the frame still needs them. */
  private readonly frameTextures = new Set<string>();
  private readonly emptyTexture: WebGLTexture;
  /**
   * What the layer shader gets where a scene has no blurred backdrop, table, brush or subject: black, but made like the real one (format, filter, no
   * mip levels, a size that is not a power of two). A driver that draws with the processor compiles the shader again for every kind of texture it meets,
   * and this one takes it ten seconds: with stand-ins of another kind the first filter, the first cover-fit photo and the first brush each paid them.
   */
  private readonly emptyBlur: WebGLTexture;
  private emptyBackdrop: WebGLTexture | null = null;
  private emptyDetail: WebGLTexture | null = null;
  private readonly overlayScratch: Target;
  private readonly overlayPass: OverlayPass;
  private readonly stickerTextures = new Map<string, Promise<ClipTexture | null>>();
  private readonly overlayWarned = new Set<string>();
  private textCanvas: OffscreenCanvas | null = null;
  private textTexture: WebGLTexture | null = null;
  private textKey = '';
  private textHas = false;
  private mapCanvas: OffscreenCanvas | null = null;
  private readonly mapTextures = new Map<string, WebGLTexture>();
  private miniCanvas: OffscreenCanvas | null = null;
  private miniTexture: WebGLTexture | null = null;
  /** What the inset texture shows (clip, size and marker), so it is only drawn again when the marker moves. */
  private miniKey = '';
  /** The card and map of the inset, which do not change over a clip (drawn once, then the track goes on top of a copy). */
  private miniBase: OffscreenCanvas | null = null;
  private miniBaseKey = '';
  private readonly emptyLut: WebGLTexture;
  private readonly lutTextures = new Map<string, WebGLTexture>();
  private lookOverrides: { film?: Look | null; clips?: Record<string, Look | null> } | null = null;
  private cameraHold: string | null = null;
  private detailProgram: WebGLProgram | null = null;
  /** Scratch targets of the blend from the clip of a motion photo to its still (made when the first one is drawn). */
  private motionFrom: Target | null = null;
  private motionTo: Target | null = null;
  private looksOn = true;
  private maskOverlayId: string | null = null;
  private splitAt = 0;
  /** «Historial de retoques»: the before / after of one step of one scene (the divider shows `before` on its left and `after` on its right). */
  private stepCompare: { clip: string; before: Look | null; after: Look | null } | null = null;
  /** Scratch target of the «before» half of a step's comparison (made the first time it is needed). */
  private stepTarget: Target | null = null;
  /** The part of the frame being drawn (`renderView`); null when the whole of it is. */
  private view: PhotoView | null = null;
  private viewTargets: (Target | null)[] = [null, null];
  /** The sharp parts of the photos that the live preview made, by clip id. */
  private photoDetails: ReadonlyMap<string, LiveDetail> = new Map();
  private readonly curveTextures = new WeakMap<Float32Array, WebGLTexture>();
  private readonly brushTextures = new Map<string, WebGLTexture>();
  private readonly backdropTextures = new Map<string, WebGLTexture>();
  private readonly strokeIds = new WeakMap<object, number>();
  private nextStrokeId = 1;
  private emptyCurve: WebGLTexture | null = null;
  private emptyMasks: WebGLTexture | null = null;

  /** Everything this renderer made on the graphics card, so `dispose` gives it back (the context may go on with another renderer). */
  private readonly ownTextures = new Set<WebGLTexture>();
  private readonly ownFramebuffers = new Set<WebGLFramebuffer>();
  private disposed = false;

  constructor(gl: WebGL2RenderingContext, plan: RenderPlan) {
    this.gl = gl;
    this.programs = programsOf(gl);
    this.plan = plan;
    this.width = plan.width;
    this.height = plan.height;
    const vao = gl.createVertexArray();
    if (!vao) {
      throw new Error('Cannot create a vertex array');
    }
    this.vao = vao;
    registerCustomShaders(plan.customShaders);
    registerTransitionMasks(plan.transitionMasks);
    this.layerProgram = this.program(VERTEX_SHADER, LAYER_FS, 'layer');
    this.coverProgram = this.program(VERTEX_SHADER, COVER_FS, 'cover');
    this.blurProgram = this.program(VERTEX_SHADER, BLUR_FS, 'blur');
    this.postProgram = this.program(VERTEX_SHADER, POST_FS, 'post');
    this.overlayProgram = this.program(VERTEX_SHADER, OVERLAY_FS, 'overlay');
    this.scene = this.target(this.width, this.height);
    this.fromTarget = this.target(this.width, this.height);
    this.toTarget = this.target(this.width, this.height);
    this.output = this.target(this.width, this.height);
    this.overlayScratch = this.target(this.width, this.height);
    this.overlayPass = new OverlayPass(gl, {
      program: (vs, fs, label) => this.program(vs, fs, label),
      scratch: this.overlayScratch,
      bindTarget: (t) => this.bindTarget(t),
      bindTexture: (unit, tex) => this.bindTexture(unit, tex),
      loc: (program, name) => this.loc(program, name),
      vertexShader: VERTEX_SHADER,
    });
    const bw = Math.max(16, Math.round(this.width / BLUR.divisor));
    const bh = Math.max(16, Math.round(this.height / BLUR.divisor));
    // 16-bit float targets: several blur passes in 8 bits accumulate rounding error and show as banding.
    const half = gl.getExtension('EXT_color_buffer_float') !== null || gl.getExtension('EXT_color_buffer_half_float') !== null;
    this.blurA = this.target(bw, bh, half);
    this.blurB = this.target(bw, bh, half);
    this.emptyTexture = this.createTexture(1, 1, new Uint8Array([0, 0, 0, 0]));
    this.emptyBlur = this.target(3, 3, half).tex;
    this.emptyLut = this.createLut({ size: 3, data: '' });
  }

  /** Live preview: looks that replace the plan's own (a slider being dragged). Null goes back to the plan. */
  setLookOverrides(overrides: { film?: Look | null; clips?: Record<string, Look | null> } | null): void {
    this.lookOverrides = overrides;
  }

  /** Live preview: this clip is shown whole (no camera move) while its camera path is being edited. Null goes back to the plan. */
  setCameraHold(clipId: string | null): void {
    this.cameraHold = clipId;
  }

  /** Editor view helpers (not part of the film): red overlay over one local mask (by id) and the before / after divider (0 = off, else 0..1 of the width). */
  setDevelopView(view: { maskOverlay?: string | null; split?: number | null; step?: { clip: string; before: Look | null; after: Look | null } | null }): void {
    this.maskOverlayId = view.maskOverlay ?? null;
    this.splitAt = view.split && view.split > 0 ? Math.min(1, view.split) : 0;
    this.stepCompare = view.step ?? null;
  }

  /** Live preview: false draws every photo without any look (hold to compare with the original). */
  setLooksEnabled(on: boolean): void {
    this.looksOn = on;
  }


  /** Renders one frame into `this.output`. */
  async renderFrame(state: FrameState, media: MediaProvider): Promise<void> {
    if (state.title || state.layers.some((l) => l.clip.intro)) {
      await ensureTextFonts();
    }
    if (state.texts.length > 0) {
      await ensureFontsFor(state.texts.map((t) => t.text.item));
    }
    if (state.layers.some((l) => l.clip.map)) {
      const style = state.layers.find((l) => l.clip.map)?.clip.map?.style ?? 'classic';
      await ensureTextFonts([PALETTES[style]?.fontLabel ?? 'Plus Jakarta Sans', PALETTES[style]?.fontTitle ?? 'Plus Jakarta Sans']);
    }
    // the fonts may take a moment, and this renderer may have been replaced meanwhile: the context is the next one's by then
    this.alive();
    const gl = this.gl;
    gl.bindVertexArray(this.vao);
    gl.disable(gl.BLEND);
    gl.disable(gl.DEPTH_TEST);
    this.frameTextures.clear();
    this.introsDrawn.clear();

    this.prefetchAhead(state, media);

    if (state.transition && state.layers.length === 2) {
      const [a, b] = state.layers;
      if (!a || !b) {
        throw new Error('Transition frame without two layers');
      }
      await this.drawLayer(a.clip, a.localFrame, this.fromTarget, media);
      await this.drawLayer(b.clip, b.localFrame, this.toTarget, media);
      const maskTex = await this.maskFor(state.transition.name, media);
      this.drawTransition(state.transition.name, state.transition.params, state.progress, maskTex);
    } else {
      const layer = state.layers[0];
      if (!layer) {
        throw new Error('Frame without layers');
      }
      await this.drawLayer(layer.clip, layer.localFrame, this.scene, media);
    }

    await this.drawOverlays(state, media);
    this.drawPost(state);
    this.release(state, media);
    this.releaseText(state);
  }

  /** Live preview: the size of the full photos behind the pictures of the plan and the sharp part of each, by clip id (the textures are the caller's). */
  setPhotoDetails(details: ReadonlyMap<string, LiveDetail>): void {
    this.photoDetails = details;
  }

  /**
   * Draws a part of the frame of one photo scene, as if the whole frame were drawn at `view.frameWidth` x `view.frameHeight` (see `photoView.ts`).
   * Two pictures of different parts can be kept at once (`slot`); `presentView` shows one.
   */
  async renderView(state: FrameState, media: MediaProvider, view: PhotoView, slot: 0 | 1 = 0): Promise<void> {
    const layer = state.layers[0];
    if (!layer) {
      throw new Error('Frame without layers');
    }
    const gl = this.gl;
    gl.bindVertexArray(this.vao);
    gl.disable(gl.BLEND);
    gl.disable(gl.DEPTH_TEST);
    this.frameTextures.clear();
    let target = this.viewTargets[slot] ?? null;
    if (!target || target.width !== view.width || target.height !== view.height) {
      this.freeTarget(target);
      target = this.viewTargets[slot] = this.target(view.width, view.height);
    }
    this.view = view;
    try {
      await this.drawLayer(layer.clip, layer.localFrame, target, media);
    } finally {
      this.view = null;
    }
  }

  /** Copies what `renderView` drew to the canvas, which must have its size. */
  presentView(slot: 0 | 1 = 0): void {
    this.alive();
    const target = this.viewTargets[slot];
    if (target) {
      this.blitToCanvas(target);
    }
  }

  /** How many textures each cache holds (diagnostics: the exporter logs it with `--frames`). */
  cacheSizes(): Record<string, number> {
    return {
      clips: this.clipTextures.size,
      depth3d: this.depth3dTargets.size,
      titles: this.titleTextures.size,
      intros: this.introTextures.size,
      maps: this.mapTextures.size,
    };
  }

  /**
   * Copies the last rendered frame to the canvas this context belongs to (both use GL row order, so no flip), `x` pixels from its left when the
   * canvas holds several. Live preview only.
   */
  present(x = 0): void {
    this.alive();
    this.blitToCanvas(this.output, x);
  }

  private blitToCanvas({ fbo, width, height }: Target, x = 0): void {
    const gl = this.gl;
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, fbo);
    gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, null);
    if (x === 0) {
      // once a frame is on the screen the browser owes the canvas a clearing, and pays it with the next drawing but not with a copy: asked for here, or it
      // comes after the copy and leaves the canvas black
      gl.clearColor(0, 0, 0, 1);
      gl.clear(gl.COLOR_BUFFER_BIT);
    }
    gl.blitFramebuffer(0, 0, width, height, x, 0, x + width, height, gl.COLOR_BUFFER_BIT, gl.NEAREST);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
  }

  readPixelsSync(): Uint8Array {
    const gl = this.gl;
    const out = new Uint8Array(this.width * this.height * 4);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, this.output.fbo);
    gl.readPixels(0, 0, this.width, this.height, gl.RGBA, gl.UNSIGNED_BYTE, out);
    return out;
  }

  /** Compiles every transition once; returns the ones that fail (name -> message). */
  compileAllTransitions(names: string[]): Record<string, string> {
    const failures: Record<string, string> = {};
    for (const name of names) {
      try {
        this.transitionProgram(name);
      } catch (e) {
        failures[name] = e instanceof Error ? e.message : String(e);
      }
    }
    return failures;
  }

  // ---- drawing ----

  /**
   * A motion photo: its clip plays from the first frame of the scene; in `motion-still` the picture then blends into the still photo, which keeps the rest of
   * the scene with its own camera move. Both are drawn as ordinary scenes (looks, faces, inset), so the blend carries the scene's whole look.
   */
  private async drawMotion(clip: PlanClip, localFrame: number, target: Target, media: MediaProvider): Promise<void> {
    const m = clip.motion;
    if (!m) {
      return;
    }
    const video = motionVideoClip(clip);
    const blend = m.mode === 'motion-still' ? Math.max(0, m.blend ?? 0) : 0;
    if (m.mode === 'motion' || localFrame < m.frames - blend) {
      await this.drawLayer(video, Math.min(localFrame, Math.max(0, video.frames - 1)), target, media);
      return;
    }
    const still = motionStillClip(clip);
    if (localFrame >= m.frames) {
      await this.drawLayer(still, localFrame - m.frames, target, media);
      return;
    }
    const a = (this.motionFrom ??= this.target(this.width, this.height));
    const b = (this.motionTo ??= this.target(this.width, this.height));
    await this.drawLayer(video, localFrame, a, media);
    await this.drawLayer(still, 0, b, media);
    this.drawFade((localFrame - (m.frames - blend) + 0.5) / blend, a, b, target);
  }

  /** The clips a scene owns besides itself: the clip of a motion photo (so they are prefetched, kept and freed with it). */
  private motionClips(clip: PlanClip): PlanClip[] {
    return clip.motion ? [motionVideoClip(clip)] : [];
  }

  private async drawLayer(clip: PlanClip, localFrame: number, target: Target, media: MediaProvider, region?: Region): Promise<void> {
    const gl = this.gl;
    if (clip.motion && clip.kind === 'photo' && !clip.intro) {
      await this.drawMotion(clip, localFrame, target, media);
      return;
    }
    if (clip.intro) {
      await this.drawIntro(clip, clip.intro, localFrame, target, media);
      return;
    }
    if (clip.map) {
      await this.drawMapClip(clip, localFrame, target);
      return;
    }
    if (clip.collage) {
      await this.drawCollage(clip, localFrame, target, media);
      return;
    }
    if (clip.pair && !region) {
      await this.drawPairScene(clip, localFrame, target, media);
      return;
    }
    const step = this.stepCompare;
    if (step && this.splitAt > 0 && !region && (this.view !== null || (target.width === this.width && target.height === this.height)) && sceneIdOf(clip.id) === step.clip) {
      await this.drawStepCompare(clip, localFrame, target, media, step);
      return;
    }
    const tex = clip.depth3d && clip.kind === 'photo' && !clip.planet && !region ? await this.depth3dTexture(clip, localFrame, media) : await this.textureFor(clip, localFrame, media);
    const detail = await this.detailTexture(clip, localFrame, media);
    // With a sharp part the picture is computed for the whole photo at its own size; the texture is that photo reduced.
    const live = this.liveDetail(clip);
    const photo = live ? { width: live.photoWidth, height: live.photoHeight } : detail ? photoSize(clip, tex) : tex;
    const view = this.view;
    const win = sceneIdOf(clip.id) === this.cameraHold ? { x: 0, y: 0, w: 1, h: 1 } : windowAt(clip, localFrame, this.plan.fps.num / this.plan.fps.den);
    const frameW = (region?.w ?? this.width) * (view ? view.frameWidth / this.width : 1);
    const frameH = (region?.h ?? this.height) * (view ? view.frameHeight / this.height : 1);
    const look = this.lookFor(clip, frameW, frameH);
    const lookOn = !isNeutral(look) || (this.maskOverlayId !== null && look.dev.masks.some((m) => m.id === this.maskOverlayId));
    const outAspect = frameW / frameH;
    const srcAspect = lookOn ? effectiveAspect(photo.width, photo.height, look) : photo.width / photo.height;
    const rect = look.frame.rect;
    const innerAspect = look.frame.index >= 2 ? outAspect * ((rect[2] - rect[0]) / (rect[3] - rect[1])) : outAspect;
    const blur = clip.fit === 'contain-blur';
    const needBlur = blur || (look.frame.index >= 2 && look.frame.blurBackdrop);

    if (needBlur) {
      this.drawBlurBackground(tex, srcAspect, blur ? innerAspect : outAspect, BLUR.iterations, look, tex);
    }

    this.bindTarget(target);
    const part = view ? viewOf(view, region ? { x: region.x / this.width, y: region.y / this.height, w: region.w / this.width, h: region.h / this.height } : { x: 0, y: 0, w: 1, h: 1 }) : null;
    if (view && !part) {
      // this half of the diptych is off the screen
      return;
    }
    if (part) {
      gl.viewport(part.pixels.x, part.pixels.y, part.pixels.w, part.pixels.h);
    } else if (region) {
      gl.viewport(region.x, region.y, region.w, region.h);
    }
    // with the size of the full photo known but its sharp part still on its way, the same shader reads the reduced photo alone
    const twoTextures = detail !== null || view !== null;
    const layerProgram = this.layerProgramFor(look, twoTextures, view !== null);
    gl.useProgram(layerProgram);
    if (part) {
      gl.uniform4f(this.loc(layerProgram, 'uView'), part.uv.x, part.uv.y, part.uv.w, part.uv.h);
    }
    this.bindTexture(0, tex.tex);
    this.bindTexture(1, needBlur ? this.blurA.tex : this.emptyBlur);
    const lutTex = look.lut && look.lutIntensity > 0 ? this.lutFor(look.lut) : null;
    this.bindLut(lutTex ?? this.emptyLut);
    gl.uniform1i(this.loc(layerProgram, 'uSrc'), 0);
    if (twoTextures) {
      const at = detail?.region ?? NOWHERE;
      this.bindTexture(DETAIL_UNIT, detail?.texture.tex ?? this.noDetail());
      gl.uniform1i(this.loc(layerProgram, 'uDetail'), DETAIL_UNIT);
      gl.uniform4f(this.loc(layerProgram, 'uRegion'), at.x, at.y, at.w, at.h);
    }
    gl.uniform1i(this.loc(layerProgram, 'uBlur'), 1);
    gl.uniform1i(this.loc(layerProgram, 'uLut'), 2);
    gl.uniform4f(this.loc(layerProgram, 'uWindow'), win.x, win.y, win.w, win.h);
    gl.uniform1f(this.loc(layerProgram, 'uSrcAspect'), srcAspect);
    gl.uniform1f(this.loc(layerProgram, 'uOutAspect'), innerAspect);
    gl.uniform1i(this.loc(layerProgram, 'uMode'), clip.planet ? 3 : blur ? 1 : 0);
    if (clip.planet) {
      const view = planetView(clip.planet, clip.frames <= 1 ? 1 : localFrame / (clip.frames - 1));
      gl.uniform4f(this.loc(layerProgram, 'uPlanet'), view.elevation, view.d, view.scale, view.yaw);
    }
    const clipSeconds = localFrame / (this.plan.fps.num / this.plan.fps.den);
    const [coverX, coverY] = blur || clip.planet ? [0.5, 0.5] : reframeCenterAt(clip.reframe, clipSeconds, srcAspect, innerAspect);
    gl.uniform2f(this.loc(layerProgram, 'uCoverShift'), coverX - 0.5, coverY - 0.5);
    const hidden = facesAt(clip.faceBlur, clipSeconds);
    gl.uniform1i(this.loc(layerProgram, 'uFaceCount'), hidden.length / 4);
    if (hidden.length > 0) {
      const packed = new Float32Array(MAX_FACES * 4);
      packed.set(hidden);
      gl.uniform4fv(this.loc(layerProgram, 'uFace[0]'), packed);
      gl.uniform2f(this.loc(layerProgram, 'uFaceFx'), styleCode(clip.faceBlur?.style), clip.faceBlur?.strength ?? 0.8);
    }
    gl.uniform1f(this.loc(layerProgram, 'uBgGain'), 0.78);
    gl.uniform1f(this.loc(layerProgram, 'uHasBg'), 1);
    gl.uniform1i(this.loc(layerProgram, 'uLookOn'), lookOn ? 1 : 0);
    gl.uniform1f(this.loc(layerProgram, 'uOutHeight'), frameH);
    gl.uniform1i(this.loc(layerProgram, 'uFrameStyle'), look.frame.index);
    gl.uniform4f(this.loc(layerProgram, 'uFrameRect'), rect[0], rect[1], rect[2], rect[3]);
    gl.uniform3f(this.loc(layerProgram, 'uFrameColor'), look.frame.color[0], look.frame.color[1], look.frame.color[2]);
    gl.uniform1f(this.loc(layerProgram, 'uFrameRadius'), look.frame.radius);
    gl.uniform1f(this.loc(layerProgram, 'uFrameBlur'), look.frame.blurBackdrop ? 1 : 0);
    this.setLookUniforms(layerProgram, look, photo, lutTex !== null, localFrame, outAspect);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    if (clip.miniMap && !region) {
      await this.drawMiniMap(clip, localFrame, target);
    }
  }

  /**
   * Before / after of one retouch step: the scene is drawn twice, with the look before the step (into a scratch target) and with the look after it,
   * and the left of the divider is copied from the first. A thin white line marks the divider, as the plain before / after does.
   */
  private async drawStepCompare(clip: PlanClip, localFrame: number, target: Target, media: MediaProvider, step: { clip: string; before: Look | null; after: Look | null }): Promise<void> {
    const gl = this.gl;
    const split = this.splitAt;
    const overrides = this.lookOverrides;
    if (this.stepTarget && (this.stepTarget.width !== target.width || this.stepTarget.height !== target.height)) {
      this.freeTarget(this.stepTarget);
      this.stepTarget = null;
    }
    this.stepTarget ??= this.target(target.width, target.height);
    const scratch = this.stepTarget;
    this.stepCompare = null;
    this.splitAt = 0;
    try {
      this.lookOverrides = { ...(overrides ?? {}), clips: { ...(overrides?.clips ?? {}), [step.clip]: step.before } };
      await this.drawLayer(clip, localFrame, scratch, media);
      this.lookOverrides = { ...(overrides ?? {}), clips: { ...(overrides?.clips ?? {}), [step.clip]: step.after } };
      await this.drawLayer(clip, localFrame, target, media);
    } finally {
      this.lookOverrides = overrides;
      this.stepCompare = step;
      this.splitAt = split;
    }
    const x = Math.min(target.width, Math.max(-2, Math.round((this.view ? (split - this.view.x) / this.view.w : split) * target.width)));
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, scratch.fbo);
    gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, target.fbo);
    if (x > 0) {
      gl.blitFramebuffer(0, 0, x, target.height, 0, 0, x, target.height, gl.COLOR_BUFFER_BIT, gl.NEAREST);
    }
    gl.bindFramebuffer(gl.FRAMEBUFFER, target.fbo);
    if (x > -2 && x - 1 < target.width) {
      gl.enable(gl.SCISSOR_TEST);
      gl.scissor(Math.max(0, x - 1), 0, 2, target.height);
      gl.clearColor(1, 1, 1, 1);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.disable(gl.SCISSOR_TEST);
    }
    this.bindTarget(target);
  }

  /**
   * A diptych: two portrait photos side by side, each drawn like a scene of its own into half of the frame (same Ken Burns, faces, look and reframe code as a single photo,
   * only the frame is the half). The seam between them shows a blurred, darkened copy of the left photo, like the opening slide's backdrop. The right photo comes in a beat
   * after the left one (a short fade and slide), so the scene has some life; before it arrives the half shows the backdrop.
   */
  private async drawPairScene(clip: PlanClip, localFrame: number, target: Target, media: MediaProvider): Promise<void> {
    const gl = this.gl;
    const pair = clip.pair;
    if (!pair) {
      return;
    }
    const left = { ...clip, pair: null };
    const right = pairClip(clip);
    const { left: leftBox, right: rightBox } = pairRegions(pair, this.height);
    let backdropDrawn = false;
    try {
      const tex = await this.textureFor(left, localFrame, media);
      this.drawBlurBackground(tex, tex.width / tex.height, this.width / this.height, BLUR.introIterations, NEUTRAL_LOOK, tex);
      this.drawBackdrop(target, 1);
      backdropDrawn = true;
    } catch (e) {
      this.warnOnce(left.id, e);
    }
    if (!backdropDrawn) {
      this.drawBackdrop(target, 0);
    }
    await this.drawLayer(left, localFrame, target, media, leftBox);

    // Both halves come in together, with the scene's own transition.
    await this.drawLayer(right, localFrame, target, media, rightBox);
    // The halves are drawn as regions, which skip the inset: it goes once over the whole frame.
    if (clip.miniMap) {
      await this.drawMiniMap(clip, localFrame, target);
    }
  }

  /**
   * A «Foto en 3D»: the photo as its camera sees it at this frame, drawn into a picture of the photo's own proportions (see `depth3d.ts`). The scene then goes on as a photo whose
   * picture this is. When the layers cannot be loaded the scene plays flat instead of failing.
   */
  private async depth3dTexture(clip: PlanClip, localFrame: number, media: MediaProvider): Promise<ClipTexture> {
    const gl = this.gl;
    const spec = clip.depth3d;
    const photo = await this.textureFor(clip, localFrame, media);
    if (!spec) {
      return photo;
    }
    let background: ClipTexture;
    let depth: ClipTexture;
    try {
      [background, depth] = await Promise.all([this.textureFor(depth3dBackgroundClip(clip), localFrame, media), this.textureFor(depth3dDepthClip(clip), localFrame, media)]);
    } catch (e) {
      this.warnOnce(clip.id + '#3d', e);
      return photo;
    }
    // as sharp as a flat photo of the scene would be (see depth3dTargetSize)
    const { width, height } = depth3dTargetSize(this.width, this.height, photo.width, photo.height, this.maxTextureSize());
    let made = this.depth3dTargets.get(clip.id);
    if (!made || made.target.width !== width || made.target.height !== height) {
      if (made) {
        this.dropTexture(made.target.tex);
        this.dropFramebuffer(made.target.fbo);
      }
      const target = this.target(width, height);
      // With a mip chain, like a photo: soft focus, denoise, sharpen, clarity, glow and face blur read its coarser levels, and the blurred backdrop minifies it.
      gl.bindTexture(gl.TEXTURE_2D, target.tex);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
      made = { target, entry: { tex: target.tex, width, height, video: false } };
      this.depth3dTargets.set(clip.id, made);
    }
    if (!this.depth3dProgram) {
      this.depth3dProgram = this.program(VERTEX_SHADER, DEPTH3D_FS, 'depth3d');
    }
    const program = this.depth3dProgram;
    const frames = clip.frames <= 1 ? 1 : clip.frames - 1;
    const camera = depth3dCamera(depth3dMotion(spec.motion), spec.amount ?? 0.5, Math.min(1, Math.max(0, localFrame / frames)), photo.width / photo.height);
    this.bindTarget(made.target);
    gl.useProgram(program);
    this.bindTexture(0, photo.tex);
    this.bindTexture(1, background.tex);
    this.bindTexture(2, depth.tex);
    gl.uniform1i(this.loc(program, 'uPhoto'), 0);
    gl.uniform1i(this.loc(program, 'uBg'), 1);
    gl.uniform1i(this.loc(program, 'uDepth'), 2);
    gl.uniform2f(this.loc(program, 'uShift'), camera.shift[0], camera.shift[1]);
    gl.uniform1f(this.loc(program, 'uZoom'), camera.zoom);
    gl.uniform2f(this.loc(program, 'uPad'), camera.pad[0], camera.pad[1]);
    gl.uniform1f(this.loc(program, 'uRef'), DEPTH3D_REFERENCE);
    gl.uniform1f(this.loc(program, 'uLod'), Math.max(0, Math.log2(Math.max(photo.width, photo.height) / Math.max(width, height))));
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    gl.bindTexture(gl.TEXTURE_2D, made.target.tex);
    gl.generateMipmap(gl.TEXTURE_2D);
    return made.entry;
  }

  private maxTextureSizeValue = 0;

  private maxTextureSize(): number {
    if (this.maxTextureSizeValue <= 0) {
      this.maxTextureSizeValue = Number(this.gl.getParameter(this.gl.MAX_TEXTURE_SIZE)) || 4096;
    }
    return this.maxTextureSizeValue;
  }

  /** Frees the picture a 3D scene was drawn into. */
  private freeDepth3d(id: string): void {
    const made = this.depth3dTargets.get(id);
    if (made) {
      this.dropTexture(made.target.tex);
      this.dropFramebuffer(made.target.fbo);
      this.depth3dTargets.delete(id);
    }
  }

  /** The right photo of a diptych as a scene of its own (its textures are cached and freed like a clip's). */
  private pairClips(clip: PlanClip): PlanClip[] {
    return clip.pair ? [pairClip(clip)] : [];
  }

  /**
   * Corner inset with the position along the GPX track, drawn over the picture of the clip (so transitions carry it along). Only the corner it paints is drawn with
   * Canvas 2D and uploaded, and only when the marker has moved.
   */
  private async drawMiniMap(clip: PlanClip, localFrame: number, target: Target): Promise<void> {
    const gl = this.gl;
    const mini = clip.miniMap;
    if (!mini) {
      return;
    }
    const geo = await loadGeo();
    await ensureTextFonts([(PALETTES[mini.style] ?? PALETTES.classic).fontLabel]);
    const box = miniMapPaintRect(this.width, this.height, mini.corner);
    if (!this.miniCanvas || this.miniCanvas.width !== box.w || this.miniCanvas.height !== box.h) {
      this.miniCanvas = new OffscreenCanvas(box.w, box.h);
      this.miniKey = '';
    }
    if (!this.miniTexture) {
      const made = this.newTexture();
      if (!made) {
        throw new Error('Cannot create a texture');
      }
      this.miniTexture = made;
    }
    const p = clip.frames <= 1 ? 1 : Math.min(1, Math.max(0, localFrame / (clip.frames - 1)));
    const baseKey = `${clip.id}|${mini.corner}|${mini.style}|${box.x},${box.y},${box.w},${box.h}`;
    const key = `${baseKey}|${mini.color ?? ''}|${miniMapState(mini, this.width, this.height, p)}`;
    if (key !== this.miniKey) {
      if (!this.miniBase || baseKey !== this.miniBaseKey) {
        this.miniBase = new OffscreenCanvas(box.w, box.h);
        const base = this.miniBase.getContext('2d');
        if (!base) {
          throw new Error('2D canvas not available');
        }
        base.setTransform(1, 0, 0, 1, -box.x, -box.y);
        drawMapInsetBase(base, this.width, this.height, mini, geo);
        this.miniBaseKey = baseKey;
      }
      const ctx = this.miniCanvas.getContext('2d');
      if (!ctx) {
        throw new Error('2D canvas not available');
      }
      ctx.setTransform(1, 0, 0, 1, 0, 0);
      ctx.clearRect(0, 0, box.w, box.h);
      ctx.drawImage(this.miniBase, 0, 0);
      ctx.setTransform(1, 0, 0, 1, -box.x, -box.y);
      drawMapInsetTrack(ctx, this.width, this.height, mini, p);
      ctx.setTransform(1, 0, 0, 1, 0, 0);
      this.uploadCanvas(this.miniTexture, this.miniCanvas);
      this.miniKey = key;
    }
    this.bindTarget(target);
    // The quad covers just the corner: the viewport is that rectangle (GL rows go up from the bottom).
    gl.viewport(box.x, target.height - (box.y + box.h), box.w, box.h);
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
    gl.useProgram(this.overlayProgram);
    this.bindTexture(0, this.miniTexture);
    gl.uniform1i(this.loc(this.overlayProgram, 'uTex'), 0);
    gl.uniform1f(this.loc(this.overlayProgram, 'uAlpha'), 1);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    gl.disable(gl.BLEND);
    gl.viewport(0, 0, target.width, target.height);
  }

  /** Travel map: drawn with Canvas 2D from the bundled offline data, then composited like a photo. */
  private async drawMapClip(clip: PlanClip, localFrame: number, target: Target): Promise<void> {
    const gl = this.gl;
    const spec = clip.map;
    if (!spec) {
      return;
    }
    const geo = await loadGeo();
    if (!this.mapCanvas) {
      this.mapCanvas = new OffscreenCanvas(this.width, this.height);
    }
    const ctx = this.mapCanvas.getContext('2d');
    if (!ctx) {
      throw new Error('2D canvas not available');
    }
    const p = clip.frames <= 1 ? 1 : Math.min(1, Math.max(0, localFrame / (clip.frames - 1)));
    const tiles = spec.online ? await loadTiles(spec, this.width, this.height) : null;
    drawMapFrame(ctx, this.width, this.height, spec, p, geo, { tiles });
    let tex = this.mapTextures.get(clip.id);
    if (!tex) {
      const made = this.newTexture();
      if (!made) {
        throw new Error('Cannot create a texture');
      }
      tex = made;
      this.mapTextures.set(clip.id, tex);
    }
    this.uploadCanvas(tex, this.mapCanvas);
    const outAspect = this.width / this.height;
    this.bindTarget(target);
    gl.useProgram(this.layerProgram);
    this.bindTexture(0, tex);
    this.bindTexture(1, this.emptyBlur);
    gl.uniform1i(this.loc(this.layerProgram, 'uSrc'), 0);
    gl.uniform1i(this.loc(this.layerProgram, 'uBlur'), 1);
    gl.uniform4f(this.loc(this.layerProgram, 'uWindow'), 0, 0, 1, 1);
    gl.uniform1f(this.loc(this.layerProgram, 'uSrcAspect'), outAspect);
    this.bindLut(this.emptyLut);
    gl.uniform1i(this.loc(this.layerProgram, 'uLut'), 2);
    gl.uniform1i(this.loc(this.layerProgram, 'uLookOn'), 0);
    gl.uniform1i(this.loc(this.layerProgram, 'uFrameStyle'), 0);
    gl.uniform1f(this.loc(this.layerProgram, 'uOutHeight'), this.height);
    this.setLookUniforms(this.layerProgram, NEUTRAL_LOOK, { width: 1, height: 1 }, false, 0, outAspect);
    gl.uniform1f(this.loc(this.layerProgram, 'uOutAspect'), outAspect);
    gl.uniform1i(this.loc(this.layerProgram, 'uMode'), 0);
    gl.uniform1f(this.loc(this.layerProgram, 'uBgGain'), 1);
    gl.uniform1f(this.loc(this.layerProgram, 'uHasBg'), 0);
    this.resetSceneUniforms(this.layerProgram);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  }

  /**
   * Uniforms of the layer shader that only a photo or video scene sets (hidden faces, cover crop shift). Uniforms live on the program, so every
   * other draw with it (map, backdrop) clears them: otherwise it shows the blurred faces or the crop of the scene drawn before.
   */
  private resetSceneUniforms(program: WebGLProgram): void {
    const gl = this.gl;
    gl.uniform2f(this.loc(program, 'uCoverShift'), 0, 0);
    gl.uniform1i(this.loc(program, 'uFaceCount'), 0);
  }

  /** Uploads a canvas into an existing texture (no mipmaps: the canvas has the size of the frame). */
  private uploadCanvas(tex: WebGLTexture, canvas: OffscreenCanvas): void {
    const gl = this.gl;
    gl.bindTexture(gl.TEXTURE_2D, tex);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, canvas.width, canvas.height, 0, gl.RGBA, gl.UNSIGNED_BYTE, canvas as unknown as TexImageSource);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
  }

  /** The text layer of this frame (titles, captions, credits) as a transparent texture; null when no text is visible. */
  private textLayer(state: FrameState): WebGLTexture | null {
    const key = textLayerKey(this.width, this.height, state.texts);
    if (key === '') {
      return null;
    }
    if (!this.textCanvas) {
      this.textCanvas = new OffscreenCanvas(this.width, this.height);
    }
    if (!this.textTexture) {
      const made = this.newTexture();
      if (!made) {
        throw new Error('Cannot create a texture');
      }
      this.textTexture = made;
    }
    if (key !== this.textKey) {
      const ctx = this.textCanvas.getContext('2d');
      if (!ctx) {
        throw new Error('2D canvas not available');
      }
      ctx.setTransform(1, 0, 0, 1, 0, 0);
      ctx.clearRect(0, 0, this.width, this.height);
      this.textHas = drawTexts(ctx, this.width, this.height, state.texts);
      this.uploadCanvas(this.textTexture, this.textCanvas);
      this.textKey = key;
    }
    return this.textHas ? this.textTexture : null;
  }

  /** Forgets the cached text layer (the plan's texts were edited in place). */
  invalidateText(): void {
    this.textKey = '';
  }

  /** Opening slide: the first photo blurred a lot and darkened, with the place and the date on top. */
  private async drawIntro(clip: PlanClip, intro: NonNullable<PlanClip['intro']>, localFrame: number, target: Target, media: MediaProvider): Promise<void> {
    const gl = this.gl;
    const outAspect = this.width / this.height;
    let hasBg = 0;
    if (clip.asset) {
      const tex = await this.textureFor(clip, localFrame, media);
      this.drawBlurBackground(tex, tex.width / tex.height, outAspect, BLUR.introIterations, NEUTRAL_LOOK, tex);
      hasBg = 1;
    }
    // Text first: uploading its texture rebinds the active texture unit.
    const introStyle = INTRO_STYLES[intro.style ?? 'classic'] ?? (INTRO_STYLES.classic as IntroStyle);
    // The exact faces (weight and italic): the texture is cached, so a face still loading would stay in a fallback font for the whole slide.
    await ensureFontFaces([introPlaceFont(introStyle, 40), introDateFont(introStyle, 40)]);
    const text = this.introTexture(intro.place ?? '', intro.date ?? '', intro.style ?? 'classic');
    this.drawBackdrop(target, hasBg);

    const fps = this.plan.fps.num / this.plan.fps.den;
    const alpha = introTextAlpha(localFrame, fps);
    if (alpha > 0) {
      gl.enable(gl.BLEND);
      gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
      gl.useProgram(this.overlayProgram);
      this.bindTexture(0, text);
      gl.uniform1i(this.loc(this.overlayProgram, 'uTex'), 0);
      gl.uniform1f(this.loc(this.overlayProgram, 'uAlpha'), alpha);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      gl.disable(gl.BLEND);
    }
  }

  /** Blurred, darkened backdrop with a soft vignette (opening slide, collage). `blurA` must hold the blurred picture when `hasBg` is 1. */
  private drawBackdrop(target: Target, hasBg: number): void {
    const gl = this.gl;
    const outAspect = this.width / this.height;
    this.bindTarget(target);
    gl.useProgram(this.layerProgram);
    this.bindTexture(0, this.emptyTexture);
    this.bindTexture(1, hasBg ? this.blurA.tex : this.emptyBlur);
    gl.uniform1i(this.loc(this.layerProgram, 'uSrc'), 0);
    gl.uniform1i(this.loc(this.layerProgram, 'uBlur'), 1);
    gl.uniform4f(this.loc(this.layerProgram, 'uWindow'), this.view?.x ?? 0, this.view?.y ?? 0, this.view?.w ?? 1, this.view?.h ?? 1);
    gl.uniform1f(this.loc(this.layerProgram, 'uSrcAspect'), outAspect);
    gl.uniform1f(this.loc(this.layerProgram, 'uOutAspect'), outAspect);
    gl.uniform1i(this.loc(this.layerProgram, 'uMode'), 2);
    gl.uniform1f(this.loc(this.layerProgram, 'uBgGain'), BLUR.introGain);
    gl.uniform1f(this.loc(this.layerProgram, 'uHasBg'), hasBg);
    this.bindLut(this.emptyLut);
    gl.uniform1i(this.loc(this.layerProgram, 'uLut'), 2);
    gl.uniform1i(this.loc(this.layerProgram, 'uLookOn'), 0);
    gl.uniform1i(this.loc(this.layerProgram, 'uFrameStyle'), 0);
    this.setLookUniforms(this.layerProgram, NEUTRAL_LOOK, { width: 1, height: 1 }, false, 0, outAspect);
    this.resetSceneUniforms(this.layerProgram);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  }

  /** Collage scene: a backdrop, then every photo of the template with its slow zoom and its entrance. */
  private async drawCollage(clip: PlanClip, localFrame: number, target: Target, media: MediaProvider): Promise<void> {
    const gl = this.gl;
    const collage = clip.collage;
    if (!collage) {
      return;
    }
    const fps = this.plan.fps.num / this.plan.fps.den;
    const textures: (ClipTexture | null)[] = [];
    for (const pseudo of this.collageClips(clip)) {
      try {
        textures.push(pseudo.asset ? await this.textureFor(pseudo, localFrame, media) : null);
      } catch (e) {
        this.warnOnce(pseudo.id, e);
        textures.push(null);
      }
    }
    const bg = collage.spec.background;
    const first = textures.find((t) => t !== null) ?? null;
    if (bg === 'blur' && first) {
      this.drawBlurBackground(first, first.width / first.height, this.width / this.height, BLUR.introIterations, NEUTRAL_LOOK, first);
      this.drawBackdrop(target, 1);
    } else if (bg === 'blur') {
      this.drawBackdrop(target, 0);
    } else {
      const [r, g, b] = parseColor(bg, [0.06, 0.07, 0.09]);
      this.bindTarget(target);
      gl.clearColor(r, g, b, 1);
      gl.clear(gl.COLOR_BUFFER_BIT);
    }
    for (const { index, draw } of collageDraws(collage, localFrame, clip.frames, fps, this.width, this.height)) {
      const tex = textures[index];
      if (tex) {
        draw.srcAspect = tex.width / tex.height;
        this.overlayPass.paint(target, draw, tex.tex);
      }
    }
  }

  /** Particles over the scene: one instanced quad per particle, positions computed in the vertex shader from the seed and the time. */
  private drawParticles(po: PlanOverlay, t: number, duration: number): void {
    const gl = this.gl;
    const spec = particleSpecOf(po.item.source, po.item.particles);
    const def = PARTICLE_BY_ID.get(spec.style);
    const count = particleCount(spec);
    const alpha = overlayDraw(po, 1, 1, t, duration, this.width, this.height).alpha;
    if (!def || count <= 0 || alpha <= 0.001) {
      return;
    }
    const program = (this.particleProgram ??= this.program(PARTICLE_VS, PARTICLE_FS, 'particles'));
    this.bindTarget(this.scene);
    gl.useProgram(program);
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, def.additive ? gl.ONE : gl.ONE_MINUS_SRC_ALPHA);
    const L = (name: string): WebGLUniformLocation | null => this.loc(program, name);
    gl.uniform2f(L('uFrame'), this.width, this.height);
    gl.uniform1f(L('uTime'), t);
    gl.uniform1f(L('uSpeed'), spec.speed);
    gl.uniform1f(L('uSize'), spec.size);
    gl.uniform1f(L('uSeed'), spec.seed);
    gl.uniform1i(L('uStyle'), def.index);
    gl.uniform1i(L('uCount'), count);
    const rgb = parseColor(spec.color ?? def.color, [1, 1, 1]);
    gl.uniform3f(L('uColor'), rgb[0], rgb[1], rgb[2]);
    gl.uniform1f(L('uUseColor'), spec.color || (def.color && def.id !== 'confetti') ? 1 : 0);
    gl.uniform1f(L('uAlpha'), alpha);
    gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, count);
    gl.disable(gl.BLEND);
  }

  /** The photos of a collage as pseudo clips (their textures are cached and freed like a clip's). */
  private collageClips(clip: PlanClip): PlanClip[] {
    return (clip.collage?.cells ?? []).map((cell, i) => ({
      id: `${clip.id}#${i}`,
      kind: 'photo' as const,
      asset: cell.asset,
      assetWidth: cell.assetWidth,
      assetHeight: cell.assetHeight,
      startFrame: clip.startFrame,
      frames: clip.frames,
      fit: 'cover' as const,
    }));
  }

  private warnOnce(key: string, error: unknown): void {
    if (!this.overlayWarned.has(key)) {
      this.overlayWarned.add(key);
      console.warn(`Overlay media ${key} could not be drawn:`, error);
    }
  }

  /** Pictures, videos and stickers over the finished scene, bottom first. */
  private async drawOverlays(state: FrameState, media: MediaProvider): Promise<void> {
    for (const active of state.overlays ?? []) {
      const po = active.overlay;
      if (po.item.kind === 'particles') {
        this.drawParticles(po, active.t, active.duration);
        continue;
      }
      if (po.item.kind === 'blur') {
        // A blur patch has no picture: the pass reads the frame so far, and any texture will do for the (unused) source.
        this.overlayPass.paint(this.scene, overlayDraw(po, 1, 1, active.t, active.duration, this.width, this.height), this.overlayScratch.tex);
        continue;
      }
      let tex: ClipTexture | null = null;
      try {
        tex = await this.overlayTexture(po, active.localFrame, media);
      } catch (e) {
        this.warnOnce(po.id, e);
      }
      if (!tex) {
        continue;
      }
      const item = po.item;
      const w = item.sourceWidth > 0 ? item.sourceWidth : tex.width;
      const h = item.sourceHeight > 0 ? item.sourceHeight : tex.height;
      this.overlayPass.paint(this.scene, overlayDraw(po, w, h, active.t, active.duration, this.width, this.height), tex.tex);
    }
  }

  private pseudoOverlayClip(po: PlanOverlay): PlanClip {
    return { id: `ov:${po.id}`, kind: po.item.kind === 'video' ? 'video' : 'photo', asset: po.asset, assetWidth: po.assetWidth, assetHeight: po.assetHeight, startFrame: po.startFrame, frames: po.frames, fit: 'cover' };
  }

  private overlayTexture(po: PlanOverlay, localFrame: number, media: MediaProvider): Promise<ClipTexture | null> {
    if (po.item.kind === 'sticker') {
      return this.stickerTexture(po.item.source);
    }
    return po.asset ? this.textureFor(this.pseudoOverlayClip(po), localFrame, media) : Promise.resolve(null);
  }

  /** A bundled sticker drawn once from its SVG at 512 px. */
  private stickerTexture(source: string): Promise<ClipTexture | null> {
    let p = this.stickerTextures.get(source);
    if (!p) {
      p = (async () => {
        const entry = STICKER_CATALOG.find((s) => `sticker:${s.id}` === source);
        if (!entry) {
          return null;
        }
        const img = new Image();
        img.src = 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(entry.svg);
        await img.decode();
        const canvas = new OffscreenCanvas(512, 512);
        const ctx = canvas.getContext('2d');
        if (!ctx) {
          return null;
        }
        ctx.drawImage(img, 0, 0, 512, 512);
        return { tex: this.createTexture(512, 512, canvas as unknown as TexImageSource), width: 512, height: 512, video: false };
      })();
      this.stickerTextures.set(source, p);
    }
    return p;
  }

  private drawBlurBackground(tex: ClipTexture, srcAspect: number, outAspect: number, iterations: number, look: ResolvedLook, size: { width: number; height: number }): void {
    const gl = this.gl;
    this.bindTarget(this.blurA);
    gl.useProgram(this.coverProgram);
    this.bindTexture(0, tex.tex);
    this.bindLut(this.emptyLut);
    gl.uniform1i(this.loc(this.coverProgram, 'uSrc'), 0);
    gl.uniform1i(this.loc(this.coverProgram, 'uLut'), 2);
    gl.uniform1f(this.loc(this.coverProgram, 'uSrcAspect'), srcAspect);
    gl.uniform1f(this.loc(this.coverProgram, 'uOutAspect'), outAspect);
    this.setLookUniforms(this.coverProgram, look, size, false, 0, outAspect, true);
    gl.drawArrays(gl.TRIANGLES, 0, 3);

    gl.useProgram(this.blurProgram);
    gl.uniform1i(this.loc(this.blurProgram, 'uTex'), 0);
    // Step of exactly one texel: a wider step skips texels and lets texel-scale noise through (banding/checker).
    const sx = BLUR.stepTexels / this.blurA.width;
    const sy = BLUR.stepTexels / this.blurA.height;
    for (let i = 0; i < iterations; i++) {
      this.bindTarget(this.blurB);
      this.bindTexture(0, this.blurA.tex);
      gl.uniform2f(this.loc(this.blurProgram, 'uStep'), sx, 0);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      this.bindTarget(this.blurA);
      this.bindTexture(0, this.blurB.tex);
      gl.uniform2f(this.loc(this.blurProgram, 'uStep'), 0, sy);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
    }
  }

  /**
   * Texture of the mask a transition needs: null when it needs none, undefined when it needs one that cannot be loaded (then it is drawn as
   * a plain fade, never an error).
   */
  private async maskFor(name: string, media: MediaProvider): Promise<WebGLTexture | null | undefined> {
    if (!textureSampler(getTransition(name))) {
      return null;
    }
    const file = getTransitionMask(name);
    if (!file || !media.loadMask) {
      return undefined;
    }
    let tex = this.maskTextures.get(file);
    if (tex === undefined) {
      try {
        const source = await media.loadMask(file);
        const created = this.newTexture();
        if (!created) {
          throw new Error('Cannot create a mask texture');
        }
        const gl = this.gl;
        gl.activeTexture(gl.TEXTURE0 + 2);
        gl.bindTexture(gl.TEXTURE_2D, created);
        gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE, source);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
        tex = created;
      } catch (e) {
        console.error(`The mask ${file} cannot be loaded; ${name} is drawn as a fade:`, e);
        tex = null;
      }
      this.maskTextures.set(file, tex);
    }
    return tex ?? undefined;
  }

  private drawTransition(name: string, params: Record<string, unknown>, progress: number, maskTex: WebGLTexture | null | undefined): void {
    const gl = this.gl;
    if (maskTex === undefined) {
      this.drawFade(progress);
      return;
    }
    let program: WebGLProgram;
    try {
      program = this.transitionProgram(name);
    } catch (e) {
      // A transition that does not compile on this GPU (an imported one, say) must not stop the export or freeze the preview.
      if (!this.transitionWarned.has(name)) {
        this.transitionWarned.add(name);
        console.warn(`The transition ${name} does not compile here and is drawn as a fade:`, e);
      }
      this.drawFade(progress);
      return;
    }
    this.bindTarget(this.scene);
    gl.useProgram(program);
    this.bindTexture(0, this.fromTarget.tex);
    this.bindTexture(1, this.toTarget.tex);
    gl.uniform1i(this.loc(program, '_from'), 0);
    gl.uniform1i(this.loc(program, '_to'), 1);
    gl.uniform1f(this.loc(program, 'progress'), progress);
    gl.uniform1f(this.loc(program, 'ratio'), this.width / this.height);
    applyUniforms(gl, program, paramUniforms(getTransition(name), params));
    const sampler = textureSampler(getTransition(name));
    if (sampler && maskTex) {
      gl.activeTexture(gl.TEXTURE0 + 2);
      gl.bindTexture(gl.TEXTURE_2D, maskTex);
      gl.uniform1i(this.loc(program, sampler), 2);
    }
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  }

  private drawFade(progress: number, from: Target = this.fromTarget, to: Target = this.toTarget, out: Target = this.scene): void {
    const gl = this.gl;
    let program = this.transitionPrograms.get(FADE_FALLBACK.name);
    if (!program) {
      program = this.program(VERTEX_SHADER, buildFragmentShader(FADE_FALLBACK), 'transition fallback');
      this.transitionPrograms.set(FADE_FALLBACK.name, program);
    }
    this.bindTarget(out);
    gl.useProgram(program);
    this.bindTexture(0, from.tex);
    this.bindTexture(1, to.tex);
    gl.uniform1i(this.loc(program, '_from'), 0);
    gl.uniform1i(this.loc(program, '_to'), 1);
    gl.uniform1f(this.loc(program, 'progress'), progress);
    gl.uniform1f(this.loc(program, 'ratio'), this.width / this.height);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  }

  private drawPost(state: FrameState): void {
    const gl = this.gl;
    // Create the title texture first: uploading a texture rebinds the active texture unit.
    let titleTex = this.emptyTexture;
    let alpha = 0;
    if (state.title) {
      titleTex = this.titleTexture(state.title.title.text);
      alpha = state.title.alpha;
    }
    const textTex = this.textLayer(state);
    this.bindTarget(this.output);
    gl.useProgram(this.postProgram);
    this.bindTexture(0, this.scene.tex);
    this.bindTexture(1, titleTex);
    this.bindTexture(2, textTex ?? this.emptyTexture);
    gl.uniform1i(this.loc(this.postProgram, 'uScene'), 0);
    gl.uniform1i(this.loc(this.postProgram, 'uTitle'), 1);
    gl.uniform1i(this.loc(this.postProgram, 'uText'), 2);
    gl.uniform1f(this.loc(this.postProgram, 'uFade'), state.fade);
    gl.uniform1f(this.loc(this.postProgram, 'uTitleAlpha'), alpha);
    gl.uniform1f(this.loc(this.postProgram, 'uTextOn'), textTex ? 1 : 0);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  }

  // ---- looks ----

  /** The look of a clip: the plan's (or the live override's) merged with the film's. */
  private lookFor(clip: PlanClip, width = this.width, height = this.height): ResolvedLook {
    if (!this.looksOn || clip.intro) {
      return NEUTRAL_LOOK;
    }
    const o = this.lookOverrides;
    const sceneId = sceneIdOf(clip.id);
    const own = o?.clips && sceneId in o.clips ? o.clips[sceneId] : clip.look;
    const film = o && 'film' in o ? o.film : this.plan.look;
    return resolveLook(own, film, width, height);
  }

  private lutFor(key: string): WebGLTexture | null {
    let tex = this.lutTextures.get(key);
    if (!tex) {
      const lut = this.plan.luts?.[key];
      if (!lut) {
        return null;
      }
      tex = this.createLut(lut);
      this.lutTextures.set(key, tex);
    }
    return tex;
  }

  /** RGBA16F 3D texture from a plan LUT (red fastest, like the .cube order). An empty `data` makes an identity cube. */
  private createLut(lut: PlanLut): WebGLTexture {
    const gl = this.gl;
    const n = lut.size;
    const rgba = new Float32Array(n * n * n * 4);
    if (lut.data) {
      const bytes = Uint8Array.from(atob(lut.data), (ch) => ch.charCodeAt(0));
      const view = new DataView(bytes.buffer);
      for (let i = 0; i < n * n * n; i++) {
        rgba[i * 4] = view.getUint16(i * 6, true) / 65535;
        rgba[i * 4 + 1] = view.getUint16(i * 6 + 2, true) / 65535;
        rgba[i * 4 + 2] = view.getUint16(i * 6 + 4, true) / 65535;
        rgba[i * 4 + 3] = 1;
      }
    } else {
      for (let b = 0; b < n; b++) {
        for (let g = 0; g < n; g++) {
          for (let r = 0; r < n; r++) {
            const i = (r + n * (g + n * b)) * 4;
            rgba[i] = r / (n - 1);
            rgba[i + 1] = g / (n - 1);
            rgba[i + 2] = b / (n - 1);
            rgba[i + 3] = 1;
          }
        }
      }
    }
    const tex = this.newTexture();
    if (!tex) {
      throw new Error('Cannot create a 3D texture');
    }
    gl.activeTexture(gl.TEXTURE0 + 2);
    gl.bindTexture(gl.TEXTURE_3D, tex);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
    // A lost context (the browser drops the oldest of its 16, or the preview is closed) ignores pixelStorei but still checks the flags on a 3D upload: it logs a warning. Nothing to upload then.
    if (!gl.isContextLost()) {
      gl.texImage3D(gl.TEXTURE_3D, 0, gl.RGBA16F, n, n, n, 0, gl.RGBA, gl.FLOAT, rgba);
    }
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    gl.texParameteri(gl.TEXTURE_3D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_3D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_3D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_3D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_3D, gl.TEXTURE_WRAP_R, gl.CLAMP_TO_EDGE);
    lutSizes.set(tex, n);
    return tex;
  }

  private bindLut(tex: WebGLTexture): void {
    const gl = this.gl;
    gl.activeTexture(gl.TEXTURE0 + 2);
    gl.bindTexture(gl.TEXTURE_3D, tex);
  }

  /** Sets every look uniform of `program` (the layer and cover shaders share the same block). `geometryOnly` skips the colour part. */
  private setLookUniforms(program: WebGLProgram, look: ResolvedLook, size: { width: number; height: number }, hasLut: boolean, localFrame: number, outAspect: number, geometryOnly = false): void {
    const gl = this.gl;
    const f = (name: string, v: number): void => gl.uniform1f(this.loc(program, name), v);
    const odd = look.rotateSteps % 2 === 1;
    const rw = odd ? size.height : size.width;
    const rh = odd ? size.width : size.height;
    gl.uniform4f(this.loc(program, 'uCrop'), look.crop.x, look.crop.y, look.crop.w, look.crop.h);
    gl.uniform1i(this.loc(program, 'uRot'), look.rotateSteps);
    f('uAngle', (look.straighten * Math.PI) / 180);
    const fit = geometryFit(look.straighten, look.geometry, rw, rh);
    f('uZoom', fit.zoom);
    gl.uniform2f(this.loc(program, 'uPShift'), fit.tx, fit.ty);
    gl.uniform3f(this.loc(program, 'uPersp'), look.geometry.kv, look.geometry.kh, look.geometry.kd);
    gl.uniform2f(this.loc(program, 'uRotDims'), rw, rh);
    gl.uniform2f(this.loc(program, 'uTexSize'), size.width, size.height);
    if (geometryOnly) {
      return;
    }
    this.setBackdropUniforms(program, look);
    const eyes = new Float32Array(48);
    look.redEye.forEach((e, i) => {
      eyes[i * 3] = e.x;
      eyes[i * 3 + 1] = e.y;
      eyes[i * 3 + 2] = e.r;
    });
    gl.uniform3fv(this.loc(program, 'uRedEye[0]'), eyes);
    gl.uniform1i(this.loc(program, 'uRedEyeCount'), look.redEye.length);
    f('uExposure', look.exposure);
    f('uBrightness', look.brightness);
    f('uContrast', look.contrast);
    f('uSaturation', look.saturation);
    f('uVibrance', look.vibrance);
    f('uWarmth', look.warmth);
    f('uTint', look.tint);
    f('uHighlights', look.highlights);
    f('uShadows', look.shadows);
    f('uSharpen', look.sharpen);
    f('uDehaze', look.dehaze);
    f('uDenoise', look.denoise);
    this.setDevelopUniforms(program, look, size);
    const p = look.preset;
    f('uPresetMix', p ? look.presetIntensity : 0);
    gl.uniform4f(this.loc(program, 'uPA'), p?.contrast ?? 0, p?.saturation ?? 0, p?.fade ?? 0, p?.mono ?? 0);
    gl.uniform3f(this.loc(program, 'uPGain'), p?.gain[0] ?? 1, p?.gain[1] ?? 1, p?.gain[2] ?? 1);
    gl.uniform3f(this.loc(program, 'uPShadow'), p?.shadowTint[0] ?? 0, p?.shadowTint[1] ?? 0, p?.shadowTint[2] ?? 0);
    gl.uniform3f(this.loc(program, 'uPHigh'), p?.highlightTint[0] ?? 0, p?.highlightTint[1] ?? 0, p?.highlightTint[2] ?? 0);
    f('uLutMix', hasLut ? look.lutIntensity : 0);
    const lutTex = hasLut && look.lut ? this.lutTextures.get(look.lut) : undefined;
    f('uLutSize', lutTex ? (lutSizes.get(lutTex) ?? 2) : 2);
    f('uVignette', look.vignette);
    f('uGrain', look.grain);
    f('uGlow', look.glow);
    f('uBlurFx', look.blur);
    gl.uniform1i(this.loc(program, 'uLeak'), look.leak);
    f('uLeakAmount', look.leakAmount);
    gl.uniform1i(this.loc(program, 'uFx'), look.fx);
    f('uFxAmount', look.fxAmount);
    const fps = this.plan.fps.num / this.plan.fps.den;
    f('uTime', localFrame / fps);
    f('uFrameNo', localFrame);
    f('uOutAspectReal', outAspect);
  }

  // ---- manual editing (curve, HSL, grading, masks) ----

  private curveTexture(data: Float32Array | null): WebGLTexture {
    const gl = this.gl;
    if (!data) {
      this.emptyCurve ??= this.makeCurveTexture(null);
      return this.emptyCurve;
    }
    let tex = this.curveTextures.get(data);
    if (!tex) {
      tex = this.makeCurveTexture(data);
      this.curveTextures.set(data, tex);
    }
    void gl;
    return tex;
  }

  private makeCurveTexture(data: Float32Array | null): WebGLTexture {
    const gl = this.gl;
    const tex = this.newTexture();
    if (!tex) {
      throw new Error('Cannot create a curve texture');
    }
    const rgba = data ?? Float32Array.from({ length: 1024 }, (_, i) => (i % 4 === 3 ? 1 : Math.floor(i / 4) / 255));
    gl.activeTexture(gl.TEXTURE0 + 3);
    gl.bindTexture(gl.TEXTURE_2D, tex);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA16F, 256, 1, 0, gl.RGBA, gl.FLOAT, rgba);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    return tex;
  }

  /** The background blur: its texture on unit 5 and its numbers. Off (the default and what every other draw gets) switches the shader's branch off. */
  private setBackdropUniforms(program: WebGLProgram, look: ResolvedLook): void {
    const gl = this.gl;
    const b = look.backdrop;
    const tex = b.on && b.raster ? this.backdropTexture(b.raster, b.softness) : null;
    gl.uniform1i(this.loc(program, 'uBgOn'), tex ? 1 : 0);
    this.emptyBackdrop ??= this.uploadBackdrop(3, 3, new Uint8Array(27));
    this.bindTexture(5, tex ?? this.emptyBackdrop);
    gl.activeTexture(gl.TEXTURE0);
    gl.uniform1i(this.loc(program, 'uBgTex'), 5);
    if (!tex) {
      return;
    }
    gl.uniform3f(this.loc(program, 'uBg'), b.radius, b.bloom, 0);
  }

  /** RGB8 texture of the subject coverage, the distance to the subject and the grown coverage, baked from the raster and cached by it and the edge softness. */
  private backdropTexture(raster: { width: number; height: number; data: string }, softness: number): WebGLTexture | null {
    const gl = this.gl;
    const key = `${raster.width}x${raster.height}:${Math.round(softness * 100)}:${raster.data}`;
    const cached = this.backdropTextures.get(key);
    if (cached) {
      return cached;
    }
    const map = backdropMap(raster, softness);
    if (!map) {
      return null;
    }
    const t = this.uploadBackdrop(map.width, map.height, map.data);
    this.backdropTextures.set(key, t);
    if (this.backdropTextures.size > 6) {
      const oldest = this.backdropTextures.keys().next().value as string;
      this.dropTexture(this.backdropTextures.get(oldest) ?? null);
      this.backdropTextures.delete(oldest);
    }
    return t;
  }

  private uploadBackdrop(width: number, height: number, data: Uint8Array): WebGLTexture {
    const gl = this.gl;
    const t = this.newTexture();
    if (!t) {
      throw new Error('Cannot create a texture');
    }
    gl.activeTexture(gl.TEXTURE0 + 5);
    gl.bindTexture(gl.TEXTURE_2D, t);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGB8, width, height, 0, gl.RGB, gl.UNSIGNED_BYTE, data);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 4);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    gl.activeTexture(gl.TEXTURE0);
    return t;
  }

  /** One R8 layer per brush mask, rasterised from the vector strokes at a size that follows the picture's aspect. Cached by the strokes' identity. */
  private maskTexture(look: ResolvedLook, aspect: number): WebGLTexture {
    const gl = this.gl;
    const brushes = look.dev.masks.filter((m) => m.kind === 2);
    if (brushes.length === 0) {
      if (!this.emptyMasks) {
        const t = this.newTexture();
        if (!t) {
          throw new Error('Cannot create a mask texture');
        }
        gl.activeTexture(gl.TEXTURE0 + 4);
        gl.bindTexture(gl.TEXTURE_2D_ARRAY, t);
        // 3D uploads reject the flip / premultiply flags the 2D paths keep on.
        gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
        gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
        if (!gl.isContextLost()) {
          // like the mask of a landscape photo: its long side is a power of two, the other is not
          gl.texImage3D(gl.TEXTURE_2D_ARRAY, 0, gl.R8, 4, 3, 1, 0, gl.RED, gl.UNSIGNED_BYTE, new Uint8Array(12));
        }
        gl.pixelStorei(gl.UNPACK_ALIGNMENT, 4);
        gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
        gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
        gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
        gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
        gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
        this.emptyMasks = t;
      }
      return this.emptyMasks;
    }
    const { width, height } = brushMaskSize(aspect);
    const ids = brushes.map((m) => {
      const identity = m.raster ?? m.strokes;
      let id = this.strokeIds.get(identity);
      if (id === undefined) {
        id = this.nextStrokeId++;
        this.strokeIds.set(identity, id);
      }
      return id;
    });
    const key = `${width}x${height}:${ids.join(',')}`;
    let tex = this.brushTextures.get(key);
    if (!tex) {
      const t = this.newTexture();
      if (!t) {
        throw new Error('Cannot create a mask texture');
      }
      const data = new Uint8Array(width * height * brushes.length);
      brushes.forEach((m, i) => data.set(maskLayer(m, width, height), i * width * height));
      gl.activeTexture(gl.TEXTURE0 + 4);
      gl.bindTexture(gl.TEXTURE_2D_ARRAY, t);
      gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
      gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
      gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
      if (!gl.isContextLost()) {
        gl.texImage3D(gl.TEXTURE_2D_ARRAY, 0, gl.R8, width, height, brushes.length, 0, gl.RED, gl.UNSIGNED_BYTE, data);
      }
      gl.pixelStorei(gl.UNPACK_ALIGNMENT, 4);
      gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
      gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
      gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
      gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
      gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
      this.brushTextures.set(key, t);
      if (this.brushTextures.size > 12) {
        const oldest = this.brushTextures.keys().next().value as string;
        this.dropTexture(this.brushTextures.get(oldest) ?? null);
        this.brushTextures.delete(oldest);
      }
      tex = t;
    }
    return tex;
  }

  private setDevelopUniforms(program: WebGLProgram, look: ResolvedLook, size: { width: number; height: number }): void {
    const gl = this.gl;
    const d = look.dev;
    const f = (name: string, v: number): void => gl.uniform1f(this.loc(program, name), v);
    const i = (name: string, v: number): void => gl.uniform1i(this.loc(program, name), v);
    gl.activeTexture(gl.TEXTURE0 + 3);
    gl.bindTexture(gl.TEXTURE_2D, this.curveTexture(d.curve));
    gl.activeTexture(gl.TEXTURE0 + 4);
    gl.bindTexture(gl.TEXTURE_2D_ARRAY, this.maskTexture(look, size.width / size.height));
    i('uCurveTex', 3);
    i('uMaskTex', 4);
    i('uCurveOn', d.curve ? 1 : 0);
    i('uHslOn', d.hsl.on ? 1 : 0);
    gl.uniform3fv(this.loc(program, 'uHsl[0]'), d.hsl.bands);
    i('uGradeOn', d.grading.on ? 1 : 0);
    gl.uniform3fv(this.loc(program, 'uGradeTint[0]'), d.grading.tint);
    gl.uniform4fv(this.loc(program, 'uGradeLum'), d.grading.lum);
    gl.uniform2f(this.loc(program, 'uGradeZone'), d.grading.blend, d.grading.pivot);
    f('uClarity', d.clarity);
    f('uTexture', d.texture);
    const n = d.masks.length;
    i('uMaskCount', n);
    const A = new Float32Array(32);
    const B = new Float32Array(32);
    const C = new Float32Array(32);
    const G = new Float32Array(32);
    const H = new Float32Array(32);
    d.masks.forEach((m, k) => {
      A.set(m.a, k * 4);
      B.set(m.b, k * 4);
      C.set([m.c[0], m.c[1], m.kind, m.invert ? 1 : 0], k * 4);
      G.set(m.g, k * 4);
      H.set([m.h[0], m.h[1], 0, 0], k * 4);
    });
    gl.uniform4fv(this.loc(program, 'uMaskA[0]'), A);
    gl.uniform4fv(this.loc(program, 'uMaskB[0]'), B);
    gl.uniform4fv(this.loc(program, 'uMaskC[0]'), C);
    gl.uniform4fv(this.loc(program, 'uMaskG[0]'), G);
    gl.uniform4fv(this.loc(program, 'uMaskH[0]'), H);
    i('uMaskOverlay', this.maskOverlayId === null ? 0 : d.masks.findIndex((m) => m.id === this.maskOverlayId) + 1);
    f('uSplit', this.splitAt);
    i('uDither', developIsNeutral(d) ? 0 : 1);
  }

  // ---- textures ----

  private async textureFor(clip: PlanClip, localFrame: number, media: MediaProvider): Promise<ClipTexture> {
    const gl = this.gl;
    if (clip.kind === 'photo') {
      this.frameTextures.add(clip.id);
      const existing = this.clipTextures.get(clip.id);
      if (existing) {
        this.textureLru.touch(clip.id);
        return existing;
      }
      let pending = this.loading.get(clip.id);
      if (!pending) {
        pending = (async () => {
          try {
            const image = await media.loadImage(clip);
            const width = (image as { width: number }).width;
            const height = (image as { height: number }).height;
            const tex = this.createTexture(width, height, image);
            const entry: ClipTexture = { clip, tex, width, height, video: false };
            this.clipTextures.set(clip.id, entry);
            this.textureLru.touch(clip.id, width * height * 4 * 1.34);
            this.enforceTextureBudget(clip.id, media);
            return entry;
          } finally {
            // Also after a failure: the next frame that needs the photo tries again instead of failing for ever.
            this.loading.delete(clip.id);
          }
        })();
        this.loading.set(clip.id, pending);
      }
      return pending;
    }

    const live = media.getVideoSource ? await media.getVideoSource(clip, localFrame) : null;
    this.alive();
    if (live) {
      let existing = this.clipTextures.get(clip.id);
      if (!existing || existing.width !== live.width || existing.height !== live.height) {
        if (existing) {
          this.dropTexture(existing.tex);
        }
        existing = { tex: this.createTexture(live.width, live.height, live.source), width: live.width, height: live.height, video: true };
        this.clipTextures.set(clip.id, existing);
        return existing;
      }
      gl.bindTexture(gl.TEXTURE_2D, existing.tex);
      gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
      gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, gl.RGBA, gl.UNSIGNED_BYTE, live.source);
      gl.generateMipmap(gl.TEXTURE_2D);
      return existing;
    }

    const frame = await media.getVideoFrame(clip, localFrame);
    this.alive();
    let entry = this.clipTextures.get(clip.id);
    if (!entry || entry.width !== frame.width || entry.height !== frame.height) {
      if (entry) {
        this.dropTexture(entry.tex);
      }
      entry = { tex: this.createTexture(frame.width, frame.height, frame.data), width: frame.width, height: frame.height, video: true };
      this.clipTextures.set(clip.id, entry);
      return entry;
    }
    gl.bindTexture(gl.TEXTURE_2D, entry.tex);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, frame.width, frame.height, gl.RGBA, gl.UNSIGNED_BYTE, frame.data);
    gl.generateMipmap(gl.TEXTURE_2D);
    return entry;
  }

  /** Drops the least recently used photo textures while the budget is exceeded (never one the current frame uses, nor the last few). */
  private enforceTextureBudget(justUsed: string, media: MediaProvider): void {
    // The pictures of the 3D scenes being drawn take their share of the budget (they are freed with their scene, not by the LRU).
    let reserved = 0;
    for (const { target } of this.depth3dTargets.values()) {
      reserved += target.width * target.height * 4 * 1.34;
    }
    for (const id of this.textureLru.evict(Math.max(0, this.textureBudgetBytes - reserved), new Set([justUsed, ...this.frameTextures]), 6)) {
      const entry = this.clipTextures.get(id);
      if (entry) {
        this.dropTexture(entry.tex);
        this.clipTextures.delete(id);
        if (entry.clip) {
          media.release(entry.clip);
        }
      }
    }
  }

  private createTexture(width: number, height: number, source: TexImageSource | Uint8Array): WebGLTexture {
    const gl = this.gl;
    const tex = this.newTexture();
    if (!tex) {
      throw new Error('Cannot create a texture');
    }
    gl.bindTexture(gl.TEXTURE_2D, tex);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    if (source instanceof Uint8Array) {
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, width, height, 0, gl.RGBA, gl.UNSIGNED_BYTE, source);
    } else {
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, width, height, 0, gl.RGBA, gl.UNSIGNED_BYTE, source);
    }
    gl.generateMipmap(gl.TEXTURE_2D);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    return tex;
  }

  /** A frame-sized canvas as a new texture, without mip levels (it is only ever drawn at its own size). */
  private canvasTexture(canvas: OffscreenCanvas): WebGLTexture {
    const tex = this.newTexture();
    if (!tex) {
      throw new Error('Cannot create a texture');
    }
    this.uploadCanvas(tex, canvas);
    return tex;
  }

  /** Frees the chapter cards and opening slides this frame did not draw. */
  private releaseText(state: FrameState): void {
    for (const [text, tex] of this.titleTextures) {
      if (state.title?.title.text !== text) {
        this.dropTexture(tex);
        this.titleTextures.delete(text);
      }
    }
    for (const [key, tex] of this.introTextures) {
      if (!this.introsDrawn.has(key)) {
        this.dropTexture(tex);
        this.introTextures.delete(key);
      }
    }
  }

  private titleTexture(text: string): WebGLTexture {
    const cached = this.titleTextures.get(text);
    if (cached) {
      return cached;
    }
    const canvas = new OffscreenCanvas(this.width, this.height);
    const ctx = canvas.getContext('2d');
    if (!ctx) {
      throw new Error('2D canvas not available');
    }
    ctx.clearRect(0, 0, this.width, this.height);
    const layout = textLayout(this.width, this.height);
    const bandTop = this.height * layout.titleBandStart;
    const band = ctx.createLinearGradient(0, bandTop, 0, this.height * Math.min(1, layout.titleBaseline + 0.12));
    band.addColorStop(0, 'rgba(0,0,0,0)');
    band.addColorStop(1, 'rgba(0,0,0,0.55)');
    ctx.fillStyle = band;
    ctx.fillRect(0, bandTop, this.width, this.height - bandTop);
    let size = Math.round(layout.ref * 0.075);
    ctx.font = `600 ${size}px ${FALLBACK_FONTS}`;
    while (ctx.measureText(text).width > this.width * layout.maxTextWidth && size > 12) {
      size -= 2;
      ctx.font = `600 ${size}px ${FALLBACK_FONTS}`;
    }
    ctx.textAlign = 'left';
    ctx.textBaseline = 'alphabetic';
    ctx.shadowColor = 'rgba(0,0,0,0.6)';
    ctx.shadowBlur = size * 0.2;
    ctx.fillStyle = '#ffffff';
    ctx.fillText(text, this.width * 0.08, this.height * layout.titleBaseline);
    const tex = this.canvasTexture(canvas);
    this.titleTextures.set(text, tex);
    return tex;
  }

  /** Place (large, bold) and date (smaller) centred in the title-safe area, white with a soft shadow, on a transparent canvas. */
  private introTexture(placeText: string, date: string, styleId = 'classic'): WebGLTexture {
    const style = INTRO_STYLES[styleId] ?? (INTRO_STYLES.classic as IntroStyle);
    const place = style.uppercase ? placeText.toUpperCase() : placeText;
    const key = `${place}\u0000${date}\u0000${styleId}`;
    this.introsDrawn.add(key);
    const cached = this.introTextures.get(key);
    if (cached) {
      return cached;
    }
    const w = this.width;
    const h = this.height;
    const ref = textLayout(w, h).ref;
    const canvas = new OffscreenCanvas(w, h);
    const ctx = canvas.getContext('2d');
    if (!ctx) {
      throw new Error('2D canvas not available');
    }
    ctx.clearRect(0, 0, w, h);
    const maxWidth = w * 0.78; // inside the 90 % title-safe width with a margin
    const maxLines = 2;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'alphabetic';

    // Place: as large as fits on one line; below a minimum size it wraps on spaces (two lines at most).
    const placeMin = Math.round(ref * 0.06);
    let placeSize = Math.round(ref * 0.12);
    let placeLines: string[] = place ? [place] : [];
    const fits = (lines: string[]): boolean => lines.every((l) => ctx.measureText(l).width <= maxWidth);
    ctx.font = introPlaceFont(style, placeSize);
    while (place && !fits(placeLines) && placeSize > placeMin) {
      placeSize -= 2;
      ctx.font = introPlaceFont(style, placeSize);
    }
    if (place && !fits(placeLines)) {
      placeLines = wrapText(ctx, place, maxWidth, maxLines);
      placeSize = Math.round(ref * 0.085);
      ctx.font = introPlaceFont(style, placeSize);
      while (!fits(placeLines) && placeSize > 12) {
        placeSize -= 2;
        ctx.font = introPlaceFont(style, placeSize);
      }
    }

    let dateSize = Math.round(Math.min(placeSize * 0.4, ref * 0.052));
    dateSize = Math.max(dateSize, Math.round(ref * 0.034));
    ctx.font = introDateFont(style, dateSize);
    while (date && ctx.measureText(date).width > maxWidth && dateSize > 12) {
      dateSize -= 2;
      ctx.font = introDateFont(style, dateSize);
    }

    const lineHeight = placeSize * 1.12;
    const gap = place && date ? placeSize * 0.42 : 0;
    const ruleHeight = place && date ? Math.max(2, Math.round(ref * 0.003)) : 0;
    const ruleGap = ruleHeight ? placeSize * 0.3 : 0;
    const blockHeight =
      (placeLines.length ? lineHeight * placeLines.length : 0) + (date ? gap + ruleHeight + ruleGap + dateSize : 0);
    // Optical centre: a little above the geometric centre.
    let y = h * 0.48 - blockHeight / 2;
    const cx = w / 2;

    ctx.fillStyle = '#ffffff';
    ctx.shadowColor = 'rgba(0,0,0,0.55)';
    ctx.shadowBlur = placeSize * 0.18;
    ctx.shadowOffsetY = placeSize * 0.04;
    ctx.font = introPlaceFont(style, placeSize);
    for (const line of placeLines) {
      y += lineHeight;
      ctx.fillText(line, cx, y - (lineHeight - placeSize) * 0.4);
    }
    if (date) {
      y += gap - (placeLines.length ? (lineHeight - placeSize) * 0.4 : 0);
      if (ruleHeight) {
        const ruleWidth = Math.round(w * 0.045);
        ctx.shadowBlur = 0;
        ctx.shadowOffsetY = 0;
        ctx.fillStyle = 'rgba(255,255,255,0.75)';
        ctx.fillRect(cx - ruleWidth / 2, y, ruleWidth, ruleHeight);
        y += ruleHeight + ruleGap;
        ctx.fillStyle = '#ffffff';
      }
      ctx.shadowColor = 'rgba(0,0,0,0.5)';
      ctx.shadowBlur = dateSize * 0.3;
      ctx.shadowOffsetY = dateSize * 0.05;
      ctx.font = introDateFont(style, dateSize);
      ctx.fillText(date, cx, y + dateSize * 0.9);
    }
    const tex = this.canvasTexture(canvas);
    this.introTextures.set(key, tex);
    return tex;
  }

  /** What the shader with two textures gets while the sharp part is on its way: made like it (see `emptyBlur`). */
  private noDetail(): WebGLTexture {
    if (!this.emptyDetail) {
      // on its own unit: what the scene has connected to the others stays
      this.gl.activeTexture(this.gl.TEXTURE0 + DETAIL_UNIT);
      const { tex } = new DetailTexture(this.gl, 3, 3);
      this.ownTextures.add(tex);
      this.emptyDetail = tex;
    }
    return this.emptyDetail;
  }

  /** Everything a scene loads besides its own picture: kept while the scene is, and freed with it. */
  private ownedClips(clip: PlanClip): PlanClip[] {
    const pair = this.pairClips(clip);
    return [...this.collageClips(clip), ...this.motionClips(clip), ...pair, ...depth3dClips(clip), ...[clip, ...pair].flatMap(detailClips)];
  }

  private prefetchAhead(state: FrameState, media: MediaProvider): void {
    const fps = this.plan.fps.num / this.plan.fps.den;
    const horizon = state.frame + Math.round(fps * 2);
    if (!media.prefetch) {
      return;
    }
    // Live preview: the shader of the next transition is compiled on the driver's side while the scene plays, so the cut does not stutter.
    for (const tr of this.plan.transitions) {
      if (tr.startFrame > state.frame && tr.startFrame <= horizon && !this.transitionPrograms.has(tr.name) && !this.transitionFailures.has(tr.name)) {
        try {
          this.programs.start(VERTEX_SHADER, buildFragmentShader(getTransition(tr.name)));
        } catch {
          // an unknown transition is reported (and drawn as a fade) when it plays
        }
      }
    }
    const upcoming = this.plan.clips.filter((c) => c.startFrame > state.frame && c.startFrame <= horizon);
    media.prefetch(upcoming.flatMap((c) => [c, ...this.motionClips(c), ...this.pairClips(c), ...depth3dClips(c), ...[c, ...this.pairClips(c)].flatMap((p) => detailClips({ ...p, detail: p.detail ? { ...p.detail, next: null } : null }))]));
  }

  /** Live preview: frees the textures of every clip whose id is not in `keep` (after a seek, clips far from the playhead). */
  retainOnly(keep: Set<string>, media: MediaProvider): void {
    const gl = this.gl;
    if (media.retainOnly) {
      // What the media keeps (also prefetched clips never drawn): the kept clips, their collage cells and the overlays near the playhead.
      const kept = new Set(keep);
      for (const clip of this.plan.clips) {
        if (keep.has(clip.id)) {
          for (const owned of this.ownedClips(clip)) {
            kept.add(owned.id);
          }
        }
      }
      for (const po of this.plan.overlays ?? []) {
        kept.add(this.pseudoOverlayClip(po).id);
      }
      media.retainOnly(kept);
    }
    for (const clip of this.plan.clips) {
      for (const owned of this.ownedClips(clip)) {
        const cell = this.clipTextures.get(owned.id);
        if (cell && !keep.has(clip.id)) {
          this.dropTexture(cell.tex);
          this.clipTextures.delete(owned.id);
          this.textureLru.remove(owned.id);
          media.release(owned);
        }
      }
      if (!keep.has(clip.id)) {
        this.freeDepth3d(clip.id);
      }
      const entry = this.clipTextures.get(clip.id);
      if (entry && !keep.has(clip.id)) {
        this.dropTexture(entry.tex);
        this.clipTextures.delete(clip.id);
        this.textureLru.remove(clip.id);
        media.release(clip);
      }
      const mapTex = this.mapTextures.get(clip.id);
      if (mapTex && !keep.has(clip.id)) {
        this.dropTexture(mapTex);
        this.mapTextures.delete(clip.id);
      }
    }
  }

  /** Free textures of clips (and overlays) that are over. */
  private release(state: FrameState, media: MediaProvider): void {
    const gl = this.gl;
    for (const clip of this.plan.clips) {
      if (clip.startFrame + clip.frames < state.frame - 2) {
        this.freeDepth3d(clip.id);
        const mapTex = this.mapTextures.get(clip.id);
        if (mapTex) {
          this.dropTexture(mapTex);
          this.mapTextures.delete(clip.id);
        }
        for (const owned of [clip, ...this.ownedClips(clip)]) {
          const entry = this.clipTextures.get(owned.id);
          if (entry) {
            this.dropTexture(entry.tex);
            this.clipTextures.delete(owned.id);
            this.textureLru.remove(owned.id);
            media.release(owned);
          }
        }
      }
    }
    for (const po of this.plan.overlays ?? []) {
      if (po.startFrame + po.frames < state.frame - 2 || po.startFrame > state.frame + 2 * Math.round(this.plan.fps.num / this.plan.fps.den)) {
        const pseudo = this.pseudoOverlayClip(po);
        const entry = this.clipTextures.get(pseudo.id);
        if (entry) {
          this.dropTexture(entry.tex);
          this.clipTextures.delete(pseudo.id);
          this.textureLru.remove(pseudo.id);
          media.release(pseudo);
        }
      }
    }
  }

  // ---- GL helpers ----

  /**
   * Frees what this renderer holds on the graphics card and leaves the context (and its compiled shaders) for the next one. A frame that was still
   * waiting for its media stops with `RendererDisposedError` instead of drawing over the next renderer's work.
   */
  dispose(): void {
    if (this.disposed) {
      return;
    }
    this.disposed = true;
    const gl = this.gl;
    for (const tex of this.ownTextures) {
      gl.deleteTexture(tex);
    }
    for (const fbo of this.ownFramebuffers) {
      gl.deleteFramebuffer(fbo);
    }
    gl.deleteVertexArray(this.vao);
    this.ownTextures.clear();
    this.ownFramebuffers.clear();
    this.clipTextures.clear();
  }

  private alive(): void {
    if (this.disposed) {
      throw new RendererDisposedError();
    }
  }

  private newTexture(): WebGLTexture | null {
    this.alive();
    const tex = this.gl.createTexture();
    if (tex) {
      this.ownTextures.add(tex);
    }
    return tex;
  }

  private dropTexture(tex: WebGLTexture | null): void {
    if (tex) {
      this.ownTextures.delete(tex);
      this.gl.deleteTexture(tex);
    }
  }

  private newFramebuffer(): WebGLFramebuffer | null {
    this.alive();
    const fbo = this.gl.createFramebuffer();
    if (fbo) {
      this.ownFramebuffers.add(fbo);
    }
    return fbo;
  }

  private dropFramebuffer(fbo: WebGLFramebuffer | null): void {
    if (fbo) {
      this.ownFramebuffers.delete(fbo);
      this.gl.deleteFramebuffer(fbo);
    }
  }

  private target(width: number, height: number, half = false): Target {
    const gl = this.gl;
    const tex = this.newTexture();
    const fbo = this.newFramebuffer();
    if (!tex || !fbo) {
      throw new Error('Cannot create a render target');
    }
    gl.bindTexture(gl.TEXTURE_2D, tex);
    if (half) {
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA16F, width, height, 0, gl.RGBA, gl.HALF_FLOAT, null);
    } else {
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, width, height, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    }
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    gl.bindFramebuffer(gl.FRAMEBUFFER, fbo);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, tex, 0);
    // asking stops the page until the graphics card has caught up with everything it was given: once per format and context
    const checked = programsOf(gl).targetFormats;
    if (!checked.has(half)) {
      if (gl.checkFramebufferStatus(gl.FRAMEBUFFER) !== gl.FRAMEBUFFER_COMPLETE) {
        throw new Error('Incomplete framebuffer');
      }
      checked.add(half);
    }
    return { fbo, tex, width, height };
  }

  private freeTarget(target: Target | null): void {
    if (target) {
      this.dropTexture(target.tex);
      this.dropFramebuffer(target.fbo);
    }
  }

  private bindTarget(target: Target): void {
    this.alive();
    const gl = this.gl;
    gl.bindFramebuffer(gl.FRAMEBUFFER, target.fbo);
    gl.viewport(0, 0, target.width, target.height);
  }

  private bindTexture(unit: number, tex: WebGLTexture): void {
    const gl = this.gl;
    gl.activeTexture(gl.TEXTURE0 + unit);
    gl.bindTexture(gl.TEXTURE_2D, tex);
  }

  private loc(program: WebGLProgram, name: string): WebGLUniformLocation | null {
    let map = this.programs.uniforms.get(program);
    if (!map) {
      map = new Map();
      this.programs.uniforms.set(program, map);
    }
    if (!map.has(name)) {
      map.set(name, this.gl.getUniformLocation(program, name));
    }
    return map.get(name) ?? null;
  }

  /** The layer shader; an imported image effect gets a variant of it with the user's code inside (compiled once). */
  private layerProgramFor(look: ResolvedLook, detail: boolean, view = false): WebGLProgram {
    const vs = view ? VIEW_VERTEX_SHADER : VERTEX_SHADER;
    // The variant that reads two textures is only compiled for a film that has a scene with a sharp part.
    const plain = (): WebGLProgram => (view ? this.program(vs, LAYER_DETAIL_FS, 'part of a photo') : detail ? (this.detailProgram ??= this.program(VERTEX_SHADER, LAYER_DETAIL_FS, 'layer with detail')) : this.layerProgram);
    if (!look.fxCustom) {
      return plain();
    }
    const key = look.fxCustom + (detail ? DETAIL_SUFFIX : '') + (view ? '#view' : '');
    let program = this.customLayerPrograms.get(key);
    if (!program) {
      const custom = customEffectFor(look.fxCustom);
      if (!custom) {
        return plain();
      }
      try {
        program = this.program(vs, layerFs(custom, detail), `effect ${look.fxCustom}`);
      } catch (e) {
        console.warn(`The effect ${look.fxCustom} does not compile and is ignored:`, e);
        program = plain();
      }
      this.customLayerPrograms.set(key, program);
    }
    return program;
  }

  /** What the live preview gave for a photo; only for a part of the frame: the whole frame never has more pixels than the reduced photo. */
  private liveDetail(clip: PlanClip): LiveDetail | undefined {
    return this.view ? this.photoDetails.get(clip.id) : undefined;
  }

  /** The sharp part of a scene's photo, or null when it has none (or it cannot be read: the scene is then drawn from the reduced photo alone). */
  private async detailTexture(clip: PlanClip, localFrame: number, media: MediaProvider): Promise<{ texture: ClipTexture; region: Rect } | null> {
    const live = this.liveDetail(clip);
    if (live) {
      return live.part ? { texture: { tex: live.part.tex, width: live.part.width, height: live.part.height, video: false }, region: live.part.region } : null;
    }
    if (!clip.detail || clip.kind !== 'photo' || clip.planet || clip.depth3d) {
      return null;
    }
    const parts = detailParts(clip);
    const index = detailIndexAt(clip, localFrame);
    // the part that follows is read while this one is shown, and the ones before are not needed any more
    parts.forEach((part, i) => {
      const from = part.fromFrame ?? 0;
      if (part.asset && from > localFrame && from - localFrame <= (2 * this.plan.fps.num) / this.plan.fps.den) {
        media.prefetch?.([detailClip(clip, i)]);
      }
      const past = i < index ? this.clipTextures.get(detailClip(clip, i).id) : undefined;
      if (past) {
        const gone = detailClip(clip, i);
        this.dropTexture(past.tex);
        this.clipTextures.delete(gone.id);
        this.textureLru.remove(gone.id);
        media.release(gone);
      }
    });
    if (index < 0) {
      return null;
    }
    const pseudo = detailClip(clip, index);
    try {
      return { texture: await this.textureFor(pseudo, localFrame, media), region: (parts[index] as PhotoDetail).region };
    } catch (e) {
      this.alive();
      this.warnOnce(pseudo.id, e);
      return null;
    }
  }

  private transitionProgram(name: string): WebGLProgram {
    let program = this.transitionPrograms.get(name);
    if (!program) {
      // A failure is remembered: compiling a broken shader again on every frame would only fail again, slowly.
      const failed = this.transitionFailures.get(name);
      if (failed) {
        throw failed;
      }
      try {
        program = this.program(VERTEX_SHADER, buildFragmentShader(getTransition(name)), `transition ${name}`);
      } catch (e) {
        const error = e instanceof Error ? e : new Error(String(e));
        this.transitionFailures.set(name, error);
        throw error;
      }
      this.transitionPrograms.set(name, program);
    }
    return program;
  }

  private program(vs: string, fs: string, label: string): WebGLProgram {
    return this.programs.get(vs, fs, label);
  }
}

/** Greedy word wrap into at most `maxLines` lines (the last line takes the rest). */
function wrapText(ctx: OffscreenCanvasRenderingContext2D, text: string, maxWidth: number, maxLines: number): string[] {
  const words = text.split(/\s+/);
  const lines: string[] = [];
  let line = '';
  for (const word of words) {
    const candidate = line ? `${line} ${word}` : word;
    if (line && ctx.measureText(candidate).width > maxWidth && lines.length < maxLines - 1) {
      lines.push(line);
      line = word;
    } else {
      line = candidate;
    }
  }
  lines.push(line);
  return lines;
}
