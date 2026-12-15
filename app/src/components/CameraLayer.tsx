import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { dragRect, zoomRect } from '@/lib/camera';
import { useT } from '@/lib/i18n';
import type { Rect } from '@/lib/types';
import { cn } from '@/lib/utils';

type Handle = 'move' | 'nw' | 'ne' | 'sw' | 'se';

interface Props {
  /** Every point of the path, in layout space (the preview's own space). */
  rects: Rect[];
  selected: number;
  onSelect: (index: number) => void;
  /** Called with the new frame of the selected point while it is dragged (not saved yet). */
  onLive?: (rect: Rect) => void;
  /** The gesture ended: save it. */
  onCommit: (rect: Rect) => void;
  /** The wheel zooms the selected frame only with the pointer on it (the big photo editor zooms the view with the wheel elsewhere). */
  wheelOnFrame?: boolean;
}

const pct = (r: Rect): React.CSSProperties => ({ left: `${r.x * 100}%`, top: `${r.y * 100}%`, width: `${r.w * 100}%`, height: `${r.h * 100}%` });

/**
 * Direct editing of a camera path over the preview, which shows the whole picture while this is on: the selected point is a frame you drag,
 * stretch from its corners or zoom with the wheel; the other points are dashed frames you can click, and a line joins them in order.
 */
