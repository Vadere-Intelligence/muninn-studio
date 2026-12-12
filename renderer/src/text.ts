// Text layer: layout, animation and drawing of TextItems onto a 2D canvas. One code path for the live preview, the export and the thumbnails,
// and pure functions of (item, size, time): the same frame always gives the same pixels.
import { ease, textLayout, type ActiveText, type TextItem } from './plan.js';
import { withTrackedPosition } from './track.js';

export interface Rect {
  x: number;
  y: number;
  w: number;
  h: number;
}

/** Any 2D context (OffscreenCanvas or HTMLCanvas). */
export type Ctx2D = OffscreenCanvasRenderingContext2D | CanvasRenderingContext2D;
type AnyCanvas = OffscreenCanvas | HTMLCanvasElement;

/**
 * Fonts for the letters a chosen font lacks. Plus Jakarta Sans comes first: it is bundled (Latin, Latin Extended, Vietnamese), so a missing letter looks the same on every
 * computer; the system fonts after it only draw what no bundled font has.
 */
export const FALLBACK_FONTS = '"Plus Jakarta Sans", "Noto Sans", "DejaVu Sans", sans-serif';

/**
 * Title-safe rectangle (pixels). Tall phone frames (9:16) keep the lowest part free for the phone's own controls; the squarer canvases
 * (4:5 and 1:1) only need a little more room at the bottom than a wide frame.
 */
export function safeRect(width: number, height: number): Rect {
  const ratio = width / height;
  const tall = ratio < 0.7;
  const squarish = !tall && ratio < 1.2;
  const l = tall || squarish ? 0.07 : 0.06;
  const r = tall || squarish ? 0.93 : 0.94;
  const t = tall || squarish ? 0.08 : 0.07;
  const b = tall ? 0.8 : squarish ? 0.9 : 0.93;
  return { x: l * width, y: t * height, w: (r - l) * width, h: (b - t) * height };
}

interface LineStyle {
  font: string;
  weight: number;
  italic: boolean;
  px: number;
  uppercase: boolean;
  tracking: number;
  color: string;
  heading: boolean;
}

interface LaidLine {
  text: string;
  style: LineStyle;
  /** Left edge of the text in pixels. */
  x: number;
  /** Alphabetic baseline in pixels. */
  baseline: number;
  width: number;
  /** Top and height of the line box. */
  top: number;
  height: number;
  /** Index of the first character of this line in the whole text (for the typewriter). */
  first: number;
  blank: boolean;
}

export interface TextLayoutResult {
  lines: LaidLine[];
  /** Everything drawn for the item, with the box and the bar. */
  rect: Rect;
  /** Just the text block. */
  textRect: Rect;
  fontPx: number;
  characters: number;
}

const graphemeSegmenter = typeof Intl !== 'undefined' && 'Segmenter' in Intl ? new Intl.Segmenter(undefined, { granularity: 'grapheme' }) : null;

/** The letters of a text as the reader sees them (an emoji, a letter with a combining accent or a flag is one), for the letter-by-letter and typewriter entrances. */
export function graphemes(text: string): string[] {
  return graphemeSegmenter ? Array.from(graphemeSegmenter.segment(text), (g) => g.segment) : Array.from(text);
}

function fontString(s: LineStyle): string {
  return `${s.italic ? 'italic ' : ''}${s.weight} ${s.px}px "${s.font}", ${FALLBACK_FONTS}`;
}

function setFont(ctx: Ctx2D, s: LineStyle): void {
  ctx.font = fontString(s);
  const spacing = ctx as unknown as { letterSpacing?: string };
  spacing.letterSpacing = s.tracking ? `${(s.tracking * s.px).toFixed(2)}px` : '0px';
}

function shown(text: string, s: LineStyle): string {
  return s.uppercase ? text.toLocaleUpperCase('es') : text;
}

function measure(ctx: Ctx2D, text: string, s: LineStyle): number {
  setFont(ctx, s);
  // letterSpacing adds a trailing gap after the last glyph; it is not part of the visible width.
  return ctx.measureText(shown(text, s)).width - (s.tracking ? s.tracking * s.px : 0);
}

