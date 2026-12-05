import * as React from 'react';
import { useMemo, useRef, useState } from 'react';
import { withTrackedPosition, type PlanOverlay } from 'muninn-renderer';
import { useT } from '@/lib/i18n';
import { boxFractions, overlayLabel, snapCentre, type OverlayItem } from '@/lib/overlay';
import { offsetFor, shiftPath } from '@/lib/track';
import { cn } from '@/lib/utils';

interface Props {
  overlays: PlanOverlay[];
  frame: { width: number; height: number };
  fps: number;
  time: number;
  selectedId: string | null;
  /** The end of a movement is being edited instead of where the overlay starts. */
  editingEnd: boolean;
  onSelect: (id: string | null) => void;
  onLive: (id: string, change: Partial<OverlayItem>) => void;
  onCommit: (id: string, change: Partial<OverlayItem>) => void;
}

type Drag = {
  id: string;
  kind: 'move' | 'resize' | 'rotate';
  startX: number;
  startY: number;
  item: OverlayItem;
  /** Box centre on screen, in CSS pixels. */
  centre: { x: number; y: number };
  startDistance: number;
  moved: boolean;
};

const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));

/** The fields a gesture writes: the placement itself, or the end of the movement when that is what is being edited. */
function writeFields(item: OverlayItem, end: boolean, values: { x?: number; y?: number; width?: number; rotation?: number }): Partial<OverlayItem> {
  if (!end) {
    return values;
  }
  return { motion: { easing: 'ease-in-out', ...(item.motion ?? {}), x: values.x ?? item.motion?.x ?? item.x, y: values.y ?? item.motion?.y ?? item.y, width: values.width ?? item.motion?.width ?? item.width, rotation: values.rotation ?? item.motion?.rotation ?? item.rotation } };
}

/**
 * Direct editing over the preview for pictures, videos and stickers: a frame you can click (select), drag (move, with snapping to the centre, the
 * thirds and the safe area), stretch from the corner (size) and turn from the knob on top (rotation).
 */
