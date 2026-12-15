import * as React from 'react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { isTyping } from '@/lib/keys';
import { clampView, FIT_VIEW, fittedSize, maxScaleFor, oneToOneScale, panBy, sharpestScale, wheelFactor, zoomAt, type Size, type ZoomView } from '@/lib/zoomPan';

export interface ZoomPan {
  /** Put on the viewport (the box the picture moves inside). */
  viewportRef: React.RefObject<HTMLDivElement | null>;
  view: ZoomView;
  /** The picture's size at «Ajustar», in CSS pixels. */
  fitted: Size;
  /** `translate(...) scale(...)` for the picture's box, centred in the viewport. */
  transform: string;
  /** A drag is moving the picture, or Space is held over it: the cursor shows a hand. */
  grabbing: boolean;
  spaceHeld: boolean;
  fit: () => void;
  oneToOne: () => void;
  zoomBy: (factor: number) => void;
  /** The scale «100 %» stands for (one pixel of the picture on one pixel of the screen). */
  oneToOneAt: number;
  /** The scale the «100 %» button goes to: `oneToOneAt`, or less when the picture drawn cannot show every pixel (`sharpWidth`). */
  sharpestAt: number;
}

interface Options {
  /** Width over height of the picture. */
  aspect: number;
  /** The picture's width in pixels, for «100 %». */
  naturalWidth: number;
  /** The widest the picture can be drawn at, when less than `naturalWidth` is possible: the «100 %» button stops there. */
  sharpWidth?: number;
  enabled?: boolean;
  /** A plain drag with the left button moves the picture (the big editor); otherwise only Space + drag and the middle button do. */
  plainDrag?: boolean;
  /** A new value puts the view back to «Ajustar» (another photo). */
  resetKey?: unknown;
}

/** A plain drag starting here moves the picture: the viewport, the picture (canvas or img) or anything marked `data-pan-surface`. */
function isPanSurface(target: EventTarget | null, viewport: HTMLElement): boolean {
  if (!(target instanceof Element)) {
    return false;
  }
  return target === viewport || target.tagName === 'CANVAS' || target.tagName === 'IMG' || target.hasAttribute('data-pan-surface');
}

/**
 * Zoom and pan of a picture inside a viewport: the wheel zooms where the pointer is, a drag (Space + drag, the middle button, or a plain
 * drag when `plainDrag`) moves it, and `fit` / `oneToOne` are the «Ajustar» and «100 %» buttons. The arithmetic is in `lib/zoomPan`.
 */
