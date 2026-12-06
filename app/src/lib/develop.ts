// Editor logic of the manual photo editing (curve, colour mixer, grading wheels, local masks): pure functions over the `Look` data, so the
// panels stay thin and the behaviour is unit tested. The maths of what the numbers do lives in the renderer (renderer/src/develop.ts).
import {
  BAND_IDS,
  IDENTITY_CURVE,
  MAX_MASKS,
  bandBlend,
  isIdentityPoints,
  normalizePoints,
  rgbToHsl,
  type BrushStroke,
  type ColorGrading,
  type CurvePoint,
  type GradeWheel,
  type HslBand,
  type HslBandId,
  type HslMix,
  type LocalAdjust,
  type LocalMask,
  type Look,
  type MaskKind,
  type ToneCurve,
} from 'muninn-renderer';
import { t } from './i18n';

const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));

// ---- curve ----

export type CurveChannel = 'master' | 'red' | 'green' | 'blue';

export const CURVE_CHANNELS: { id: CurveChannel; label: string }[] = [
  { id: 'master', get label() { return t('inspector.curve.channel.rgb'); } },
  { id: 'red', get label() { return t('inspector.curve.channel.red'); } },
  { id: 'green', get label() { return t('inspector.curve.channel.green'); } },
  { id: 'blue', get label() { return t('inspector.curve.channel.blue'); } },
];

/** The points of a channel, always with its two end points. */
export function curvePoints(curve: ToneCurve | null | undefined, channel: CurveChannel): CurvePoint[] {
  const pts = normalizePoints(curve?.[channel]);
  return pts.length >= 2 ? pts : IDENTITY_CURVE.map((p) => ({ ...p }));
}

/** Adds a point at x (y as clicked); returns the new list and the index of the new point. */
export function addCurvePoint(points: CurvePoint[], x: number, y: number): { points: CurvePoint[]; index: number } {
  const px = clamp(x, 0, 1);
  const near = points.findIndex((p) => Math.abs(p.x - px) < 0.02);
  if (near >= 0) {
    return { points, index: near };
  }
  const next = [...points, { x: px, y: clamp(y, 0, 1) }].sort((a, b) => a.x - b.x);
  return { points: next, index: next.findIndex((p) => p.x === px) };
}

/** Moves a point. The end points only move up and down; the others stay between their neighbours so the curve never folds back. */
export function moveCurvePoint(points: CurvePoint[], index: number, x: number, y: number): CurvePoint[] {
  const last = points.length - 1;
  return points.map((p, i) => {
    if (i !== index) {
      return p;
    }
    if (i === 0 || i === last) {
      return { x: p.x, y: clamp(y, 0, 1) };
    }
    const lo = (points[i - 1] as CurvePoint).x + 0.01;
    const hi = (points[i + 1] as CurvePoint).x - 0.01;
    return { x: clamp(x, lo, hi), y: clamp(y, 0, 1) };
  });
}

/** Removes an inner point (the end points stay). */
export function removeCurvePoint(points: CurvePoint[], index: number): CurvePoint[] {
  if (index <= 0 || index >= points.length - 1) {
    return points;
  }
  return points.filter((_, i) => i !== index);
}

/** The curve with one channel replaced; identity channels are dropped and an empty curve becomes null. */
export function withCurveChannel(curve: ToneCurve | null | undefined, channel: CurveChannel, points: CurvePoint[] | null): ToneCurve | null {
  return cleanCurve({ ...(curve ?? {}), [channel]: points });
}

export function cleanCurve(curve: ToneCurve | null | undefined): ToneCurve | null {
  if (!curve) {
    return null;
  }
  const out: ToneCurve = {};
  for (const ch of ['master', 'red', 'green', 'blue'] as const) {
    const pts = normalizePoints(curve[ch]);
    if (pts.length >= 2 && !isIdentityPoints(pts)) {
      out[ch] = pts.map((p) => ({ x: round(p.x), y: round(p.y) }));
    }
  }
  return Object.keys(out).length > 0 ? out : null;
}

const round = (v: number): number => Math.round(v * 1000) / 1000;

// ---- HSL ----

export type HslProp = 'h' | 's' | 'l';

export const HSL_PROPS: { id: HslProp; label: string }[] = [
  { id: 'h', get label() { return t('inspector.hsl.prop.h'); } },
  { id: 's', get label() { return t('inspector.hsl.prop.s'); } },
  { id: 'l', get label() { return t('inspector.hsl.prop.l'); } },
];