function styleFor(item: TextItem, lineIndex: number, raw: string, base: number): { style: LineStyle; text: string } {
  const sec = item.secondary;
  const heading = raw.startsWith('# ');
  const text = heading ? raw.slice(2) : raw;
  if (heading) {
    const size = (sec?.size ?? 0.5) * 0.78;
    return {
      text,
      style: { font: sec?.font ?? item.font, weight: 700, italic: false, px: Math.max(8, base * size), uppercase: true, tracking: 0.22, color: sec?.color ?? item.color, heading: true },
    };
  }
  if (sec && lineIndex > 0) {
    return {
      text,
      style: {
        font: sec.font ?? item.font,
        weight: sec.weight,
        italic: sec.italic ?? item.italic,
        px: Math.max(8, base * sec.size),
        uppercase: sec.uppercase ?? item.uppercase,
        tracking: sec.tracking ?? item.tracking,
        color: sec.color ?? item.color,
        heading: false,
      },
    };
  }
  return { text, style: { font: item.font, weight: item.weight, italic: item.italic, px: base, uppercase: item.uppercase, tracking: item.tracking, color: item.color, heading: false } };
}

/** Breaks a line on spaces so that no piece is wider than `maxWidth`. */
function wrap(ctx: Ctx2D, text: string, style: LineStyle, maxWidth: number): string[] {
  const words = text.split(' ');
  const out: string[] = [];
  let current = '';
  for (const word of words) {
    const candidate = current ? `${current} ${word}` : word;
    if (current && measure(ctx, candidate, style) > maxWidth) {
      out.push(current);
      current = word;
    } else {
      current = candidate;
    }
  }
  out.push(current);
  return out;
}

/** Lays an item out in a frame of the given size: wraps the text, sizes the block and keeps it inside the safe area. */
export function layoutText(ctx: Ctx2D, item: TextItem, width: number, height: number): TextLayoutResult {
  const ref = textLayout(width, height).ref;
  const safe = safeRect(width, height);
  const maxWidth = Math.max(40, safe.w * item.maxWidth);
  let base = Math.max(8, item.size * ref);
  const rawLines = item.text.split('\n');

  // A single word wider than the block makes the whole item smaller, never clipped.
  let shrink = 1;
  rawLines.forEach((raw, i) => {
    const { style, text } = styleFor(item, i, raw, base);
    for (const word of text.split(' ')) {
      const w = measure(ctx, word, style);
      if (w > maxWidth) {
        shrink = Math.min(shrink, maxWidth / w);
      }
    }
  });
  base = Math.max(8, base * shrink);
  let laid = placeBlock(ctx, item, width, height, base, rawLines, maxWidth, safe);
  // A block taller than the safe area is made smaller until it fits (a roll is meant to be taller than the frame). Wrapping changes with the size, so a few rounds.
  for (let round = 0; round < 4 && item.animation.in !== 'roll' && laid.rect.h > safe.h && base > 8; round++) {
    base = Math.max(8, base * (safe.h / laid.rect.h) * 0.98);
    laid = placeBlock(ctx, item, width, height, base, rawLines, maxWidth, safe);
  }
  return laid;
}