export function useZoomPan({ aspect, naturalWidth, sharpWidth, enabled = true, plainDrag = false, resetKey }: Options): ZoomPan {
  const viewportRef = useRef<HTMLDivElement>(null);
  const [viewport, setViewport] = useState<Size>({ w: 0, h: 0 });
  const [view, setView] = useState<ZoomView>(FIT_VIEW);
  const [grabbing, setGrabbing] = useState(false);
  const [spaceHeld, setSpaceHeld] = useState(false);
  const fitted = fittedSize(viewport, aspect);
  const dpr = typeof window === 'undefined' ? 1 : window.devicePixelRatio || 1;
  const maxScale = maxScaleFor(naturalWidth, fitted.w, dpr);
  const oneToOneAt = oneToOneScale(naturalWidth, fitted.w, dpr);
  const sharpestAt = sharpestScale(naturalWidth, sharpWidth, fitted.w, dpr);
  const latest = useRef({ view, viewport, fitted, maxScale, enabled, plainDrag, spaceHeld });
  latest.current = { view, viewport, fitted, maxScale, enabled, plainDrag, spaceHeld };
  const hovering = useRef(false);
  // In a dialog the viewport appears a render after the component that asks for it: measured only once at the start, it was not there yet and the
  // picture had no size (the dialog stayed black) nor wheel.
  const [box, setBox] = useState<HTMLDivElement | null>(null);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => setBox(viewportRef.current));

  useEffect(() => {
    setView(FIT_VIEW);
  }, [resetKey, aspect]);

  // the viewport's size (the window, the side panel)
  useEffect(() => {
    const el = box;
    if (!el || !enabled) {
      return;
    }
    const measure = (): void => setViewport({ w: el.clientWidth, h: el.clientHeight });
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    measure();
    return () => ro.disconnect();
  }, [enabled, box]);

  // a smaller window may leave the picture off to one side: keep it in
  useEffect(() => {
    setView((v) => clampView(v, viewport, fitted, maxScale));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [viewport.w, viewport.h, fitted.w, fitted.h, maxScale]);

  const centreOf = (clientX: number, clientY: number): { x: number; y: number } => {
    const r = viewportRef.current?.getBoundingClientRect();
    return r ? { x: clientX - r.left - r.width / 2, y: clientY - r.top - r.height / 2 } : { x: 0, y: 0 };
  };

  // Wheel and the gestures: native listeners, so the wheel can stop the page from scrolling and Space + drag can win over what is under the pointer.
  useEffect(() => {
    const el = box;
    if (!el || !enabled) {
      return;
    }
    const onWheel = (e: WheelEvent): void => {
      if (e.defaultPrevented) {
        // a layer over the picture used it (the camera frame zooms itself)
        return;
      }
      e.preventDefault();
      const s = latest.current;
      setView(zoomAt(s.view, wheelFactor(e.deltaY, e.deltaMode), centreOf(e.clientX, e.clientY), s.viewport, s.fitted, s.maxScale));
    };
    let drag: { id: number; x: number; y: number } | null = null;
    const start = (e: PointerEvent): void => {
      drag = { id: e.pointerId, x: e.clientX, y: e.clientY };
      el.setPointerCapture?.(e.pointerId);
      setGrabbing(true);
    };
    const onDownCapture = (e: PointerEvent): void => {
      if (e.button === 1 || (e.button === 0 && latest.current.spaceHeld)) {
        e.preventDefault();
        e.stopPropagation();
        start(e);
      }
    };
    const onDown = (e: PointerEvent): void => {
      // only on the picture itself: the frames, handles and buttons over it keep their own drags (React's stopPropagation comes too late here)
      if (!drag && e.button === 0 && latest.current.plainDrag && !e.defaultPrevented && isPanSurface(e.target, el)) {
        start(e);
      }
    };
    const onMove = (e: PointerEvent): void => {
      if (!drag || e.pointerId !== drag.id) {
        return;
      }
      const dx = e.clientX - drag.x;
      const dy = e.clientY - drag.y;
      drag = { ...drag, x: e.clientX, y: e.clientY };
      const s = latest.current;
      setView((v) => panBy(v, dx, dy, s.viewport, s.fitted, s.maxScale));
    };
    const onUp = (e: PointerEvent): void => {
      if (drag && e.pointerId === drag.id) {
        drag = null;
        setGrabbing(false);
      }
    };
    // the middle button would start the browser's auto-scroll
    const onAux = (e: MouseEvent): void => {
      if (e.button === 1) {
        e.preventDefault();
      }
    };
    const onEnter = (): void => {
      hovering.current = true;
    };
    const onLeave = (): void => {
      hovering.current = false;
    };
    el.addEventListener('wheel', onWheel, { passive: false });
    el.addEventListener('pointerdown', onDownCapture, true);
    el.addEventListener('pointerdown', onDown);
    el.addEventListener('pointermove', onMove);
    el.addEventListener('pointerup', onUp);
    el.addEventListener('pointercancel', onUp);
    el.addEventListener('mousedown', onAux);
    el.addEventListener('pointerenter', onEnter);
    el.addEventListener('pointerleave', onLeave);
    return () => {
      el.removeEventListener('wheel', onWheel);
      el.removeEventListener('pointerdown', onDownCapture, true);
      el.removeEventListener('pointerdown', onDown);
      el.removeEventListener('pointermove', onMove);
      el.removeEventListener('pointerup', onUp);
      el.removeEventListener('pointercancel', onUp);
      el.removeEventListener('mousedown', onAux);
      el.removeEventListener('pointerenter', onEnter);
      el.removeEventListener('pointerleave', onLeave);
      setGrabbing(false);
    };
  }, [enabled, box]);

  // Space held with the pointer over the picture turns drags into moving it (as in photo editors). Elsewhere Space keeps its own job.
  useEffect(() => {
    if (!enabled) {
      return;
    }
    const down = (e: KeyboardEvent): void => {
      if (e.key !== ' ' || !hovering.current || isTyping(e.target instanceof HTMLElement ? e.target : null)) {
        return;
      }
      e.preventDefault();
      if (!e.repeat) {
        setSpaceHeld(true);
      }
    };
    const up = (e: KeyboardEvent): void => {
      if (e.key === ' ') {
        setSpaceHeld(false);
      }
    };
    const blur = (): void => setSpaceHeld(false);
    window.addEventListener('keydown', down, true);
    window.addEventListener('keyup', up, true);
    window.addEventListener('blur', blur);
    return () => {
      window.removeEventListener('keydown', down, true);
      window.removeEventListener('keyup', up, true);
      window.removeEventListener('blur', blur);
      setSpaceHeld(false);
    };
  }, [enabled]);

  const fit = useCallback(() => setView(FIT_VIEW), []);
  const oneToOne = useCallback(() => {
    const s = latest.current;
    setView(clampView({ scale: sharpestAt, x: s.view.x * (sharpestAt / s.view.scale), y: s.view.y * (sharpestAt / s.view.scale) }, s.viewport, s.fitted, s.maxScale));
  }, [sharpestAt]);
  const zoomBy = useCallback((factor: number) => {
    const s = latest.current;
    setView(zoomAt(s.view, factor, { x: 0, y: 0 }, s.viewport, s.fitted, s.maxScale));
  }, []);

  const shown = enabled ? view : FIT_VIEW;
  return {
    viewportRef,
    view: shown,
    fitted,
    transform: `translate(${shown.x}px, ${shown.y}px) scale(${shown.scale})`,
    grabbing,
    spaceHeld,
    fit,
    oneToOne,
    zoomBy,
    oneToOneAt,
    sharpestAt,
  };
}