/** Display colour of each band (its centre hue), for the dots and slider tracks. */
export const BAND_SWATCH: Record<HslBandId, string> = { red: '#e5484d', orange: '#f08a24', yellow: '#e8c547', green: '#46a758', aqua: '#2bb3b1', blue: '#3e63dd', purple: '#8e4ec6', magenta: '#d6409f' };

export function cleanHsl(hsl: HslMix | null | undefined): HslMix | null {
  if (!hsl) {
    return null;
  }
  const out: Record<string, HslBand> = {};
  for (const id of BAND_IDS) {
    const b = hsl[id];
    if (!b) {
      continue;
    }
    const band: HslBand = {};
    for (const k of ['h', 's', 'l'] as const) {
      const v = b[k];
      if (typeof v === 'number' && Math.abs(v) > 0.0005) {
        band[k] = round(clamp(v, -1, 1));
      }
    }
    if (Object.keys(band).length > 0) {
      out[id] = band;
    }
  }
  return Object.keys(out).length > 0 ? (out as HslMix) : null;
}

export function setHslValue(hsl: HslMix | null | undefined, band: HslBandId, prop: HslProp, value: number): HslMix | null {
  return cleanHsl({ ...(hsl ?? {}), [band]: { ...(hsl?.[band] ?? {}), [prop]: value } });
}

/**
 * Targeted adjustment: dragging on a colour of the picture changes the property of the bands that colour belongs to, in proportion to how much
 * it belongs to each (a hue between orange and yellow moves both). `delta` is the drag as -1..1.
 */
export function targetedAdjust(hsl: HslMix | null | undefined, rgb: [number, number, number], prop: HslProp, delta: number): HslMix | null {
  const [h, s] = rgbToHsl(rgb);
  if (s < 0.05) {
    return hsl ?? null;
  }
  const { a, b, t } = bandBlend(h * 360);
  let out = hsl ?? null;
  for (const [index, weight] of [[a, 1 - t], [b, t]] as [number, number][]) {
    if (weight <= 0.001) {
      continue;
    }
    const id = BAND_IDS[index] as HslBandId;
    const current = out?.[id]?.[prop] ?? 0;
    out = setHslValue(out, id, prop, clamp(current + delta * weight, -1, 1));
  }
  return out;
}

// ---- grading ----

export type GradeZone = 'shadows' | 'midtones' | 'highlights' | 'global';

export const GRADE_ZONES: { id: GradeZone; label: string }[] = [
  { id: 'shadows', get label() { return t('inspector.grading.zone.shadows'); } },
  { id: 'midtones', get label() { return t('inspector.grading.zone.midtones'); } },
  { id: 'highlights', get label() { return t('inspector.grading.zone.highlights'); } },
  { id: 'global', get label() { return t('inspector.grading.zone.global'); } },
];

export function cleanGrading(g: ColorGrading | null | undefined): ColorGrading | null {
  if (!g) {
    return null;
  }
  const out: ColorGrading = {};
  for (const z of ['shadows', 'midtones', 'highlights', 'global'] as const) {
    const w = g[z];
    if (w && ((w.sat ?? 0) > 0.001 || Math.abs(w.lum ?? 0) > 0.001)) {
      out[z] = { hue: Math.round(w.hue ?? 0), sat: round(w.sat ?? 0), lum: round(w.lum ?? 0) };
    }
  }
  if (!out.shadows && !out.midtones && !out.highlights && !out.global) {
    return null;
  }
  if (g.blending != null && Math.abs(g.blending - 0.5) > 0.001) {
    out.blending = round(g.blending);
  }
  if (g.balance != null && Math.abs(g.balance) > 0.001) {
    out.balance = round(g.balance);
  }
  return out;
}

export function setWheel(g: ColorGrading | null | undefined, zone: GradeZone, patch: Partial<GradeWheel>): ColorGrading | null {
  return cleanGrading({ ...(g ?? {}), [zone]: { ...(g?.[zone] ?? {}), ...patch } });
}