/** Wraps and places the block of an item at the font size `base`. */
function placeBlock(ctx: Ctx2D, item: TextItem, width: number, height: number, base: number, rawLines: string[], maxWidth: number, safe: Rect): TextLayoutResult {
  const pieces: { text: string; style: LineStyle; blank: boolean }[] = [];
  rawLines.forEach((raw, i) => {
    const { style, text } = styleFor(item, i, raw, base);
    if (text.trim() === '') {
      pieces.push({ text: '', style, blank: true });
      return;
    }
    for (const part of wrap(ctx, text, style, maxWidth)) {
      pieces.push({ text: part, style, blank: false });
    }
  });

  const lines: LaidLine[] = [];
  let cursor = 0;
  let y = 0;
  let blockWidth = 0;
  let characters = 0;
  for (const piece of pieces) {
    const lineHeight = piece.style.px * item.lineHeight * (piece.blank ? 0.55 : 1);
    const width = piece.blank ? 0 : measure(ctx, piece.text, piece.style);
    blockWidth = Math.max(blockWidth, width);
    lines.push({ text: piece.text, style: piece.style, x: 0, baseline: y + lineHeight * 0.5 + piece.style.px * 0.34, width, top: y, height: lineHeight, first: characters, blank: piece.blank });
    characters += graphemes(piece.text).length;
    y += lineHeight;
    cursor++;
  }
  void cursor;
  const blockHeight = y;

  const barWidth = item.barColor ? base * 0.085 : 0;
  const barGap = item.barColor ? base * 0.3 : 0;
  const pad = item.boxColor ? item.boxPadding * base : 0;
  const innerWidth = blockWidth + barWidth + barGap;
  const outerWidth = innerWidth + pad * 2;
  const outerHeight = blockHeight + pad * 2;

  // Anchor: X is the left edge, the centre or the right edge of the block depending on the alignment; Y its top, centre or bottom.
  // A text that follows an object is centred on it, whatever its alignment says, so it never jumps when the object crosses a third of the frame.
  const followed = !!item.path?.length;
  let left = !followed && item.align === 'left' ? item.x * width : !followed && item.align === 'right' ? item.x * width - outerWidth : item.x * width - outerWidth / 2;
  let top = !followed && item.y < 1 / 3 ? item.y * height : !followed && item.y > 2 / 3 ? item.y * height - outerHeight : item.y * height - outerHeight / 2;
  const isRoll = item.animation.in === 'roll';
  if (!isRoll) {
    if (outerWidth <= safe.w) {
      left = Math.min(Math.max(left, safe.x), safe.x + safe.w - outerWidth);
    }
    if (outerHeight <= safe.h) {
      top = Math.min(Math.max(top, safe.y), safe.y + safe.h - outerHeight);
    }
  }

  const textLeft = left + pad + barWidth + barGap;
  for (const line of lines) {
    const room = blockWidth - line.width;
    line.x = textLeft + (item.align === 'left' ? 0 : item.align === 'right' ? room : room / 2);
    line.top += top + pad;
    line.baseline += top + pad;
  }
  return {
    lines,
    rect: { x: left, y: top, w: outerWidth, h: outerHeight },
    textRect: { x: textLeft, y: top + pad, w: blockWidth, h: blockHeight },
    fontPx: base,
    characters,
  };
}

// ---- animation ----

const clamp01 = (v: number): number => Math.min(1, Math.max(0, v));

const SLIDES: Record<string, [number, number]> = {
  'slide-up': [0, 1],
  'slide-down': [0, -1],
  'slide-left': [1, 0],
  'slide-right': [-1, 0],
};

export interface TextState {
  /** Whole-block opacity 0..1. */
  alpha: number;
  /** Offset in units of the reference height. */
  dx: number;
  dy: number;
  scale: number;
  /** Blur radius in units of the reference height. */
  blur: number;
  /** Characters shown (typewriter), -1 = all. */
  chars: number;
  /** Per-letter / per-word entrance progress (null = whole block). */
  unit: { kind: 'letters' | 'words'; progress: number } | null;
  /** Roll position 0..1 (credits). */
  roll: number | null;
  /** Darkening 0..1 of the whole frame. */
  scrim: number;
  /** True when nothing moves: the same pixels as the previous frame. */
  still: boolean;
}

