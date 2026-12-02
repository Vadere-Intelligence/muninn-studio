// Overlay layer (lot 6b): pictures, videos and stickers on top of the film, and collage scenes. Everything here is a plain function of the plan and the
// time, so the live preview and the export draw exactly the same thing. The GPU side (shader and passes) is in overlayGl.ts.

import { ease, type Easing, type OverlayItem, type PlanCollage, type PlanOverlay } from './plan.js';
import { safeRect } from './text.js';
import { pathAt } from './track.js';
import COLLAGE from './collage-templates.json';
import STICKERS from './stickers.json';

export interface Slot {
  x: number;
  y: number;
  w: number;
  h: number;
  rot?: number;
  polaroid?: boolean;
  cut?: [number, number];
}

export interface CollageTemplate {
  id: string;
  name: string;
  group: string;
  count: number;
  polaroid?: boolean;
  landscape: Slot[];
  portrait: Slot[];
}

export const COLLAGE_TEMPLATES = (COLLAGE as unknown as { templates: CollageTemplate[] }).templates;

export function collageTemplate(id: string): CollageTemplate {
  return COLLAGE_TEMPLATES.find((t) => t.id === id) ?? (COLLAGE_TEMPLATES[0] as CollageTemplate);
}

export interface StickerEntry {
  id: string;
  name: string;
  group: string;
  svg: string;
}

export const STICKER_CATALOG = (STICKERS as unknown as { stickers: StickerEntry[] }).stickers;
export const STICKER_GROUPS = [...new Set(STICKER_CATALOG.map((s) => s.group))];

export const SHAPES = ['none', 'circle', 'rounded', 'heart', 'star', 'soft'] as const;
const BLENDS = ['normal', 'multiply', 'screen', 'overlay'] as const;

/** Everything the shader needs to draw one overlay or one collage cell. Lengths are pixels of the output frame, y grows downwards. */
export interface OverlayDraw {
  cx: number;
  cy: number;
  w: number;
  h: number;
  /** Radians, clockwise. */
  rot: number;
  alpha: number;
  /** Width / height of the texture. */
  srcAspect: number;
  /** 0 cover, 1 contain. */
  fit: 0 | 1;
  focus: [number, number];
  zoom: number;
  /** Window in the box (x, y, w, h in 0..1) the picture is looked through: the slow zoom of a collage cell. */
  win: [number, number, number, number];
  radius: number;
  shape: number;
  feather: number;
  /** dirX, dirY, from, to; null = no gradient mask. */
  gradient: [number, number, number, number] | null;
  border: number;
  borderColor: [number, number, number];
  shadow: number;
  shadowOffset: [number, number];
  shadowBlur: number;
  /** Bottom edge of a polaroid frame, as a multiple of the border. */
  polaroid: number;
  /** 0 none, 1 chroma, 2 luma. */
  keyMode: number;
  keyColor: [number, number, number];
  keyTolerance: number;
  keySoftness: number;
  keySpill: number;
  keyInvert: boolean;
  blend: number;
  /** Half plane kept: dirX, dirY, offset in pixels (collage diagonal). */
  cut: [number, number, number] | null;
  /** 0 = a picture, 1 = blurs what is under it, 2 = pixelates it. */
  blurMode: number;
  /** Blur radius, or the side of a mosaic cell, in pixels of the frame. */
  blurPx: number;
}

export function refHeight(width: number, height: number): number {
  return Math.min(height, width * 0.75);
}

export function parseColor(hex: string | null | undefined, fallback: [number, number, number] = [1, 1, 1]): [number, number, number] {
  const m = /^#?([0-9a-f]{6})$/i.exec((hex ?? '').trim());
  if (!m) {
    return fallback;
  }
  const n = parseInt(m[1] as string, 16);
  return [((n >> 16) & 255) / 255, ((n >> 8) & 255) / 255, (n & 255) / 255];
}

const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));
const lerp = (a: number, b: number, t: number): number => a + (b - a) * t;

/** Width / height of the box of an overlay: its own `aspect`, or the picture's. */
export function boxAspect(item: OverlayItem, srcWidth: number, srcHeight: number): number {
  if (item.aspect > 0) {
    return item.aspect;
  }
  if (srcWidth > 0 && srcHeight > 0) {
    return srcWidth / srcHeight;
  }
  return 1;
}