/** Hue (degrees) and saturation (0..1) of a point of the colour wheel, from the pointer position relative to the wheel's centre and radius. */
export function wheelFromPoint(dx: number, dy: number, radius: number): { hue: number; sat: number } {
  const hue = ((Math.atan2(dy, dx) * 180) / Math.PI + 90 + 360) % 360;
  return { hue: Math.round(hue), sat: round(clamp(Math.hypot(dx, dy) / radius, 0, 1)) };
}

// ---- local masks ----

export const MASK_KINDS: { id: MaskKind; label: string }[] = [
  { id: 'linear', get label() { return t('inspector.mask.kind.linear'); } },
  { id: 'radial', get label() { return t('inspector.mask.kind.radial'); } },
  { id: 'brush', get label() { return t('inspector.mask.kind.brush'); } },
];

/** The AI selections: one click picks the subject, the sky or the background (the subject turned round). */
export const SMART_KINDS: { id: MaskKind; label: string }[] = [
  { id: 'subject', get label() { return t('inspector.mask.kind.subject'); } },
  { id: 'sky', get label() { return t('inspector.mask.kind.sky'); } },
  { id: 'background', get label() { return t('inspector.mask.kind.background'); } },
];

/** The kind of selection the server computes for a mask kind: the background is the subject, turned round by the mask. */
export const selectionFor = (kind: MaskKind): 'subject' | 'sky' => (kind === 'sky' ? 'sky' : 'subject');

export const MASK_SLIDERS: { key: keyof LocalAdjust; label: string; min: number; max: number; step: number }[] = [
  { key: 'exposure', get label() { return t('inspector.look.slider.exposure'); }, min: -2, max: 2, step: 0.05 },
  { key: 'contrast', get label() { return t('inspector.look.slider.contrast'); }, min: -1, max: 1, step: 0.02 },
  { key: 'highlights', get label() { return t('inspector.look.slider.highlights'); }, min: -1, max: 1, step: 0.02 },
  { key: 'shadows', get label() { return t('inspector.look.slider.shadows'); }, min: -1, max: 1, step: 0.02 },
  { key: 'warmth', get label() { return t('inspector.look.slider.warmth'); }, min: -1, max: 1, step: 0.02 },
  { key: 'tint', get label() { return t('inspector.look.slider.tint'); }, min: -1, max: 1, step: 0.02 },
  { key: 'saturation', get label() { return t('inspector.look.slider.saturation'); }, min: -1, max: 1, step: 0.02 },
  { key: 'clarity', get label() { return t('inspector.look.slider.clarity'); }, min: -1, max: 1, step: 0.02 },
  { key: 'sharpen', get label() { return t('inspector.look.slider.sharpen'); }, min: 0, max: 1, step: 0.02 },
  { key: 'dehaze', get label() { return t('inspector.look.slider.dehaze'); }, min: -1, max: 1, step: 0.02 },
];

export function canAddMask(masks: LocalMask[] | null | undefined): boolean {
  return (masks?.length ?? 0) < MAX_MASKS;
}

/** A new mask with a sensible shape in the middle of the picture and a first adjustment, so it does something as soon as it exists. */
export function newMask(kind: MaskKind, masks: LocalMask[] | null | undefined): LocalMask {
  const used = new Set((masks ?? []).map((m) => m.id));
  let n = (masks?.length ?? 0) + 1;
  while (used.has(`m${n}`)) {
    n++;
  }
  const base = { id: `m${n}`, kind, enabled: true };
  if (kind === 'linear') {
    return { ...base, x0: 0.5, y0: 0.15, x1: 0.5, y1: 0.55, adjust: { exposure: -0.5 } };
  }
  if (kind === 'radial') {
    return { ...base, cx: 0.5, cy: 0.5, rx: 0.3, ry: 0.3, angle: 0, feather: 0.5, invert: false, adjust: { exposure: 0.4 } };
  }
  if (kind === 'subject' || kind === 'sky' || kind === 'background') {
    return { ...base, adjust: { exposure: 0.3 } };
  }
  return { ...base, strokes: [], adjust: { exposure: 0.4 } };
}

/** A first adjustment that does something visible for each AI selection, so the mask is useful as soon as it exists. */
const SMART_DEFAULTS: Partial<Record<MaskKind, NonNullable<LocalMask['adjust']>>> = {
  subject: { exposure: 0.3, clarity: 0.2 },
  sky: { exposure: -0.35, saturation: 0.25 },
  background: { exposure: -0.35, saturation: -0.25 },
};