export function OverlayLayer({ overlays, frame, fps, time, selectedId, editingEnd, onSelect, onLive, onCommit }: Props): React.JSX.Element | null {
  const { t } = useT();
  const frameNow = Math.floor(time * fps);
  const active = useMemo(() => overlays.filter((o) => o.item.kind !== 'particles' && frameNow >= o.startFrame && frameNow < o.startFrame + o.frames), [overlays, frameNow]);
  const wrap = useRef<HTMLDivElement>(null);
  const drag = useRef<Drag | null>(null);
  const [guide, setGuide] = useState<{ x?: number; y?: number } | null>(null);
  const [, setTick] = useState(0);

  if (active.length === 0) {
    return null;
  }

  /** The overlay as it is on screen right now: one that follows an object sits where the object is. */
  const posed = (o: PlanOverlay): OverlayItem => withTrackedPosition(o.item, time - o.startFrame / fps);

  const begin = (e: React.PointerEvent, o: PlanOverlay, kind: Drag['kind']): void => {
    e.stopPropagation();
    (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
    const rect = wrap.current?.getBoundingClientRect();
    if (!rect) {
      return;
    }
    const b = boxFractions(posed(o), frame, editingEnd);
    const centre = { x: rect.left + b.cx * rect.width, y: rect.top + b.cy * rect.height };
    drag.current = { id: o.id, kind, startX: e.clientX, startY: e.clientY, item: posed(o), centre, startDistance: Math.max(8, Math.hypot(e.clientX - centre.x, e.clientY - centre.y)), moved: false };
    if (selectedId !== o.id) {
      onSelect(o.id);
    }
  };

  const move = (e: React.PointerEvent): void => {
    const d = drag.current;
    const rect = wrap.current?.getBoundingClientRect();
    if (!d || !rect) {
      return;
    }
    const dx = (e.clientX - d.startX) / rect.width;
    const dy = (e.clientY - d.startY) / rect.height;
    if (Math.abs(dx) + Math.abs(dy) > 0.004) {
      d.moved = true;
    }
    if (!d.moved) {
      return;
    }
    const b = boxFractions(d.item, frame, editingEnd);
    if (d.kind === 'move') {
      const s = snapCentre(clamp(b.cx + dx, 0.02, 0.98), clamp(b.cy + dy, 0.02, 0.98), b.w / 2, b.h / 2, frame);
      setGuide({ x: s.guideX, y: s.guideY });
      if (d.item.track && d.item.path?.length && !editingEnd) {
        // It follows an object: dragging changes how far from the object it sits, not where the object is.
        const next = offsetFor(d.item.track, { x: b.cx, y: b.cy }, s.x, s.y);
        onLive(d.id, { track: next, path: shiftPath(d.item.path, next.offsetX - d.item.track.offsetX, next.offsetY - d.item.track.offsetY) });
      } else {
        onLive(d.id, writeFields(d.item, editingEnd, { x: s.x, y: s.y }));
      }
    } else if (d.kind === 'resize') {
      const factor = Math.hypot(e.clientX - d.centre.x, e.clientY - d.centre.y) / d.startDistance;
      const base = editingEnd ? (d.item.motion?.width ?? d.item.width) : d.item.width;
      onLive(d.id, writeFields(d.item, editingEnd, { width: clamp(base * factor, 0.03, 1.2) }));
    } else {
      const flip = boxFractions(d.item, frame, editingEnd).cy - boxFractions(d.item, frame, editingEnd).h / 2 < 0.1 ? 180 : 0;
      let deg = (Math.atan2(e.clientY - d.centre.y, e.clientX - d.centre.x) * 180) / Math.PI + 90 + flip;
      deg = ((deg + 540) % 360) - 180;
      const snapped = Math.round(deg / 45) * 45;
      if (Math.abs(deg - snapped) < 4) {
        deg = snapped;
      }
      onLive(d.id, writeFields(d.item, editingEnd, { rotation: Math.round(deg * 10) / 10 }));
    }
    setTick((n) => n + 1);
  };

  const end = (_e: React.PointerEvent, o: PlanOverlay): void => {
    const d = drag.current;
    drag.current = null;
    setGuide(null);
    if (!d || !d.moved) {
      return;
    }
    const current = overlays.find((x) => x.id === d.id)?.item;
    if (!current) {
      return;
    }
    onCommit(d.id, editingEnd ? { motion: current.motion } : current.track && current.path?.length ? { track: current.track, width: current.width, rotation: current.rotation } : { x: current.x, y: current.y, width: current.width, rotation: current.rotation });
    void o;
  };

  return (
    <div ref={wrap} className="pointer-events-none absolute inset-0" aria-label={t('overlay.layer.label')}>
      {guide?.x !== undefined ? <div className="absolute inset-y-0 w-px bg-accent/70" style={{ left: `${guide.x * 100}%` }} /> : null}
      {guide?.y !== undefined ? <div className="absolute inset-x-0 h-px bg-accent/70" style={{ top: `${guide.y * 100}%` }} /> : null}
      {active.map((o) => {
        const b = boxFractions(posed(o), frame, selectedId === o.id && editingEnd);
        const selected = selectedId === o.id;
        // Near the top edge the knob goes below the box so it stays within reach.
        const knobBelow = b.cy - b.h / 2 < 0.1;
        return (
          <div
            key={o.id}
            role="button"
            tabIndex={0}
            aria-label={selected ? t('overlay.layer.selected', { name: overlayLabel(o.item) }) : overlayLabel(o.item)}
            className={cn(
              'pointer-events-auto absolute touch-none transition-[box-shadow] duration-100',
              selected ? 'cursor-move shadow-[0_0_0_1.5px_var(--accent)]' : 'cursor-pointer hover:shadow-[0_0_0_1px_color-mix(in_srgb,var(--accent)_70%,transparent)]',
            )}
            style={{
              left: `${b.cx * 100}%`,
              top: `${b.cy * 100}%`,
              width: `${b.w * 100}%`,
              height: `${b.h * 100}%`,
              transform: `translate(-50%, -50%) rotate(${b.rot}deg)`,
            }}
            onPointerDown={(e) => begin(e, o, 'move')}
            onPointerMove={move}
            onPointerUp={(e) => end(e, o)}
            onClick={(e) => e.stopPropagation()}
          >
            {selected ? (
              <>
                <span
                  role="slider"
                  aria-label={t('overlay.layer.resize')}
                  aria-valuenow={Math.round(o.item.width * 100)}
                  onPointerDown={(e) => begin(e, o, 'resize')}
                  onPointerMove={move}
                  onPointerUp={(e) => end(e, o)}
                  className="absolute -bottom-2 -right-2 size-4 cursor-nwse-resize rounded-full border-2 border-accent bg-background shadow"
                />
                <span aria-hidden="true" className={cn('absolute left-1/2 h-6 w-px -translate-x-1/2 bg-accent/70', knobBelow ? '-bottom-6' : '-top-6')} />
                <span
                  role="slider"
                  aria-label={t('overlay.layer.rotate')}
                  aria-valuenow={Math.round(o.item.rotation)}
                  onPointerDown={(e) => begin(e, o, 'rotate')}
                  onPointerMove={move}
                  onPointerUp={(e) => end(e, o)}
                  className={cn('absolute left-1/2 size-4 -translate-x-1/2 cursor-grab rounded-full border-2 border-accent bg-background shadow', knobBelow ? '-bottom-8' : '-top-8')}
                />
              </>
            ) : null}
          </div>
        );
      })}
    </div>
  );
}
