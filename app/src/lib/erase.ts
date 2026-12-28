// Rules of «Borrar objetos» that need no window: how a finished selection becomes a removal of the photo.
import type { EraseOp, ErasePoint, EraseStroke } from 'muninn-renderer';
import type { PersonPrompt } from '@/components/inspector/erasePeople';

/** Share of the photo above which a removal rarely looks natural (same threshold as the server's `ErasePolicy.BigMask`). */
export const BIG_MASK = 0.35;
export const DEFAULT_GROW = 6;

export type Quality = 'standard' | 'high';

/** What is chosen to be removed: clicks, a box, brush strokes and whole people. */
export interface EraseSelection {
  points: ErasePoint[];
  box: { x: number; y: number; w: number; h: number } | null;
  strokes: EraseStroke[];
  /** Whole people chosen with the "Personas" tool. */
  people?: PersonPrompt[];
}

export function newRemovalId(): string {
  return Math.random().toString(36).slice(2, 10);
}

/** The removal that a finished selection becomes (mask for the export, clicks and strokes to reopen it). */
export function buildOp(sel: EraseSelection, reply: { width: number; height: number; mask: string }, grow: number, quality: Quality = 'standard', seed = 0): EraseOp {
  return {
    id: newRemovalId(),
    maskWidth: reply.width,
    maskHeight: reply.height,
    mask: reply.mask,
    grow: grow === DEFAULT_GROW ? null : grow,
    points: sel.points.length > 0 ? sel.points : null,
    box: sel.box,
    strokes: sel.strokes.length > 0 ? sel.strokes : null,
    quality: quality === 'high' ? 'high' : null,
    seed: quality === 'high' ? seed : null,
  };
}
