import type { PortraitRetouch, SpotOp } from 'muninn-renderer';

/** Most strokes a photo keeps (the same limit as the server's `RetouchPolicy.MaxSpots`). */
export const MAX_SPOTS = 96;
export const DEFAULT_RADIUS = 0.012;
export const MIN_RADIUS = 0.0005;
export const MAX_RADIUS = 0.06;
export const DEFAULT_FEATHER = 0.5;
export const DEFAULT_PORTRAIT_AMOUNT = 0.6;

export type SpotKind = SpotOp['kind'];
export interface Point {
  x: number;
  y: number;
}

const clamp01 = (v: number): number => Math.min(1, Math.max(0, v));
const round4 = (v: number): number => Math.round(v * 10000) / 10000;

export function newSpotId(): string {
  return Math.random().toString(36).slice(2, 10);
}

/**
 * The points of a brushed stroke, thinned so two neighbours are at least a quarter of the brush radius apart (a long drag would otherwise
 * store thousands of points), clamped to the picture and rounded. The first and last points always stay.
 */
export function thinStroke(points: Point[], radius: number, aspect: number): Point[] {
  const out: Point[] = [];
  const gap = Math.max(radius * 0.25, 0.0005);
  for (const p of points) {
    const q = { x: round4(clamp01(p.x)), y: round4(clamp01(p.y)) };
    const last = out[out.length - 1];
    // The radius is a fraction of the long side: measure distances in that unit, so the x axis is scaled by the aspect when the picture is wider than tall.
    const wide = aspect >= 1;
    const dx = (q.x - (last?.x ?? 0)) * (wide ? 1 : aspect);
    const dy = (q.y - (last?.y ?? 0)) * (wide ? 1 / aspect : 1);
    if (!last || Math.hypot(dx, dy) >= gap) {
      out.push(q);
    }
  }
  const end = points[points.length - 1];
  if (end && out.length > 1) {
    const q = { x: round4(clamp01(end.x)), y: round4(clamp01(end.y)) };
    const last = out[out.length - 1]!;
    if (last.x !== q.x || last.y !== q.y) {
      out.push(q);
    }
  }
  return out;
}

export interface SpotBrush {
  kind: SpotKind;
  radius: number;
  feather: number;
  opacity: number;
}

/** The stroke a drag becomes. `source` is where its first point is copied from (clone needs it; heal may have it). */
export function makeSpot(brush: SpotBrush, points: Point[], source: Point | null, aspect: number): SpotOp | null {
  const thin = thinStroke(points, brush.radius, aspect);
  if (thin.length === 0 || (brush.kind === 'clone' && !source)) {
    return null;
  }
  return {
    id: newSpotId(),
    kind: brush.kind,
    points: thin,
    radius: round4(brush.radius),
    source: source ? { x: round4(clamp01(source.x)), y: round4(clamp01(source.y)) } : null,
    feather: brush.feather === DEFAULT_FEATHER ? null : round4(brush.feather),
    opacity: brush.opacity >= 1 ? null : round4(brush.opacity),
  };
}

/**
 * Photoshop's "aligned" clone: the source keeps the same offset from the brush for every stroke, so the first stroke chooses it (Alt-click) and the
 * next ones follow. Returns where the stroke starting at `first` copies from.
 */
export function alignedSource(first: Point, offset: Point | null): Point | null {
  return offset ? { x: first.x + offset.x, y: first.y + offset.y } : null;
}

export function offsetBetween(from: Point, source: Point): Point {
  return { x: source.x - from.x, y: source.y - from.y };
}

/** The strokes that count in the picture (a clone without a source does nothing). */
export function activeSpots(spots: SpotOp[] | null | undefined): SpotOp[] {
  return (spots ?? []).filter((s) => s.enabled !== false && s.points.length > 0 && (s.kind === 'heal' || (s.kind === 'clone' && !!s.source)));
}

/** A new list with `spot` at the end, or null when the photo already keeps the most strokes. */
export function addSpot(spots: SpotOp[], spot: SpotOp): SpotOp[] | null {
  return spots.length >= MAX_SPOTS ? null : [...spots, spot];
}

