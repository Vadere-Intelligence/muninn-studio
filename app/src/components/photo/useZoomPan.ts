import * as React from 'react';
import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react';
import { isTyping } from '@/lib/keys';
import { clampView, FIT_VIEW, fittedSize, maxScaleFor, oneToOneScale, panBy, sharpestScale, viewTransform, wheelFactor, zoomAt, type Size, type ZoomView } from '@/lib/zoomPan';

/** Where the picture is now. It changes with every step of the wheel and of a drag, so it lives outside React: only who draws it listens. */
export interface ZoomState {
  view: ZoomView;
  viewport: Size;
  /** The picture's size at «Ajustar», in CSS pixels. */
  fitted: Size;
}

export interface ZoomStore {
  get(): ZoomState;
  subscribe(listener: () => void): () => void;
}

export interface ZoomPan {
  /** Put on the viewport (the box the picture moves inside). Its `data-pan` says what the pointer does there: `grabbing`, `space` (held), `zoomed` or nothing. */
  viewportRef: React.RefObject<HTMLDivElement | null>;
  /** Put on the picture's box, centred in the viewport: it is moved and scaled without drawing the component again. `--zoom` in it is the scale. */
  contentRef: React.RefObject<HTMLDivElement | null>;
  /** The picture's size at «Ajustar», in CSS pixels. */
  fitted: Size;
  /** The place of the picture's box in the viewport: centred, on a whole pixel (the browser rounds it anyway, and the sharp pixels would miss theirs). */
  boxStyle: React.CSSProperties;
  store: ZoomStore;
  fit: () => void;
  oneToOne: () => void;
  zoomBy: (factor: number) => void;
  /** Moves the picture by less than a pixel (to put its pixels on those of the screen). */
  nudge: (dx: number, dy: number) => void;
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

/** The state of one viewport and the two boxes that show it. */
class LiveZoom implements ZoomStore {
  spaceHeld = false;
  private grabbing = false;
  private enabled = true;
  private viewportEl: HTMLElement | null = null;
  private contentEl: HTMLElement | null = null;
  private state: ZoomState = { view: FIT_VIEW, viewport: { w: 0, h: 0 }, fitted: { w: 0, h: 0 } };
  private readonly listeners = new Set<() => void>();

  readonly get = (): ZoomState => this.state;

  readonly subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => void this.listeners.delete(listener);
  };

  readonly setView = (next: ZoomView | ((v: ZoomView) => ZoomView)): void => {
    const view = typeof next === 'function' ? next(this.state.view) : next;
    const old = this.state.view;
    if (view.scale !== old.scale || view.x !== old.x || view.y !== old.y) {
      this.state = { ...this.state, view };
      this.show();
      this.listeners.forEach((l) => l());
    }
  };

  readonly setGrabbing = (on: boolean): void => {
    this.grabbing = on;
    this.show();
  };

  readonly setSpaceHeld = (on: boolean): void => {
    this.spaceHeld = on;
    this.show();
  };

  place(viewportEl: HTMLElement | null, contentEl: HTMLElement | null, enabled: boolean, viewport: Size, fitted: Size): void {
    if (this.contentEl && this.contentEl !== contentEl) {
      this.contentEl.style.transform = '';
    }
    this.viewportEl = viewportEl;
    this.contentEl = contentEl;
    this.enabled = enabled;
    const s = this.state;
    const changed = s.viewport.w !== viewport.w || s.viewport.h !== viewport.h || s.fitted.w !== fitted.w || s.fitted.h !== fitted.h;
    if (changed) {
      this.state = { ...s, viewport, fitted };
    }
    this.show();
    if (changed) {
      this.listeners.forEach((l) => l());
    }
  }

  private show(): void {
    const { view } = this.state;
    if (this.contentEl) {
      const transform = this.enabled ? viewTransform(view) : '';
      if (this.contentEl.style.transform !== transform) {
        this.contentEl.style.transform = transform;
      }
      this.contentEl.style.setProperty('--zoom', String(this.enabled ? view.scale : 1));
    }
    if (this.viewportEl) {
      const pan = !this.enabled ? '' : this.grabbing ? 'grabbing' : this.spaceHeld ? 'space' : view.scale > 1 ? 'zoomed' : '';
      if (this.viewportEl.dataset.pan !== pan) {
        this.viewportEl.dataset.pan = pan;
      }
    }
  }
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
  const contentRef = useRef<HTMLDivElement>(null);
  const [live] = useState(() => new LiveZoom());
  const fitted = fittedSize(viewport, aspect);
  const dpr = typeof window === 'undefined' ? 1 : window.devicePixelRatio || 1;
  const maxScale = maxScaleFor(naturalWidth, fitted.w, dpr);
  const oneToOneAt = oneToOneScale(naturalWidth, fitted.w, dpr);
  const sharpestAt = sharpestScale(naturalWidth, sharpWidth, fitted.w, dpr);
  const latest = useRef({ viewport, fitted, maxScale, enabled, plainDrag });
  latest.current = { viewport, fitted, maxScale, enabled, plainDrag };
  const { setView, setGrabbing, setSpaceHeld } = live;
  // after every draw: the boxes may be new, and their size may have changed
  useLayoutEffect(() => live.place(viewportRef.current, contentRef.current, enabled, viewport, fitted));
  const hovering = useRef(false);
  // In a dialog the viewport appears a render after the component that asks for it: measured only once at the start, it was not there yet and the
  // picture had no size (the dialog stayed black) nor wheel.
  const [box, setBox] = useState<HTMLDivElement | null>(null);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => setBox(viewportRef.current));

  useEffect(() => {
    setView(FIT_VIEW);
  }, [resetKey, aspect, setView]);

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
      setView((v) => zoomAt(v, wheelFactor(e.deltaY, e.deltaMode), centreOf(e.clientX, e.clientY), s.viewport, s.fitted, s.maxScale));
    };
    let drag: { id: number; x: number; y: number } | null = null;
    const start = (e: PointerEvent): void => {
      drag = { id: e.pointerId, x: e.clientX, y: e.clientY };
      el.setPointerCapture?.(e.pointerId);
      setGrabbing(true);
    };
    const onDownCapture = (e: PointerEvent): void => {
      if (e.button === 1 || (e.button === 0 && live.spaceHeld)) {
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

  const fit = useCallback(() => setView(FIT_VIEW), [setView]);
  const oneToOne = useCallback(() => {
    const s = latest.current;
    setView((v) => clampView({ scale: sharpestAt, x: v.x * (sharpestAt / v.scale), y: v.y * (sharpestAt / v.scale) }, s.viewport, s.fitted, s.maxScale));
  }, [sharpestAt, setView]);
  const nudge = useCallback((dx: number, dy: number) => setView((v) => ({ ...v, x: v.x + dx, y: v.y + dy })), [setView]);
  const zoomBy = useCallback((factor: number) => {
    const s = latest.current;
    setView((v) => zoomAt(v, factor, { x: 0, y: 0 }, s.viewport, s.fitted, s.maxScale));
  }, [setView]);

  const boxStyle: React.CSSProperties = { position: 'absolute', left: Math.round((viewport.w - fitted.w) / 2), top: Math.round((viewport.h - fitted.h) / 2), width: fitted.w, height: fitted.h, transformOrigin: 'center' };
  return { viewportRef, contentRef, fitted, boxStyle, store: live, fit, oneToOne, zoomBy, nudge, oneToOneAt, sharpestAt };
}