export interface Pose {
  cx: number;
  cy: number;
  w: number;
  h: number;
  /** Radians. */
  rot: number;
  alpha: number;
}

interface Anim {
  scale: number;
  alpha: number;
  dx: number;
  dy: number;
  rot: number;
}

const SLIDE = 0.14;

function enter(kind: string, e: number, W: number, H: number): Anim {
  const a: Anim = { scale: 1, alpha: 1, dx: 0, dy: 0, rot: 0 };
  switch (kind) {
    case 'fade':
      a.alpha = ease('ease-out', e);
      break;
    case 'pop':
      a.scale = lerp(0.35, 1, ease('ease-out-back', e));
      a.alpha = Math.min(1, e * 3);
      break;
    case 'zoom':
      a.scale = lerp(0.6, 1, ease('ease-out-cubic', e));
      a.alpha = ease('ease-out', e);
      break;
    case 'spin':
      a.scale = lerp(0.3, 1, ease('ease-out-cubic', e));
      a.rot = -(1 - ease('ease-out-cubic', e)) * Math.PI;
      a.alpha = Math.min(1, e * 3);
      break;
    case 'slide-right':
      a.dx = -(1 - ease('ease-out-cubic', e)) * W * SLIDE;
      a.alpha = ease('ease-out', e);
      break;
    case 'slide-left':
      a.dx = (1 - ease('ease-out-cubic', e)) * W * SLIDE;
      a.alpha = ease('ease-out', e);
      break;
    case 'slide-up':
      a.dy = (1 - ease('ease-out-cubic', e)) * H * SLIDE;
      a.alpha = ease('ease-out', e);
      break;
    case 'slide-down':
      a.dy = -(1 - ease('ease-out-cubic', e)) * H * SLIDE;
      a.alpha = ease('ease-out', e);
      break;
    default:
      break;
  }
  return a;
}

function leave(kind: string, e: number, W: number, H: number): Anim {
  const a: Anim = { scale: 1, alpha: 1, dx: 0, dy: 0, rot: 0 };
  const k = 1 - ease('ease-in', e);
  switch (kind) {
    case 'fade':
      a.alpha = ease('ease-out', e);
      break;
    case 'pop':
      a.scale = lerp(0.35, 1, ease('ease-out', e));
      a.alpha = Math.min(1, e * 3);
      break;
    case 'zoom':
      a.scale = lerp(0.6, 1, ease('ease-out', e));
      a.alpha = ease('ease-out', e);
      break;
    case 'slide-right':
      a.dx = k * W * SLIDE;
      a.alpha = ease('ease-out', e);
      break;
    case 'slide-left':
      a.dx = -k * W * SLIDE;
      a.alpha = ease('ease-out', e);
      break;
    case 'slide-up':
      a.dy = -k * H * SLIDE;
      a.alpha = ease('ease-out', e);
      break;
    case 'slide-down':
      a.dy = k * H * SLIDE;
      a.alpha = ease('ease-out', e);
      break;
    default:
      break;
  }
  return a;
}