/** State of the animation at time `t` (seconds into the item) of an item that lasts `duration`. Pure. */
export function textState(item: TextItem, t: number, duration: number): TextState {
  const a = item.animation;
  const inKind = a.in;
  const outKind = a.out;
  const inSeconds = Math.max(0.0001, Math.min(a.inSeconds, duration * 0.6));
  const outSeconds = Math.max(0.0001, Math.min(a.outSeconds, duration * 0.4));
  const inT = inKind === 'none' || inKind === 'roll' ? 1 : clamp01(t / inSeconds);
  const outT = outKind === 'none' ? 1 : clamp01((duration - t) / outSeconds);
  const ein = ease(a.easing, inT);
  const eout = ease('ease-in-out', outT);
  const state: TextState = { alpha: 1, dx: 0, dy: 0, scale: 1, blur: 0, chars: -1, unit: null, roll: null, scrim: 0, still: false };

  switch (inKind) {
    case 'fade':
      state.alpha *= ease('ease-in-out', inT);
      break;
    case 'slide-up':
    case 'slide-down':
    case 'slide-left':
    case 'slide-right': {
      const [sx, sy] = SLIDES[inKind] as [number, number];
      state.alpha *= clamp01(inT * 1.6);
      state.dx += sx * 0.07 * (1 - ein);
      state.dy += sy * 0.07 * (1 - ein);
      break;
    }
    case 'typewriter':
      state.chars = inT >= 1 ? -1 : inT;
      break;
    case 'pop':
      state.alpha *= clamp01(inT * 2.2);
      state.scale *= 0.72 + 0.28 * ein;
      break;
    case 'blur-in':
      state.alpha *= ease('ease-out', inT);
      state.blur = (1 - ease('ease-out', inT)) * 0.028;
      state.scale *= 1.04 - 0.04 * ein;
      break;
    case 'zoom':
      state.alpha *= ease('ease-in-out', clamp01(inT * 1.4));
      state.scale *= 1.18 - 0.18 * ein;
      break;
    case 'letters':
    case 'words':
      state.unit = inT >= 1 ? null : { kind: inKind, progress: inT };
      break;
    case 'roll':
      state.roll = clamp01(t / Math.max(0.0001, duration));
      break;
    default:
      break;
  }

  switch (outKind) {
    case 'fade':
      state.alpha *= eout;
      break;
    case 'slide-up':
    case 'slide-down':
    case 'slide-left':
    case 'slide-right': {
      const [sx, sy] = SLIDES[outKind] as [number, number];
      state.alpha *= eout;
      state.dx += -sx * 0.05 * (1 - eout);
      state.dy += -sy * 0.05 * (1 - eout);
      break;
    }
    case 'pop':
      state.alpha *= eout;
      state.scale *= 0.88 + 0.12 * eout;
      break;
    case 'blur-out':
      state.alpha *= eout;
      state.blur = Math.max(state.blur, (1 - eout) * 0.028);
      break;
    default:
      break;
  }

  switch (a.emphasis) {
    case 'slow-zoom':
      state.scale *= 1 + 0.07 * clamp01(t / Math.max(0.0001, duration));
      break;
    case 'float':
      state.dy += Math.sin((t / 5) * Math.PI * 2) * 0.006;
      break;
    default:
      break;
  }

  // The scrim follows the envelope of the entrance and the exit, but never faster than half a second.
  const scrimIn = clamp01(t / Math.max(0.5, a.inSeconds));
  const scrimOut = clamp01((duration - t) / Math.max(0.5, a.outSeconds));
  state.scrim = item.scrim * ease('ease-in-out', Math.min(scrimIn, scrimOut));

  state.still =
    state.unit === null &&
    state.roll === null &&
    state.chars < 0 &&
    state.blur === 0 &&
    t >= inSeconds &&
    duration - t >= outSeconds &&
    a.emphasis === 'none';
  if (inKind === 'none' || inKind === 'roll') {
    state.still = state.roll === null && duration - t >= outSeconds && a.emphasis === 'none';
  }
  if (item.scrim > 0) {
    state.still = state.still && t >= Math.max(0.5, a.inSeconds) && duration - t >= Math.max(0.5, a.outSeconds);
  }
  state.alpha = clamp01(state.alpha) * clamp01(item.opacity);
  return state;
}

// ---- drawing ----

const scratches = new Map<string, { canvas: AnyCanvas; ctx: Ctx2D }>();

function scratchFor(width: number, height: number): { canvas: AnyCanvas; ctx: Ctx2D } {
  const key = `${width}x${height}`;
  let scratch = scratches.get(key);
  if (!scratch) {
    if (scratches.size > 4) {
      scratches.clear();
    }
    const canvas = typeof OffscreenCanvas !== 'undefined' ? new OffscreenCanvas(width, height) : Object.assign(document.createElement('canvas'), { width, height });
    const ctx = canvas.getContext('2d') as Ctx2D | null;
    if (!ctx) {
      throw new Error('2D canvas not available');
    }
    scratch = { canvas, ctx };
    scratches.set(key, scratch);
  }
  return scratch;
}

function roundRect(ctx: Ctx2D, x: number, y: number, w: number, h: number, r: number): void {
  const rr = Math.min(r, w / 2, h / 2);
  ctx.beginPath();
  ctx.moveTo(x + rr, y);
  ctx.arcTo(x + w, y, x + w, y + h, rr);
  ctx.arcTo(x + w, y + h, x, y + h, rr);
  ctx.arcTo(x, y + h, x, y, rr);
  ctx.arcTo(x, y, x + w, y, rr);
  ctx.closePath();
}

