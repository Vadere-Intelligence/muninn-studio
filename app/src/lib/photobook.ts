// The photobook layout as the server hands it over (see docs/APP_API.md, «Photobook»), and the small pure helpers the panel uses.

export type BookFamily = 'photobook' | 'booklet';

export interface BookFormatInfo {
  id: string;
  family: BookFamily;
  widthMm: number;
  heightMm: number;
  name: string;
}

export interface BookSlot {
  photoId: string;
  /** Millimetres from the top-left corner of the trim; negative or past the page where a picture bleeds. */
  x: number;
  y: number;
  w: number;
  h: number;
  dpi: number;
  bleeds: boolean;
}

export interface BookPage {
  index: number;
  kind: string;
  templateId?: string | null;
  slots: BookSlot[];
  alternatives: string[];
}

export interface BookWarning {
  kind: string;
  page: number;
  photoId?: string | null;
  value: number;
  count: number;
}

/** The layout is a value the server makes and the panel only passes back: fields it does not read stay untyped. */
export interface BookLayout {
  format: string;
  family: BookFamily;
  widthMm: number;
  heightMm: number;
  bleedMm: number;
  dpi: number;
  title: string;
  pages: BookPage[];
  warnings: BookWarning[];
  dropped: string[];
  [key: string]: unknown;
}

export interface BookOptions {
  format: string;
  minPages: number;
  maxPages: number;
  density: number;
  title?: string;
  subtitle?: string;
  cropMarks: boolean;
  imposed: boolean;
  /** Absolute path of the saved cover design (`<project>.cover.json`): the server takes the palette, fonts, hero and title from it. */
  coverPath?: string;
}

export interface BookPlan {
  layout: BookLayout;
  spreads: number[][];
  skipped: number;
}

export type BookEditOp =
  | { kind: 'template'; page: number; templateId?: string }
  | { kind: 'swap'; page: number; slot: number; page2: number; slot2: number }
  | { kind: 'remove'; photoId: string };

export const BOOKLET_FORMATS = ['booklet-cd', 'booklet-dvd', 'booklet-bluray'] as const;
export const BOOK_FORMATS = ['a4-landscape', 'a4-portrait', 'square-30', 'square-21'] as const;

/** Page limits offered first for each kind of book. */
export const DEFAULT_PAGES: Record<BookFamily, { min: number; max: number }> = {
  photobook: { min: 24, max: 60 },
  booklet: { min: 8, max: 16 },
};

export function familyOf(format: string): BookFamily {
  return (BOOKLET_FORMATS as readonly string[]).includes(format) ? 'booklet' : 'photobook';
}

/** The step the page count moves in: even for a photobook, a multiple of 4 for a booklet. */
export function pageStep(family: BookFamily): number {
  return family === 'booklet' ? 4 : 2;
}

/** The most pages a book can have; the page inputs declare it as their `max`. */
export const MAX_PAGES = 400;

/** Rounds a typed page count to what the format accepts (never below 4, never above {@link MAX_PAGES}) and keeps `min` under `max`. */
export function normalisePages(min: number, max: number, family: BookFamily): { min: number; max: number } {
  const step = pageStep(family);
  const roundUp = (n: number): number => Math.min(MAX_PAGES, Math.max(4, Math.ceil((Number.isFinite(n) ? n : 4) / step) * step));
  const lo = roundUp(min);
  const hi = Math.max(lo, roundUp(max));
  return { min: lo, max: hi };
}

/** The number typed in a page field, or null while it is empty or not a number (so nothing is committed). */
export function parsePageText(text: string): number | null {
  const trimmed = text.trim();
  if (trimmed === '') {
    return null;
  }
  const n = Number(trimmed);
  return Number.isFinite(n) ? n : null;
}

/** The page range after the person finished typing `text` in the «from» or «to» field; unreadable text leaves the range as it was. */
export function commitPageText(which: 'min' | 'max', text: string, current: { min: number; max: number }, family: BookFamily): { min: number; max: number } {
  const n = parsePageText(text);
  if (n === null) {
    return current;
  }
  return which === 'min' ? normalisePages(n, Math.max(n, current.max), family) : normalisePages(Math.min(current.min, n), n, family);
}

/** The first two pairs of an imposed booklet of `pages` pages, e.g. «12–1, 2–11» (pairs on a sheet's two sides). */
export function impositionPairs(pages: number): string {
  const n = Math.max(4, Math.ceil(pages / 4) * 4);
  return `${n}–1, 2–${n - 1}`;
}

