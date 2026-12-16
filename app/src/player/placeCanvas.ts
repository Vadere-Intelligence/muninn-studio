import type { Rect } from 'muninn-renderer';
import type { ZoomState } from '@/components/photo/useZoomPan';
import { viewTransform } from '@/lib/zoomPan';

/**
 * Puts a canvas that holds a part of the frame (or all of it) where the zoom says, inside a box of the size of the frame that does not scale. At rest
 * the part has as many pixels as it takes on the screen, and it goes on whole pixels with no scale at all: the browser then shows it as it was drawn.
 * (Inside a box that scales, Chromium gathers it with the layers under it in a picture of another size, and the finest detail is lost.)
 */
export function placeCanvas(canvas: HTMLCanvasElement, part: Rect | null, zoom: ZoomState | null, dpr = window.devicePixelRatio || 1): void {
  const { style } = canvas;
  if (!zoom || !part) {
    style.width = style.height = style.transformOrigin = '';
    style.transform = zoom ? viewTransform(zoom.view) : '';
    return;
  }
  const { view, fitted } = zoom;
  const w = fitted.w * view.scale;
  const h = fitted.h * view.scale;
  let x = fitted.w / 2 + view.x - w / 2 + part.x * w;
  let y = fitted.h / 2 + view.y - h / 2 + part.y * h;
  let kx = (part.w * w * dpr) / canvas.width;
  let ky = (part.h * h * dpr) / canvas.height;
  if (Math.abs(kx - 1) < 5e-4 && Math.abs(ky - 1) < 5e-4) {
    kx = ky = 1;
    const box = canvas.parentElement?.getBoundingClientRect();
    if (box) {
      x = Math.round((box.left + x) * dpr) / dpr - box.left;
      y = Math.round((box.top + y) * dpr) / dpr - box.top;
    }
  }
  style.width = `${canvas.width / dpr}px`;
  style.height = `${canvas.height / dpr}px`;
  style.transformOrigin = '0 0';
  style.transform = `translate(${x}px, ${y}px) scale(${kx}, ${ky})`;
}

/** The same for a canvas inside the box that scales with the picture (the dialogs): its place is a share of the box. */
export function placeInside(canvas: HTMLCanvasElement, part: Rect, box: { w: number; h: number }): void {
  const { style } = canvas;
  style.width = `${canvas.width}px`;
  style.height = `${canvas.height}px`;
  style.transformOrigin = '0 0';
  style.transform = `translate(${part.x * box.w}px, ${part.y * box.h}px) scale(${(part.w * box.w) / canvas.width}, ${(part.h * box.h) / canvas.height})`;
}