function drawGlyphs(ctx: Ctx2D, item: TextItem, line: LaidLine, text: string, x: number, baseline: number, alpha: number): void {
  if (alpha <= 0.002 || text.length === 0) {
    return;
  }
  const s = line.style;
  setFont(ctx, s);
  ctx.textAlign = 'left';
  ctx.textBaseline = 'alphabetic';
  ctx.globalAlpha = alpha;
  const shown1 = shown(text, s);
  const shadowAlpha = Math.min(1, 0.75 * item.shadow);
  const outlined = item.outline > 0;
  if (outlined) {
    ctx.lineWidth = item.outline * s.px * 2;
    ctx.lineJoin = 'round';
    ctx.miterLimit = 2;
    ctx.strokeStyle = item.outlineColor;
    ctx.shadowColor = item.shadow > 0 ? `rgba(0,0,0,${shadowAlpha.toFixed(3)})` : 'rgba(0,0,0,0)';
    ctx.shadowBlur = item.shadow > 0 ? s.px * (0.1 + 0.2 * item.shadow) : 0;
    ctx.shadowOffsetY = item.shadow > 0 ? s.px * 0.04 : 0;
    ctx.strokeText(shown1, x, baseline);
    ctx.shadowColor = 'rgba(0,0,0,0)';
    ctx.shadowBlur = 0;
    ctx.shadowOffsetY = 0;
  } else if (item.shadow > 0) {
    ctx.shadowColor = `rgba(0,0,0,${shadowAlpha.toFixed(3)})`;
    ctx.shadowBlur = s.px * (0.1 + 0.2 * item.shadow);
    ctx.shadowOffsetY = s.px * 0.04;
  }
  ctx.fillStyle = s.color;
  ctx.fillText(shown1, x, baseline);
  ctx.shadowColor = 'rgba(0,0,0,0)';
  ctx.shadowBlur = 0;
  ctx.shadowOffsetY = 0;
  ctx.globalAlpha = 1;
}

/** Karaoke: draws the word being said again in the highlight colour, exactly over the plain one. */
function drawLit(ctx: Ctx2D, item: TextItem, line: LaidLine, firstWord: number, t: number): void {
  const hl = item.highlight;
  if (!hl) {
    return;
  }
  const words = line.text.split(' ');
  let from = 0;
  let k = firstWord;
  for (const word of words) {
    if (word) {
      const w = hl.words[k];
      if (w && t >= w.start && t < w.end) {
        setFont(ctx, line.style);
        const offset = from === 0 ? 0 : ctx.measureText(shown(line.text.slice(0, from), line.style)).width;
        const saved = line.style;
        drawGlyphs(ctx, { ...item, shadow: 0, outline: item.outline }, { ...line, style: { ...saved, color: hl.color } }, word, line.x + offset, line.baseline, 1);
        return;
      }
      k++;
    }
    from += word.length + 1;
  }
}