/** What the saved file is called when the person has not typed a title. */
export function defaultFileName(title: string, projectName: string, fallback: string): string {
  return (title.trim() || projectName.trim() || fallback).replace(/[\\/:*?"<>|]+/g, ' ').trim() || fallback;
}

/** A spread's picture stays valid while nothing drawn on its pages changes: this is the key the pictures are kept under. */
export function spreadSignature(layout: BookLayout, spread: number[]): string {
  const parts = spread.map((n) => {
    const page = layout.pages[n - 1];
    const slots = (page?.slots ?? []).map((s) => `${s.photoId}@${s.x},${s.y},${s.w},${s.h}`).join(';');
    return `${n}:${page?.kind ?? ''}:${page?.templateId ?? ''}:${slots}`;
  });
  return `${layout.title}|${layout.widthMm}x${layout.heightMm}|${parts.join('|')}`;
}

/** Most previous plans kept for «Deshacer». */
export const UNDO_LIMIT = 50;

/** The stack with `plan` on top (the oldest entries fall off past the limit). */
export function pushUndo<T>(stack: readonly T[], plan: T, limit: number = UNDO_LIMIT): T[] {
  const next = [...stack, plan];
  return next.length > limit ? next.slice(next.length - limit) : next;
}

/** The plan to go back to and the stack without it, or null when there is nothing to undo. */
export function popUndo<T>(stack: readonly T[]): { plan: T; rest: T[] } | null {
  const plan = stack[stack.length - 1];
  if (plan === undefined) {
    return null;
  }
  return { plan, rest: stack.slice(0, -1) };
}

/** The spread's label: the cover or the back alone, else the two page numbers. */
export type SpreadLabel = { kind: 'cover' } | { kind: 'back' } | { kind: 'pages'; from: number; to: number };

export function spreadLabel(spread: number[]): SpreadLabel {
  if (spread.length === 1) {
    return spread[0] === 1 ? { kind: 'cover' } : { kind: 'back' };
  }
  if (spread.length === 0 || spread[0] === undefined) {
    return { kind: 'cover' };
  }
  return { kind: 'pages', from: spread[0], to: spread[spread.length - 1] ?? spread[0] };
}

/** Where a slot sits inside the picture of its spread, as percentages of the picture (the slot is cut to the trim). */
export function slotBox(slot: BookSlot, layout: Pick<BookLayout, 'widthMm' | 'heightMm'>, position: number, count: number): { left: string; top: string; width: string; height: string } {
  const x0 = Math.max(0, slot.x);
  const y0 = Math.max(0, slot.y);
  const x1 = Math.min(layout.widthMm, slot.x + slot.w);
  const y1 = Math.min(layout.heightMm, slot.y + slot.h);
  const pct = (v: number): string => `${Math.round(v * 1000) / 1000}%`;
  return {
    left: pct(((position * layout.widthMm + x0) / (layout.widthMm * count)) * 100),
    top: pct((y0 / layout.heightMm) * 100),
    width: pct(((x1 - x0) / (layout.widthMm * count)) * 100),
    height: pct(((y1 - y0) / layout.heightMm) * 100),
  };
}

export interface DpiProblem {
  page: number;
  photoId: string;
  dpi: number;
}

/** The pictures that print under the wanted density, worst first. */
export function dpiProblems(layout: BookLayout): DpiProblem[] {
  return layout.warnings
    .filter((w) => w.kind === 'dpi' && w.photoId)
    .map((w) => ({ page: w.page, photoId: w.photoId as string, dpi: w.value }))
    .sort((a, b) => a.dpi - b.dpi || a.page - b.page);
}

/** Pages of a spread whose template can change (a cover, a map or a back page cannot). */
export function changeablePages(layout: BookLayout, spread: number[]): number[] {
  return spread.filter((n) => (layout.pages[n - 1]?.alternatives.length ?? 0) > 1);
}

/** The stages the server reports while it plans, in order. */
export const PLAN_STAGES = ['stills', 'faces', 'subjects', 'layout', 'pages'] as const;

/** One overall fraction (0..0.98) across all stages instead of a bar that restarts at every stage; it never goes backwards. */
export function overallProgress(stage: string, done: number, total: number, previous = 0): number {
  const index = Math.max(0, (PLAN_STAGES as readonly string[]).indexOf(stage));
  const within = total > 0 ? Math.min(1, Math.max(0, done / total)) : 0;
  return Math.min(0.98, Math.max(previous, (index + within) / PLAN_STAGES.length, 0.02));
}