/** Where an overlay is, how big and how visible, `t` seconds after it appeared (entrance, movement, idle motion and exit included). */
export function overlayPose(item: OverlayItem, srcWidth: number, srcHeight: number, t: number, duration: number, W: number, H: number): Pose {
  const motion = item.motion;
  const p = duration > 0 ? ease((motion?.easing ?? 'ease-in-out') as Easing, clamp(t / duration, 0, 1)) : 0;
  let x = item.x;
  let y = item.y;
  let width = item.width;
  let rot = item.rotation;
  let opacity = item.opacity;
  if (motion) {
    x = lerp(x, motion.x ?? x, p);
    y = lerp(y, motion.y ?? y, p);
    width = lerp(width, motion.width ?? width, p);
    rot = lerp(rot, motion.rotation ?? rot, p);
    opacity = lerp(opacity, motion.opacity ?? opacity, p);
  }
  // Following an object of the scene below: the path (already smoothed and offset) says where the centre is.
  const followed = pathAt(item.path, t);
  if (followed) {
    x = followed.x;
    y = followed.y;
  }
  const aspect = boxAspect(item, srcWidth, srcHeight);
  let w = width * W;
  let h = w / aspect;
  let cx = x * W;
  let cy = y * H;
  let r = (rot * Math.PI) / 180;

  // Pictures in picture and logos never cross the safe area (titles live there too, and in 9:16 so do the phone's own controls).
  if (item.role === 'pip' || item.role === 'logo') {
    const safe = safeRect(W, H);
    const hx = (Math.abs(w * Math.cos(r)) + Math.abs(h * Math.sin(r))) / 2;
    const hy = (Math.abs(w * Math.sin(r)) + Math.abs(h * Math.cos(r))) / 2;
    cx = hx * 2 >= safe.w ? safe.x + safe.w / 2 : clamp(cx, safe.x + hx, safe.x + safe.w - hx);
    cy = hy * 2 >= safe.h ? safe.y + safe.h / 2 : clamp(cy, safe.y + hy, safe.y + safe.h - hy);
  }

  let alpha = opacity;
  let scale = 1;
  let dx = 0;
  let dy = 0;
  const an = item.animation;
  if (an.in !== 'none' && an.inSeconds > 0 && t < an.inSeconds) {
    const a = enter(an.in, clamp(t / an.inSeconds, 0, 1), W, H);
    scale *= a.scale;
    alpha *= a.alpha;
    dx += a.dx;
    dy += a.dy;
    r += a.rot;
  }
  const left = duration - t;
  if (an.out !== 'none' && an.outSeconds > 0 && left < an.outSeconds) {
    const a = leave(an.out, clamp(left / an.outSeconds, 0, 1), W, H);
    scale *= a.scale;
    alpha *= a.alpha;
    dx += a.dx;
    dy += a.dy;
  }
  switch (an.emphasis) {
    case 'bounce':
      dy -= Math.abs(Math.sin(t * Math.PI * 1.4)) * 0.045 * H;
      break;
    case 'float':
      dy += Math.sin((t * Math.PI * 2) / 3) * 0.014 * H;
      dx += Math.cos((t * Math.PI * 2) / 4.3) * 0.006 * W;
      r += Math.sin((t * Math.PI * 2) / 5) * 0.035;
      break;
    case 'spin':
      r += (t / 4) * Math.PI * 2;
      break;
    case 'pulse':
      scale *= 1 + 0.06 * Math.sin((t * Math.PI * 2) / 1.2);
      break;
    case 'sway':
      r += Math.sin((t * Math.PI * 2) / 2.4) * 0.1;
      break;
    default:
      break;
  }
  w *= scale;
  h *= scale;
  return { cx: cx + dx, cy: cy + dy, w, h, rot: r, alpha: clamp(alpha, 0, 1) };
}

/**
 * The box of an overlay in frame pixels as the editor draws its handles: the pose the renderer uses, without the entrance, exit and idle motion.
 * With `end` it is where a movement ends instead of where it starts.
 */