/** Draws the block of an item (box, bar, text) in its natural position on `ctx`, applying the per-letter, per-word and typewriter reveals. */
function drawBlock(ctx: Ctx2D, item: TextItem, layout: TextLayoutResult, state: TextState, t = 0): void {
  if (item.boxColor) {
    ctx.globalAlpha = Math.min(1, Math.max(0, item.boxOpacity));
    ctx.fillStyle = item.boxColor;
    roundRect(ctx, layout.rect.x, layout.rect.y, layout.rect.w, layout.rect.h, item.boxRadius * layout.fontPx);
    ctx.fill();
    ctx.globalAlpha = 1;
  }
  if (item.barColor) {
    const w = layout.fontPx * 0.085;
    const x = layout.textRect.x - layout.fontPx * 0.3 - w;
    ctx.fillStyle = item.barColor;
    roundRect(ctx, x, layout.textRect.y + layout.fontPx * 0.05, w, layout.textRect.h - layout.fontPx * 0.1, w / 2);
    ctx.fill();
  }

  const reveal = state.chars >= 0 ? Math.floor(state.chars * layout.characters + 0.0001) : layout.characters;
  const unit = state.unit;
  // Index of the first word of every line (the lit word is found by its place in the whole text).
  const wordsBefore = new Map<LaidLine, number>();
  let counted = 0;
  for (const line of layout.lines) {
    wordsBefore.set(line, counted);
    counted += line.blank ? 0 : line.text.split(' ').filter(Boolean).length;
  }
  for (const line of layout.lines) {
    if (line.blank) {
      continue;
    }
    if (state.chars >= 0) {
      const letters = graphemes(line.text);
      const count = Math.max(0, Math.min(letters.length, reveal - line.first));
      drawGlyphs(ctx, item, line, letters.slice(0, count).join(''), line.x, line.baseline, 1);
      continue;
    }
    if (!unit) {
      drawGlyphs(ctx, item, line, line.text, line.x, line.baseline, 1);
      if (item.highlight) {
        drawLit(ctx, item, line, wordsBefore.get(line) ?? 0, t);
      }
      continue;
    }
    // Per-unit entrance: each letter or word starts a little after the previous one and rises into place.
    const pieces: { text: string; offset: number }[] = [];
    if (unit.kind === 'letters') {
      setFont(ctx, line.style);
      let before = '';
      for (const letter of graphemes(line.text)) {
        pieces.push({ text: letter, offset: before === '' ? 0 : ctx.measureText(shown(before, line.style)).width });
        before += letter;
      }
    } else {
      setFont(ctx, line.style);
      let from = 0;
      for (const word of line.text.split(' ')) {
        pieces.push({ text: word, offset: from === 0 ? 0 : ctx.measureText(shown(line.text.slice(0, from), line.style)).width });
        from += word.length + 1;
      }
    }
    const n = pieces.length;
    const unitSpan = unit.kind === 'letters' ? 0.35 : 0.45;
    pieces.forEach((piece, k) => {
      const index = line.first + k;
      const order = unit.kind === 'letters' ? (n === 1 ? 0 : k / (n - 1)) : n === 1 ? 0 : k / (n - 1);
      void index;
      const p = clamp01((unit.progress - order * (1 - unitSpan)) / unitSpan);
      const e = ease('ease-out-cubic', p);
      drawGlyphs(ctx, item, line, piece.text, line.x + piece.offset, line.baseline + (1 - e) * line.style.px * (unit.kind === 'letters' ? 0.45 : 0.55), e);
    });
  }
}

/** Vertical shift of a credits roll at `roll` (0..1): it starts with the top of the block at the bottom edge of the frame and ends with its bottom at the top edge. */
export function rollOffsetAt(roll: number, rect: Rect, height: number): number {
  return (1 - roll) * (height - rect.y) - roll * (rect.y + rect.h);
}

/** The part of the frame a block (moved down by `dy`, with a margin for shadows and outlines) covers, in whole pixels; null when it is all outside the frame. */
export function visibleBand(rect: Rect, dy: number, margin: number, width: number, height: number): Rect | null {
  const x = Math.max(0, Math.floor(rect.x - margin));
  const y = Math.max(0, Math.floor(rect.y + dy - margin));
  const w = Math.min(width, Math.ceil(rect.x + rect.w + margin)) - x;
  const h = Math.min(height, Math.ceil(rect.y + dy + rect.h + margin)) - y;
  return w > 0 && h > 0 ? { x, y, w, h } : null;
}

/**
 * Draws every active text item onto `ctx` (a transparent canvas of the frame's size). Returns true when something was drawn.
 * `width`/`height` are the frame's pixels.
 */
