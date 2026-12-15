/**
 * Zoom and pan of a picture inside a viewport (the big photo editor and «Borrar objetos»).
 *
 * The picture is first fitted into the viewport (scale 1 = «Ajustar»); `scale` multiplies that size and `x` / `y` move its centre away
 * from the viewport's centre, in screen pixels. Everything here is plain arithmetic so it can be tested without a browser.
 */
export interface ZoomView {
  scale: number;
  x: number;
  y: number;
}

export interface Size {
  w: number;
  h: number;
}

export const FIT_VIEW: ZoomView = { scale: 1, x: 0, y: 0 };
export const MIN_SCALE = 1;
export const MAX_SCALE = 16;
/** Zoom of one notch of the wheel (a trackpad sends many small steps, scaled by their size). */
export const WHEEL_STEP = 0.0015;

const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));

/** The picture's size at scale 1: as big as it fits in the viewport, keeping its aspect (width / height). */
export function fittedSize(viewport: Size, aspect: number): Size {
  if (viewport.w <= 0 || viewport.h <= 0 || !(aspect > 0)) {
    return { w: 0, h: 0 };
  }
  const w = Math.min(viewport.w, viewport.h * aspect);
  return { w, h: w / aspect };
}

/** Keeps the picture over the viewport: when it is bigger it cannot leave an empty band, when it is smaller it stays centred. */
export function clampView(view: ZoomView, viewport: Size, fitted: Size, maxScale = MAX_SCALE): ZoomView {
  const scale = clamp(Number.isFinite(view.scale) ? view.scale : 1, MIN_SCALE, Math.max(MIN_SCALE, maxScale));
  const limitX = Math.max(0, (fitted.w * scale - viewport.w) / 2);
  const limitY = Math.max(0, (fitted.h * scale - viewport.h) / 2);
  return { scale, x: clamp(view.x, -limitX, limitX), y: clamp(view.y, -limitY, limitY) };
}

/**
 * Zooms by `factor` keeping the point under the pointer still. `point` is in screen pixels from the viewport's centre.
 */
export function zoomAt(view: ZoomView, factor: number, point: { x: number; y: number }, viewport: Size, fitted: Size, maxScale = MAX_SCALE): ZoomView {
  const target = clamp(view.scale * factor, MIN_SCALE, Math.max(MIN_SCALE, maxScale));
  const ratio = target / view.scale;
  return clampView({ scale: target, x: point.x - (point.x - view.x) * ratio, y: point.y - (point.y - view.y) * ratio }, viewport, fitted, maxScale);
}

/** Moves the picture by a drag of `dx`, `dy` screen pixels. */
export function panBy(view: ZoomView, dx: number, dy: number, viewport: Size, fitted: Size, maxScale = MAX_SCALE): ZoomView {
  return clampView({ ...view, x: view.x + dx, y: view.y + dy }, viewport, fitted, maxScale);
}

/** The factor of a wheel event: up zooms in, down zooms out; bigger deltas (a mouse notch) zoom more than a trackpad's small ones. */
export function wheelFactor(deltaY: number, deltaMode = 0): number {
  // lines (Firefox) and pages are turned into pixels first
  const pixels = deltaMode === 1 ? deltaY * 16 : deltaMode === 2 ? deltaY * 400 : deltaY;
  return Math.exp(-clamp(pixels, -240, 240) * WHEEL_STEP);
}

/**
 * The scale of «100 %»: one pixel of the picture on one pixel of the screen. `natural` is the picture's own width in pixels,
 * `fittedWidth` its width at scale 1 in CSS pixels and `dpr` the screen's device pixel ratio.
 */
export function oneToOneScale(natural: number, fittedWidth: number, dpr = 1): number {
  if (!(natural > 0) || !(fittedWidth > 0)) {
    return 1;
  }
  return Math.max(MIN_SCALE, natural / (fittedWidth * Math.max(1, dpr)));
}

/**
 * The zoom of the «100 %» button: one pixel of the photo per pixel of the screen, or less when the picture drawn cannot be that wide (`sharp`: the big
 * editor's detail stops at 5K for the whole frame, so a portrait or a very big photo never shows all its pixels; R2-7). Past it the picture is only
 * enlarged, and the toolbar's number says how far the button really goes.
 */
export function sharpestScale(natural: number, sharp: number | undefined, fittedWidth: number, dpr = 1): number {
  return oneToOneScale(sharp !== undefined && sharp > 0 && natural > 0 ? Math.min(natural, sharp) : natural, fittedWidth, dpr);
}

/** The highest useful zoom: a few times past 100 % (to place points precisely), never less than the general limit. */
export function maxScaleFor(natural: number, fittedWidth: number, dpr = 1): number {
  return Math.max(MAX_SCALE, oneToOneScale(natural, fittedWidth, dpr) * 4);
}

/**
 * «250 %»-style number the toolbar shows: pixels of the picture per pixel of the screen, so «100 %» in the toolbar and the «100 %» button mean the
 * same (one pixel of the photo on one pixel of the screen) and «Ajustar» shows how much the photo is reduced to fit (R1-3). `oneToOne` is the
 * zoom (relative to «Ajustar») at which that happens; 1 when unknown.
 */
export function zoomPercent(scale: number, oneToOne = 1): number {
  return Math.round((scale / (oneToOne > 0 ? oneToOne : 1)) * 100);
}

/** The CSS transform of the picture's box for a view. */
export function viewTransform(view: ZoomView): string {
  return `translate(${view.x}px, ${view.y}px) scale(${view.scale})`;
}