/** Portrait settings after a change: the switch on starts at the default amount; off keeps the values so the sliders do not jump. */
export function portraitPatch(current: PortraitRetouch | null | undefined, patch: Partial<PortraitRetouch>): PortraitRetouch | null {
  const next: PortraitRetouch = { ...(current ?? {}), ...patch };
  if (next.enabled && next.amount == null) {
    next.amount = DEFAULT_PORTRAIT_AMOUNT;
  }
  const clean: PortraitRetouch = {};
  if (next.enabled) {
    clean.enabled = true;
  }
  if (next.amount != null && next.amount !== DEFAULT_PORTRAIT_AMOUNT) {
    clean.amount = round4(clamp01(next.amount));
  }
  for (const k of ['skin', 'eyes', 'teeth'] as const) {
    const v = next[k];
    if (v != null && v !== 1) {
      clean[k] = round4(clamp01(v));
    }
  }
  if (next.centers && next.centers.length > 0) {
    // Faces chosen by where they are win over the old left-to-right indices.
    clean.centers = next.centers.map((c) => ({ x: round4(clamp01(c.x)), y: round4(clamp01(c.y)) }));
  } else if (next.faces && next.faces.length > 0) {
    clean.faces = [...new Set(next.faces)].sort((a, b) => a - b);
  }
  return Object.keys(clean).length === 0 ? null : clean;
}

/** The strength each tool actually gets: the master amount times the tool's own share. */
export function effectiveAmounts(p: PortraitRetouch | null | undefined): { skin: number; eyes: number; teeth: number } {
  const master = p?.enabled ? p.amount ?? DEFAULT_PORTRAIT_AMOUNT : 0;
  const share = (v: number | null | undefined): number => master * Math.min(1, Math.max(0, v ?? 1));
  return { skin: share(p?.skin), eyes: share(p?.eyes), teeth: share(p?.teeth) };
}

/** Which faces are chosen: null means every face. Toggling one when all are chosen leaves the others. Choosing all again goes back to null. */
export function toggleFace(chosen: number[] | null | undefined, index: number, total: number): number[] | null {
  const all = Array.from({ length: total }, (_, i) => i);
  const current = chosen && chosen.length > 0 ? chosen : all;
  const next = current.includes(index) ? current.filter((i) => i !== index) : [...current, index];
  if (next.length === 0) {
    // At least one face stays chosen.
    return current.length === total ? null : current;
  }
  return next.length === total ? null : next.sort((a, b) => a - b);
}

export const isFaceChosen = (chosen: number[] | null | undefined, index: number): boolean => !chosen || chosen.length === 0 || chosen.includes(index);


/** A face the server found: box in fractions of the upright picture. */
export interface FaceBox {
  index: number;
  x: number;
  y: number;
  w: number;
  h: number;
}

const centreOf = (f: FaceBox): { x: number; y: number } => ({ x: f.x + f.w / 2, y: f.y + f.h / 2 });

/** Does a chosen centre belong to this face? (The same reach as the server: close to the face, within its size.) */
const centreHits = (c: { x: number; y: number }, f: FaceBox): boolean => {
  const m = centreOf(f);
  return Math.abs(c.x - m.x) <= f.w * 0.6 && Math.abs(c.y - m.y) <= f.h * 0.6;
};

/** Is this face chosen by the portrait settings (a choice by centre, an old choice by index, or all)? */
export function isFaceSelected(portrait: PortraitRetouch | null | undefined, face: FaceBox): boolean {
  if (portrait?.centers && portrait.centers.length > 0) {
    return portrait.centers.some((c) => centreHits(c, face));
  }
  return isFaceChosen(portrait?.faces, face.index);
}

/** The portrait patch after toggling one face: the choice is stored by face centre, so it survives erasing another person. Choosing every face goes back to all. */
export function toggleFaceChoice(portrait: PortraitRetouch | null | undefined, faces: FaceBox[], face: FaceBox): Partial<PortraitRetouch> {
  const current = faces.filter((f) => isFaceSelected(portrait, f));
  const next = current.some((f) => f.index === face.index) ? current.filter((f) => f.index !== face.index) : [...current, face];
  if (next.length === 0) {
    // At least one face stays chosen.
    return { faces: null, centers: current.length === faces.length ? null : current.map(centreOf) };
  }
  return { faces: null, centers: next.length === faces.length ? null : next.map(centreOf) };
}