export function overlayBox(item: OverlayItem, srcWidth: number, srcHeight: number, W: number, H: number, end = false): { cx: number; cy: number; w: number; h: number; rot: number } {
  const calm = { ...item, animation: { in: 'none', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none' } };
  const p = overlayPose(calm, srcWidth, srcHeight, end ? 1 : 0, 1, W, H);
  return { cx: p.cx, cy: p.cy, w: p.w, h: p.h, rot: p.rot };
}

/** The draw call of an overlay at a moment of its life. */
export function overlayDraw(po: PlanOverlay, srcWidth: number, srcHeight: number, t: number, duration: number, W: number, H: number): OverlayDraw {
  const item = po.item;
  const pose = overlayPose(item, srcWidth, srcHeight, t, duration, W, H);
  const ref = refHeight(W, H);
  const min = Math.min(pose.w, pose.h);
  const shape = Math.max(0, SHAPES.indexOf(item.mask.shape as (typeof SHAPES)[number]));
  const key = item.key;
  const g = item.mask.gradient;
  const gr = g ? (g.angle * Math.PI) / 180 : 0;
  const keyMode = key.mode === 'chroma' ? 1 : key.mode === 'luma' ? 2 : 0;
  const blurMode = item.kind === 'blur' ? (item.source === 'blur:mosaic' ? 2 : 1) : 0;
  const strength = clamp(item.strength ?? 0.6, 0.05, 1);
  return {
    cx: pose.cx,
    cy: pose.cy,
    w: pose.w,
    h: pose.h,
    rot: pose.rot,
    alpha: pose.alpha,
    srcAspect: srcWidth > 0 && srcHeight > 0 ? srcWidth / srcHeight : 1,
    fit: item.fit === 'contain' ? 1 : 0,
    focus: [item.focusX, item.focusY],
    zoom: Math.max(1, item.zoom),
    win: [0, 0, 1, 1],
    radius: shape === 2 ? Math.max(item.radius, 0.22) * min : item.radius * min,
    shape,
    feather: Math.max(item.mask.feather, shape === 5 ? 0.35 : 0) * 0.25 * min,
    gradient: g ? [Math.cos(gr), Math.sin(gr), g.from, g.to] : null,
    border: blurMode > 0 ? 0 : item.border * ref,
    borderColor: parseColor(item.borderColor),
    shadow: blurMode > 0 ? 0 : item.shadow,
    shadowOffset: [0, 0.012 * ref * (0.5 + item.shadow)],
    shadowBlur: 0.02 * ref * (0.5 + item.shadow),
    polaroid: 0,
    keyMode,
    keyColor: parseColor(key.color, [0, 1, 0]),
    keyTolerance: key.tolerance,
    keySoftness: key.softness,
    keySpill: key.spill,
    keyInvert: key.invert,
    blend: Math.max(0, BLENDS.indexOf(item.blend)),
    cut: null,
    blurMode,
    blurPx: blurMode === 2 ? blurCell(strength, ref) : blurRadius(strength, ref),
  };
}

/** Blur radius in pixels: 0.8 % to 5 % of the reference height. */
export function blurRadius(strength: number, ref: number): number {
  return ref * (0.008 + 0.042 * strength);
}

/** Side of a mosaic cell in pixels: 1.2 % to 6 % of the reference height. */
export function blurCell(strength: number, ref: number): number {
  return Math.max(3, ref * (0.012 + 0.048 * strength));
}

/** Bounding box (frame pixels) a draw can touch, shadow included, clamped to the frame. */
export function drawBounds(d: OverlayDraw, W: number, H: number): { x: number; y: number; w: number; h: number } {
  const margin = d.blurMode > 0 ? d.blurPx * 1.2 + 2 : d.shadow > 0 ? d.shadowBlur * 2.5 + Math.abs(d.shadowOffset[1]) + 2 : 2;
  const r = Math.hypot(d.w, d.h) / 2 + margin;
  const x0 = d.cut ? 0 : clamp(Math.floor(d.cx - r), 0, W);
  const y0 = d.cut ? 0 : clamp(Math.floor(d.cy - r), 0, H);
  const x1 = d.cut ? W : clamp(Math.ceil(d.cx + r), 0, W);
  const y1 = d.cut ? H : clamp(Math.ceil(d.cy + r), 0, H);
  return { x: x0, y: y0, w: Math.max(0, x1 - x0), h: Math.max(0, y1 - y0) };
}

/** The spots of a collage in frame pixels (gap applied), in portrait or landscape. */
export function collageSlots(templateId: string, count: number, W: number, H: number, gap: number): (Slot & { px: { x: number; y: number; w: number; h: number } })[] {
  const t = collageTemplate(templateId);
  const slots = W >= H ? t.landscape : t.portrait;
  const half = (gap * refHeight(W, H)) / 2;
  const out: (Slot & { px: { x: number; y: number; w: number; h: number } })[] = [];
  for (let i = 0; i < count; i++) {
    const s = slots[i % slots.length] as Slot;
    const loose = s.polaroid === true || s.cut !== undefined;
    const x = s.x * W + (loose ? 0 : half);
    const y = s.y * H + (loose ? 0 : half);
    const w = s.w * W - (loose ? 0 : half * 2);
    const h = s.h * H - (loose ? 0 : half * 2);
    out.push({ ...s, px: { x, y, w, h } });
  }
  return out;
}

/** The draw calls of every photo of a collage at a local frame, in drawing order. Photos that have not come in yet are left out. */
export function collageDraws(collage: PlanCollage, localFrame: number, frames: number, fps: number, W: number, H: number): { index: number; draw: OverlayDraw }[] {
  const spec = collage.spec;
  const count = collage.cells.length;
  const t = localFrame / fps;
  const ref = refHeight(W, H);
  const slots = collageSlots(spec.template, count, W, H, spec.gap);
  const t01 = frames <= 1 ? 1 : clamp(localFrame / (frames - 1), 0, 1);
  const out: { index: number; draw: OverlayDraw }[] = [];
  slots.forEach((slot, i) => {
    const cell = collage.cells[i];
    const spec_i = spec.cells[i];
    if (!cell || !spec_i) {
      return;
    }
    const e = clamp((t - i * spec.stagger) / 0.55, 0, 1);
    if (e <= 0 && spec.entrance !== 'none') {
      return;
    }
    let scale = 1;
    let alpha = 1;
    let dx = 0;
    let dy = 0;
    if (spec.entrance === 'pop') {
      scale = lerp(0.6, 1, ease('ease-out-back', e));
      alpha = Math.min(1, e * 2.5);
    } else if (spec.entrance === 'fade') {
      alpha = ease('ease-out', e);
    } else if (spec.entrance === 'slide') {
      const vx = slot.px.x + slot.px.w / 2 - W / 2;
      const vy = slot.px.y + slot.px.h / 2 - H / 2;
      const len = Math.hypot(vx, vy) || 1;
      const k = (1 - ease('ease-out-cubic', e)) * 0.35 * Math.max(W, H);
      dx = (vx / len) * k;
      dy = (vy / len) * k;
      alpha = Math.min(1, e * 3);
    }
    const z = 1 + 0.12 * spec.motion * ease('ease-in-out', t01);
    const ww = 1 / z;
    const pan = (i % 2 === 0 ? 1 : -1) * 0.03 * spec.motion * t01;
    const win: [number, number, number, number] = [clamp((1 - ww) / 2 + pan, 0, 1 - ww), clamp((1 - ww) / 2 + (i % 3 === 0 ? -pan : 0), 0, 1 - ww), ww, ww];
    const polaroid = slot.polaroid === true;
    const w = slot.px.w * scale;
    const h = slot.px.h * scale;
    const min = Math.min(w, h);
    const draw: OverlayDraw = {
      cx: slot.px.x + slot.px.w / 2 + dx,
      cy: slot.px.y + slot.px.h / 2 + dy,
      w,
      h,
      rot: ((slot.rot ?? 0) * Math.PI) / 180,
      alpha,
      srcAspect: cell.assetWidth > 0 && cell.assetHeight > 0 ? cell.assetWidth / cell.assetHeight : 1,
      fit: 0,
      focus: [spec_i.focusX, spec_i.focusY],
      zoom: 1,
      win,
      radius: polaroid ? 0.01 * min : spec.radius * min,
      shape: 0,
      feather: 0,
      gradient: null,
      border: polaroid ? 0.014 * ref : 0,
      borderColor: [0.98, 0.98, 0.96],
      shadow: polaroid ? 0.8 : 0,
      shadowOffset: [0, 0.012 * ref],
      shadowBlur: 0.022 * ref,
      polaroid: polaroid ? 3.2 : 0,
      keyMode: 0,
      keyColor: [0, 1, 0],
      keyTolerance: 0,
      keySoftness: 0,
      keySpill: 0,
      keyInvert: false,
      blend: 0,
      cut: slot.cut ? [slot.cut[0], slot.cut[1], -((spec.gap * ref) / 2)] : null,
      blurMode: 0,
      blurPx: 0,
    };
    out.push({ index: i, draw });
  });
  return out;
}

/** GLSL of one overlay draw: shape, mask, border, shadow, colour key and blend mode, reading the frame so far from `uDst`. */
export const OVERLAY_FS = `#version 300 es
precision highp float;
uniform sampler2D uDst;
uniform sampler2D uSrc;
uniform vec2 uFrame;
uniform vec2 uCenter;
uniform vec2 uSize;
uniform float uRot;
uniform float uAlpha;
uniform float uSrcAspect;
uniform int uFit;
uniform vec2 uFocus;
uniform float uZoom;
uniform vec4 uWin;
uniform float uRadius;
uniform int uShape;
uniform float uFeather;
uniform vec4 uGradient;
uniform int uGradientOn;
uniform float uBorder;
uniform vec3 uBorderColor;
uniform float uShadow;
uniform vec2 uShadowOffset;
uniform float uShadowBlur;
uniform float uPolaroid;
uniform int uKeyMode;
uniform vec3 uKeyColor;
uniform float uKeyTol;
uniform float uKeySoft;
uniform float uKeySpill;
uniform int uKeyInvert;
uniform int uBlend;
uniform int uCutOn;
uniform vec3 uCut;
uniform int uBlurMode;
uniform float uBlurPx;
in vec2 _uv;
out vec4 o;

float dot2(vec2 v) { return dot(v, v); }

float sdBox(vec2 p, vec2 b, float r) {
  r = min(r, min(b.x, b.y));
  vec2 q = abs(p) - b + r;
  return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
}

float sdHeart(vec2 p) {
  p.x = abs(p.x);
  if (p.y + p.x > 1.0) {
    return sqrt(dot2(p - vec2(0.25, 0.75))) - sqrt(2.0) / 4.0;
  }
  return sqrt(min(dot2(p - vec2(0.0, 1.0)), dot2(p - 0.5 * max(p.x + p.y, 0.0)))) * sign(p.x - p.y);
}

float sdStar(vec2 p, float r, float n, float m) {
  float an = 3.141593 / n;
  float en = 3.141593 / m;
  vec2 acs = vec2(cos(an), sin(an));
  vec2 ecs = vec2(cos(en), sin(en));
  float bn = mod(atan(p.x, p.y), 2.0 * an) - an;
  p = length(p) * vec2(cos(bn), abs(sin(bn)));
  p -= r * acs;
  p += ecs * clamp(-dot(p, ecs), 0.0, r * acs.y / ecs.y);
  return length(p) * sign(p.x);
}

// Signed distance (pixels, negative inside) to the shape of the overlay, in the box's own coordinates (y down).
float shapeSd(vec2 q) {
  vec2 hf = uSize * 0.5;
  float m = min(hf.x, hf.y);
  if (uShape == 1) {
    return (length(q / hf) - 1.0) * m;
  }
  if (uShape == 3) {
    vec2 p = vec2(q.x / hf.x * 0.62, (-q.y / hf.y) * 0.552 + 0.552);
    return sdHeart(p) * min(hf.x / 0.62, hf.y / 0.552);
  }
  if (uShape == 4) {
    return sdStar(vec2(q.x, -q.y), 0.95 * m, 5.0, 3.2);
  }
  if (uShape == 5) {
    vec2 n = q / hf;
    float a = atan(n.y, n.x);
    float r = 0.93 + 0.05 * sin(3.0 * a + 1.0) + 0.03 * sin(5.0 * a + 2.0);
    return (length(n) - r) * m;
  }
  return sdBox(q, hf, uRadius);
}

vec2 toLocal(vec2 d) {
  float c = cos(uRot);
  float s = sin(uRot);
  return vec2(c * d.x + s * d.y, -s * d.x + c * d.y);
}

float edge(float sd, float feather) {
  return 1.0 - smoothstep(-feather - 0.5, 0.5, sd);
}

vec3 blendMode(vec3 d, vec3 s) {
  if (uBlend == 1) {
    return d * s;
  }
  if (uBlend == 2) {
    return 1.0 - (1.0 - d) * (1.0 - s);
  }
  if (uBlend == 3) {
    return mix(2.0 * d * s, 1.0 - 2.0 * (1.0 - d) * (1.0 - s), step(0.5, d));
  }
  return s;
}

void main() {
  vec2 fp = vec2(_uv.x, 1.0 - _uv.y) * uFrame;
  vec3 dst = texture(uDst, _uv).rgb;
  vec2 d = fp - uCenter;
  vec2 q = toLocal(d);

  float cutKeep = 1.0;
  if (uCutOn == 1) {
    cutKeep = 1.0 - smoothstep(-0.5, 0.5, dot(d, uCut.xy) - uCut.z);
  }

  // Shadow first: it sits under the picture.
  if (uShadow > 0.0) {
    float ssd = shapeSd(toLocal(d - uShadowOffset));
    float sh = (1.0 - smoothstep(-uShadowBlur, uShadowBlur, ssd)) * uShadow * 0.65 * uAlpha * cutKeep;
    dst = mix(dst, vec3(0.0), sh);
  }

  float sd = shapeSd(q);
  float shapeA = edge(sd, uFeather);
  if (uGradientOn == 1) {
    float tt = dot(q / (uSize * 0.5), uGradient.xy) * 0.5 + 0.5;
    shapeA *= 1.0 - smoothstep(uGradient.z, max(uGradient.w, uGradient.z + 0.001), tt);
  }
  shapeA *= cutKeep;
  if (shapeA <= 0.0) {
    o = vec4(dst, 1.0);
    return;
  }

  // A blur patch: no picture, the frame under the shape is blurred (a disc of 64 taps) or turned into big square pixels.
  if (uBlurMode > 0) {
    vec3 hidden;
    if (uBlurMode == 2) {
      vec2 cell = floor(fp / uBlurPx) * uBlurPx + 0.5 * uBlurPx;
      hidden = texture(uDst, vec2(cell.x / uFrame.x, 1.0 - cell.y / uFrame.y)).rgb;
    } else {
      vec3 acc = dst;
      for (int i = 1; i < 64; i++) {
        float fi = float(i);
        float r = sqrt(fi / 63.0) * uBlurPx;
        float a = fi * 2.399963;
        vec2 p = clamp(fp + r * vec2(cos(a), sin(a)), vec2(0.5), uFrame - 0.5);
        acc += texture(uDst, vec2(p.x / uFrame.x, 1.0 - p.y / uFrame.y)).rgb;
      }
      hidden = acc / 64.0;
    }
    o = vec4(mix(dst, hidden, shapeA * uAlpha), 1.0);
    return;
  }

  // Where in the picture this pixel of the box falls.
  vec2 u = q / uSize + 0.5;
  u = uWin.xy + u * uWin.zw;
  float boxAspect = uSize.x / uSize.y;
  vec2 s;
  float inside = 1.0;
  if (uFit == 1) {
    if (uSrcAspect > boxAspect) {
      s = vec2(u.x, (u.y - 0.5) * uSrcAspect / boxAspect + 0.5);
    } else {
      s = vec2((u.x - 0.5) * boxAspect / uSrcAspect + 0.5, u.y);
    }
    inside = step(0.0, s.x) * step(s.x, 1.0) * step(0.0, s.y) * step(s.y, 1.0);
  } else {
    vec2 v = uSrcAspect > boxAspect ? vec2(boxAspect / uSrcAspect, 1.0) : vec2(1.0, uSrcAspect / boxAspect);
    v /= uZoom;
    s = (1.0 - v) * uFocus + u * v;
  }
  vec4 c = texture(uSrc, vec2(s.x, 1.0 - s.y));
  float a = c.a * inside;
  vec3 rgb = c.rgb;

  if (uKeyMode == 1) {
    vec3 k = uKeyColor;
    float cb = -0.168736 * rgb.r - 0.331264 * rgb.g + 0.5 * rgb.b;
    float cr = 0.5 * rgb.r - 0.418688 * rgb.g - 0.081312 * rgb.b;
    float kb = -0.168736 * k.r - 0.331264 * k.g + 0.5 * k.b;
    float kr = 0.5 * k.r - 0.418688 * k.g - 0.081312 * k.b;
    float dist = distance(vec2(cb, cr), vec2(kb, kr));
    float t0 = uKeyTol * 0.6;
    float t1 = t0 + max(0.001, uKeySoft * 0.4);
    a *= smoothstep(t0, t1, dist);
    // Despill: the dominant channel of the key colour may not exceed the average of the other two.
    float mx = max(k.r, max(k.g, k.b));
    vec3 w = step(vec3(mx - 0.001), k);
    float others = dot(rgb, vec3(1.0) - w) / max(1.0, dot(vec3(1.0) - w, vec3(1.0)));
    float dom = dot(rgb, w) / max(1.0, dot(w, vec3(1.0)));
    rgb -= w * max(0.0, dom - others) * uKeySpill;
  } else if (uKeyMode == 2) {
    float l = dot(rgb, vec3(0.2126, 0.7152, 0.0722));
    float soft = max(0.01, uKeySoft * 0.5);
    float k = smoothstep(uKeyTol - soft, uKeyTol + soft, l);
    a *= uKeyInvert == 1 ? 1.0 - k : k;
  }

  // Border (inside the shape) and the thicker bottom of a polaroid.
  if (uBorder > 0.0) {
    float ring = smoothstep(-uBorder - 0.5, -uBorder + 0.5, sd);
    if (uPolaroid > 0.0) {
      vec2 hf = uSize * 0.5;
      ring = max(ring, smoothstep(hf.y - uBorder * uPolaroid - 0.5, hf.y - uBorder * uPolaroid + 0.5, q.y));
    }
    rgb = mix(rgb, uBorderColor, ring);
    a = max(a, ring * shapeA);
  }

  float k = clamp(a, 0.0, 1.0) * shapeA * uAlpha;
  vec3 mixed = mix(dst, blendMode(dst, rgb), k);
  o = vec4(mixed, 1.0);
}
`;
