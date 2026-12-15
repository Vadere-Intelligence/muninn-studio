import type { Rect } from 'muninn-renderer';

/**
 * Puts a canvas that holds a part of the frame where that part goes in the box of the frame, or over all of it. The part is as many CSS pixels as it
 * has and is brought to its size with a transform: sizes and places are rounded to 1/64 of a pixel, and the zoom of the box would make that visible.
 */
export function placePart(canvas: HTMLCanvasElement, part: Rect | null): void {
  const { style } = canvas;
  const box = canvas.parentElement;
  if (!part || !box || (part.w >= 1 && part.h >= 1)) {
    style.width = style.height = style.transform = style.transformOrigin = '';
    return;
  }
  // without the transforms of the box; a fraction of a pixel counts here
  const size = getComputedStyle(box);
  const w = parseFloat(size.width);
  const h = parseFloat(size.height);
  style.width = `${canvas.width}px`;
  style.height = `${canvas.height}px`;
  style.transformOrigin = '0 0';
  style.transform = `translate(${part.x * w}px, ${part.y * h}px) scale(${(part.w * w) / canvas.width}, ${(part.h * h) / canvas.height})`;
}