export function CameraLayer({ rects, selected, onSelect, onLive, onCommit, wheelOnFrame = false }: Props): React.JSX.Element | null {
  const { t } = useT();
  const wrap = useRef<HTMLDivElement>(null);
  const frame = useRef<HTMLDivElement>(null);
  const onFrameOnly = useRef(wheelOnFrame);
  onFrameOnly.current = wheelOnFrame;
  const act = useRef<{ handle: Handle; x: number; y: number; start: Rect } | null>(null);
  const [draft, setDraft] = useState<Rect | null>(null);
  const draftRef = useRef<Rect | null>(null);
  const wheelTimer = useRef<number | null>(null);
  const latest = useRef({ rects, selected, onCommit, onLive });
  latest.current = { rects, selected, onCommit, onLive };

  // The wheel zooms the selected frame. React attaches wheel listeners as passive, so this one is native to be able to stop the page from scrolling.
  useEffect(() => {
    const el = wrap.current;
    if (!el) {
      return;
    }
    const onWheel = (e: WheelEvent): void => {
      if (onFrameOnly.current && !(e.target instanceof Node && frame.current?.contains(e.target))) {
        return;
      }
      e.preventDefault();
      const { rects: list, selected: index } = latest.current;
      const base = draftRef.current ?? list[index];
      if (!base) {
        return;
      }
      const next = zoomRect(base, Math.exp(-e.deltaY * 0.0015));
      draftRef.current = next;
      setDraft(next);
      latest.current.onLive?.(next);
      if (wheelTimer.current !== null) {
        window.clearTimeout(wheelTimer.current);
      }
      wheelTimer.current = window.setTimeout(() => {
        wheelTimer.current = null;
        const done = draftRef.current;
        draftRef.current = null;
        setDraft(null);
        if (done) {
          latest.current.onCommit(done);
        }
      }, 250);
    };
    // On the whole preview, not only on the frame (this layer lets the clicks through to the picture).
    const target = el.parentElement ?? el;
    target.addEventListener('wheel', onWheel, { passive: false });
    return () => target.removeEventListener('wheel', onWheel);
  }, []);

  const current = rects[selected];
  if (!current) {
    return null;
  }
  const active = draft ?? current;

  const begin = (handle: Handle) => (e: React.PointerEvent): void => {
    e.stopPropagation();
    e.currentTarget.setPointerCapture(e.pointerId);
    act.current = { handle, x: e.clientX, y: e.clientY, start: active };
  };
  const move = (e: React.PointerEvent): void => {
    const a = act.current;
    const box = wrap.current?.getBoundingClientRect();
    if (!a || !box) {
      return;
    }
    const rect = dragRect(a.start, a.handle, (e.clientX - a.x) / box.width, (e.clientY - a.y) / box.height);
    draftRef.current = rect;
    setDraft(rect);
    onLive?.(rect);
  };
  const end = (): void => {
    const done = draftRef.current;
    if (act.current && done) {
      onCommit(done);
    }
    act.current = null;
    draftRef.current = null;
    setDraft(null);
  };

  // the box this is in scales with the photo (up to its real 100 %): the marks keep their size on the screen
  const steady: React.CSSProperties = { transform: 'scale(calc(1 / var(--zoom, 1)))' };
  const badge: React.CSSProperties = { ...steady, transformOrigin: '0 0', left: 'calc(4px / var(--zoom, 1))', top: 'calc(4px / var(--zoom, 1))' };
  const corner = 'pointer-events-auto absolute size-4 rounded-sm border-2 border-accent bg-background';
  const centres = rects.map((r, i) => (i === selected ? active : r)).map((r) => ({ x: (r.x + r.w / 2) * 100, y: (r.y + r.h / 2) * 100 }));

  return (
    <div ref={wrap} data-testid="camera-layer" className="pointer-events-none absolute inset-0 z-10 touch-none select-none overflow-hidden rounded-2xl" onPointerMove={move} onPointerUp={end} onPointerCancel={end}>
      <div className="absolute inset-0 bg-black/55" style={{ clipPath: `polygon(0 0, 100% 0, 100% 100%, 0 100%, 0 0, ${active.x * 100}% ${active.y * 100}%, ${active.x * 100}% ${(active.y + active.h) * 100}%, ${(active.x + active.w) * 100}% ${(active.y + active.h) * 100}%, ${(active.x + active.w) * 100}% ${active.y * 100}%, ${active.x * 100}% ${active.y * 100}%)` }} />
      <svg className="absolute inset-0 size-full" viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true">
        <polyline points={centres.map((c) => `${c.x},${c.y}`).join(' ')} fill="none" stroke="white" strokeOpacity="0.7" strokeWidth="1.5" strokeDasharray="3 3" vectorEffect="non-scaling-stroke" />
      </svg>
      {rects.map((r, i) =>
        i === selected ? null : (
          <button
            key={i}
            type="button"
            aria-label={t('editor.camera.goToPoint', { n: i + 1 })}
            onClick={() => onSelect(i)}
            className="pointer-events-auto absolute rounded-sm border border-dashed border-white/80 bg-transparent transition-colors hover:border-accent hover:bg-white/10"
            style={{ ...pct(r), borderWidth: 'calc(1px / var(--zoom, 1))' }}
          >
            <span style={badge} className="absolute grid size-5 place-items-center rounded-full bg-black/70 text-[11px] font-semibold text-white">{i + 1}</span>
          </button>
        ),
      )}
      <div ref={frame} data-testid="camera-frame" className="pointer-events-auto absolute cursor-move rounded-sm border-2 border-accent" style={{ ...pct(active), borderWidth: 'calc(2px / var(--zoom, 1))' }} onPointerDown={begin('move')} role="presentation">
        <span style={badge} className="absolute grid size-5 place-items-center rounded-full bg-accent text-[11px] font-semibold text-accent-foreground">{selected + 1}</span>
        <span style={steady} className={cn(corner, '-left-2 -top-2 cursor-nwse-resize')} onPointerDown={begin('nw')} />
        <span style={steady} className={cn(corner, '-right-2 -top-2 cursor-nesw-resize')} onPointerDown={begin('ne')} />
        <span style={steady} className={cn(corner, '-bottom-2 -left-2 cursor-nesw-resize')} onPointerDown={begin('sw')} />
        <span style={steady} className={cn(corner, '-bottom-2 -right-2 cursor-nwse-resize')} onPointerDown={begin('se')} />
      </div>
    </div>
  );
}