export function drawTexts(ctx: Ctx2D, width: number, height: number, texts: ActiveText[]): boolean {
  let any = false;
  const ref = textLayout(width, height).ref;
  for (const active of texts) {
    const item = withTrackedPosition(active.text.item, active.t);
    if (!item.text.trim()) {
      continue;
    }
    const state = textState(item, active.t, active.duration);
    if (state.scrim > 0.002) {
      ctx.fillStyle = `rgba(0,0,0,${state.scrim.toFixed(4)})`;
      ctx.fillRect(0, 0, width, height);
      any = true;
    }
    if (state.alpha <= 0.002) {
      continue;
    }
    const layout = layoutText(ctx, item, width, height);
    const margin = Math.ceil(layout.fontPx * 1.2 + ref * 0.06);
    // A roll is drawn into the scratch already moved to where it is now: the scratch has the size of the frame, so a block taller than the frame
    // drawn at its natural place would lose every line above and below the frame (only the part of the scratch inside the frame is copied).
    const rollOffset = state.roll === null ? 0 : rollOffsetAt(state.roll, layout.rect, height);
    const src = visibleBand(layout.rect, rollOffset, margin, width, height);
    if (!src) {
      continue;
    }
    const sc = scratchFor(width, height);
    sc.ctx.setTransform(1, 0, 0, 1, 0, 0);
    sc.ctx.clearRect(src.x, src.y, src.w, src.h);
    sc.ctx.setTransform(1, 0, 0, 1, 0, rollOffset);
    drawBlock(sc.ctx, item, layout, state, active.t);
    sc.ctx.setTransform(1, 0, 0, 1, 0, 0);

    const cx = layout.rect.x + layout.rect.w / 2;
    const cy = layout.rect.y + layout.rect.h / 2 + rollOffset;
    ctx.save();
    ctx.globalAlpha = state.alpha;
    if (state.blur > 0.0001) {
      (ctx as unknown as { filter: string }).filter = `blur(${(state.blur * ref).toFixed(2)}px)`;
    }
    ctx.translate(cx + state.dx * ref, cy + state.dy * ref);
    ctx.scale(state.scale, state.scale);
    ctx.translate(-cx, -cy);
    ctx.drawImage(sc.canvas as CanvasImageSource, src.x, src.y, src.w, src.h, src.x, src.y, src.w, src.h);
    ctx.restore();
    any = true;
  }
  return any;
}

/** Indexes of the words of a karaoke item being said at `t` (the ones `drawLit` draws in the highlight colour). */
function litWords(hl: NonNullable<TextItem['highlight']>, t: number): string {
  const lit: number[] = [];
  hl.words.forEach((w, i) => {
    if (t >= w.start && t < w.end) {
      lit.push(i);
    }
  });
  return lit.join(',');
}

/** A string that changes exactly when the pixels of the text layer change (to skip re-uploading identical frames). */
export function textLayerKey(width: number, height: number, texts: ActiveText[]): string {
  if (texts.length === 0) {
    return '';
  }
  return `${width}x${height}|` + texts.map((a) => {
    const state = textState(a.text.item, a.t, a.duration);
    // A text that follows an object moves on every frame; its baked path is part of the item, not of the key.
    // A karaoke item changes with every word even when its animation is at rest.
    const followed = !!a.text.item.path?.length;
    const { path: _path, ...rest } = a.text.item;
    void _path;
    // At rest, a karaoke item only changes when the lit word does.
    const hl = a.text.item.highlight;
    const still = !state.still || followed ? null : hl ? `W${litWords(hl, a.t)}` : 'S';
    return `${a.text.id}:${still ?? Math.round(a.t * 1000)}:${JSON.stringify(followed ? rest : a.text.item)}`;
  }).join('|');
}

// ---- measuring for the editor ----

let measureCtx: Ctx2D | null = null;

function measuring(): Ctx2D {
  if (!measureCtx) {
    const canvas = typeof OffscreenCanvas !== 'undefined' ? new OffscreenCanvas(16, 16) : Object.assign(document.createElement('canvas'), { width: 16, height: 16 });
    const ctx = canvas.getContext('2d') as Ctx2D | null;
    if (!ctx) {
      throw new Error('2D canvas not available');
    }
    measureCtx = ctx;
  }
  return measureCtx;
}

/** The rectangle an item occupies in a frame, as fractions of the frame (for hit-testing and the handles of the editor). */
export function measureItem(item: TextItem, width: number, height: number): Rect {
  const layout = layoutText(measuring(), item, width, height);
  return { x: layout.rect.x / width, y: layout.rect.y / height, w: layout.rect.w / width, h: layout.rect.h / height };
}

/** The position (X, Y of the item) that puts the item's block at the given nine-point slot of the safe area. */
export function slotPosition(slot: number, width: number, height: number): { x: number; y: number; align: TextItem['align'] } {
  const safe = safeRect(width, height);
  const col = slot % 3;
  const row = Math.floor(slot / 3);
  const x = col === 0 ? safe.x : col === 1 ? width / 2 : safe.x + safe.w;
  const y = row === 0 ? safe.y : row === 1 ? height / 2 : safe.y + safe.h;
  return { x: x / width, y: y / height, align: col === 0 ? 'left' : col === 1 ? 'center' : 'right' };
}