/** A mask made from a baked AI selection (`subject`, `sky` or `background`). */
export function smartMask(kind: MaskKind, masks: LocalMask[] | null | undefined, raster: { width: number; height: number; data: string }): LocalMask {
  return { ...newMask(kind, masks), raster, adjust: { ...(SMART_DEFAULTS[kind] ?? { exposure: 0.3 }) } };
}

export function cleanMasks(masks: LocalMask[] | null | undefined): LocalMask[] | null {
  const out = (masks ?? []).slice(0, MAX_MASKS).map((m) => {
    const adjust: Record<string, number> = {};
    for (const [k, v] of Object.entries(m.adjust ?? {})) {
      if (typeof v === 'number' && Math.abs(v) > 0.0005) {
        adjust[k] = round(v);
      }
    }
    return { ...m, adjust: Object.keys(adjust).length > 0 ? adjust : null };
  });
  return out.length > 0 ? out : null;
}

export function updateMask(masks: LocalMask[] | null | undefined, id: string, patch: Partial<LocalMask>): LocalMask[] {
  return (masks ?? []).map((m) => (m.id === id ? { ...m, ...patch } : m));
}

export function setMaskAdjust(masks: LocalMask[] | null | undefined, id: string, key: keyof LocalAdjust, value: number): LocalMask[] {
  return (masks ?? []).map((m) => (m.id === id ? { ...m, adjust: { ...(m.adjust ?? {}), [key]: value } } : m));
}

export function removeMask(masks: LocalMask[] | null | undefined, id: string): LocalMask[] {
  return (masks ?? []).filter((m) => m.id !== id);
}

/** A new brush stroke, started at a point. Strokes of one drag grow with `extendStroke`. */
export function startStroke(masks: LocalMask[] | null | undefined, id: string, stroke: Omit<BrushStroke, 'points'>, at: CurvePoint): LocalMask[] {
  return (masks ?? []).map((m) => (m.id === id ? { ...m, strokes: [...(m.strokes ?? []), { ...stroke, points: [at] }] } : m));
}

export function extendStroke(masks: LocalMask[] | null | undefined, id: string, at: CurvePoint): LocalMask[] {
  return (masks ?? []).map((m) => {
    if (m.id !== id || !m.strokes || m.strokes.length === 0) {
      return m;
    }
    const strokes = m.strokes.slice();
    const last = strokes[strokes.length - 1] as BrushStroke;
    const prev = last.points[last.points.length - 1];
    // Points closer than a fifth of the brush add nothing visible and only make the project file bigger.
    if (prev && Math.hypot(prev.x - at.x, prev.y - at.y) < Math.max(0.002, last.size * 0.1)) {
      return m;
    }
    strokes[strokes.length - 1] = { ...last, points: [...last.points, { x: round(at.x), y: round(at.y) }] };
    return { ...m, strokes };
  });
}

/** Removes the last stroke of a brush mask (undo while painting). */
export function undoStroke(masks: LocalMask[] | null | undefined, id: string): LocalMask[] {
  return (masks ?? []).map((m) => (m.id === id ? { ...m, strokes: (m.strokes ?? []).slice(0, -1) } : m));
}

export function maskLabel(m: LocalMask, index: number): string {
  const kind = [...MASK_KINDS, ...SMART_KINDS].find((k) => k.id === m.kind)?.label ?? t('inspector.mask.name');
  return `${index + 1}. ${kind}`;
}

/** Which sections of the manual editing have something set (for the little dot on each fold and the "Restablecer" buttons). */
export function developState(look: { curve?: unknown; hsl?: unknown; grading?: unknown; masks?: unknown[] | null; clarity?: number | null; texture?: number | null } | null | undefined): { curve: boolean; color: boolean; masks: boolean; detail: boolean } {
  return {
    curve: !!look?.curve,
    color: !!look?.hsl || !!look?.grading,
    masks: (look?.masks?.length ?? 0) > 0,
    detail: !!look?.clarity || !!look?.texture,
  };
}

/**
 * The look the mask and colour-picker pictures are drawn with: the whole, unwarped picture. Masks are stored in source coordinates, so the
 * pointer maps to them directly only when nothing moves the picture (no crop, turn, straightening or perspective).
 */
export function maskPictureLook(look: Look | null | undefined): Look | null {
  return look ? { ...look, crop: null, rotate: null, straighten: null, perspective: null } : null;
}
