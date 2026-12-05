import * as React from 'react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { measureItem, safeRect, withTrackedPosition, type PlanText, type TextItem } from 'muninn-renderer';
import { useT } from '@/lib/i18n';
import { offsetFor, shiftPath } from '@/lib/track';
import { cn } from '@/lib/utils';

interface Props {
  texts: PlanText[];
  frame: { width: number; height: number };
  fps: number;
  time: number;
  /** Width of the preview on screen, in CSS pixels. */
  shownWidth: number;
  selectedId: string | null;
  /** Bumps when the plan's texts changed in place or the fonts arrived, so the boxes are measured again. */
  revision: number;
  onSelect: (id: string | null) => void;
  onLive: (id: string, change: Partial<TextItem>) => void;
  onCommit: (id: string, change: Partial<TextItem>) => void;
}

type Drag = { id: string; kind: 'move' | 'resize'; startX: number; startY: number; item: TextItem; rect: { x: number; y: number; w: number; h: number }; moved: boolean; before: TextItem };

/** Snap points: the three columns and rows of the safe area. */
function snap(x: number, y: number, frame: Props['frame']): { x: number; y: number; align?: TextItem['align'] } {
  const safe = safeRect(frame.width, frame.height);
  const cols: [number, TextItem['align']][] = [
    [safe.x / frame.width, 'left'],
    [0.5, 'center'],
    [(safe.x + safe.w) / frame.width, 'right'],
  ];
  const rows = [safe.y / frame.height, 0.5, (safe.y + safe.h) / frame.height];
  let ox = x;
  let oy = y;
  let align: TextItem['align'] | undefined;
  for (const [cx, a] of cols) {
    if (Math.abs(x - cx) < 0.018) {
      ox = cx;
      align = a;
    }
  }
  for (const ry of rows) {
    if (Math.abs(y - ry) < 0.018) {
      oy = ry;
    }
  }
  return { x: ox, y: oy, align };
}

/**
 * Direct editing over the preview: the visible texts get a frame you can click (select), drag (move, with snapping to the nine places of the safe
 * area) and stretch from the corner (size). A second click, a double click or Enter writes in place.
 */
export function TextOverlay({ texts, frame, fps, time, shownWidth, selectedId, revision, onSelect, onLive, onCommit }: Props): React.JSX.Element | null {
  const { t: tr } = useT();
  const frameNow = Math.floor(time * fps);
  // Rolling credits move on their own: they are edited from the panel, not in the picture.
  const active = useMemo(() => texts.filter((t) => frameNow >= t.startFrame && frameNow < t.startFrame + t.frames && t.item.animation.in !== 'roll'), [texts, frameNow]);
  const drag = useRef<Drag | null>(null);
  const [editing, setEditing] = useState<string | null>(null);
  // The text as it was when editing began: the preview shows the typing live, so the item itself cannot tell whether anything changed.
  const original = useRef('');
  /** What is typed so far, and whether this round of typing still has to be saved (once: on blur, or when the text leaves the screen). */
  const draft = useRef<{ id: string; text: string; open: boolean } | null>(null);
  const startEditing = (t: PlanText): void => {
    original.current = t.item.text;
    draft.current = { id: t.id, text: t.item.text, open: true };
    setEditing(t.id);
  };
  /** Ends the typing: keeps it, or (Escape) puts the text back as it was. */
  const finishEditing = (keep: boolean): void => {
    const d = draft.current;
    if (!d || !d.open) {
      return;
    }
    d.open = false;
    if (!keep) {
      onLive(d.id, { text: original.current });
    } else if (d.text !== original.current) {
      onCommit(d.id, { text: d.text });
    }
  };
  const [guide, setGuide] = useState<{ x?: number; y?: number } | null>(null);
  const [, setTick] = useState(0);
  const wrap = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (editing && !active.some((t) => t.id === editing)) {
      // The film moved on and the text left the screen while it was being typed: what was typed is kept, not lost.
      finishEditing(true);
      setEditing(null);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [active, editing]);

  if (active.length === 0) {
    return null;
  }
  const scale = shownWidth / frame.width;
  /** The text as it is on screen right now: one that follows an object sits where the object is. */
  const posed = (t: PlanText): TextItem => withTrackedPosition(t.item, time - t.startFrame / fps);

  const begin = (e: React.PointerEvent, t: PlanText, kind: Drag['kind']): void => {
    if (editing === t.id) {
      return;
    }
    e.stopPropagation();
    (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
    const rect = measureItem(posed(t), frame.width, frame.height);
    drag.current = { id: t.id, kind, startX: e.clientX, startY: e.clientY, item: posed(t), rect, moved: false, before: t.item };
    if (selectedId !== t.id) {
      onSelect(t.id);
    }
  };

  const move = (e: React.PointerEvent): void => {
    const d = drag.current;
    if (!d) {
      return;
    }
    const dx = (e.clientX - d.startX) / shownWidth;
    const dy = (e.clientY - d.startY) / (shownWidth * (frame.height / frame.width));
    if (Math.abs(dx) + Math.abs(dy) > 0.004) {
      d.moved = true;
    }
    if (!d.moved) {
      return;
    }
    if (d.kind === 'move' && d.item.track && d.item.path?.length) {
      // It follows an object: dragging changes how far from the object it sits.
      const next = offsetFor(d.item.track, { x: d.item.x, y: d.item.y }, d.item.x + dx, d.item.y + dy);
      onLive(d.id, { track: next, path: shiftPath(d.item.path, next.offsetX - d.item.track.offsetX, next.offsetY - d.item.track.offsetY) });
    } else if (d.kind === 'move') {
      const s = snap(d.item.x + dx, d.item.y + dy, frame);
      setGuide({ x: s.x !== d.item.x + dx ? s.x : undefined, y: s.y !== d.item.y + dy ? s.y : undefined });
      onLive(d.id, { x: s.x, y: s.y, ...(s.align ? { align: s.align } : {}) });
    } else {
      const factor = Math.max(0.3, Math.min(4, (d.rect.h + dy) / d.rect.h));
      onLive(d.id, { size: Math.max(0.02, Math.min(0.3, d.item.size * factor)) });
    }
    setTick((n) => n + 1);
  };

  /** The gesture was taken away (a system gesture, the window lost the pointer): the text goes back to where it was. */
  const cancelDrag = (): void => {
    const d = drag.current;
    drag.current = null;
    setGuide(null);
    if (d?.moved) {
      onLive(d.id, d.before);
    }
  };

  const end = (_e: React.PointerEvent, t: PlanText): void => {
    const d = drag.current;
    drag.current = null;
    setGuide(null);
    if (!d) {
      return;
    }
    if (!d.moved) {
      if (selectedId === t.id && d.kind === 'move') {
        startEditing(t);
      }
      return;
    }
    const current = texts.find((x) => x.id === d.id)?.item;
    if (current) {
      onCommit(d.id, d.kind === 'move' ? (current.track && current.path?.length ? { track: current.track } : { x: current.x, y: current.y, align: current.align }) : { size: current.size });
    }
  };

  void revision;
  return (
    <div ref={wrap} className="pointer-events-none absolute inset-0 overflow-hidden rounded-2xl" aria-label={tr('text.overlay.label')}>
      {guide?.x !== undefined ? <div className="absolute inset-y-0 w-px bg-accent/70" style={{ left: `${guide.x * 100}%` }} /> : null}
      {guide?.y !== undefined ? <div className="absolute inset-x-0 h-px bg-accent/70" style={{ top: `${guide.y * 100}%` }} /> : null}
      {active.map((t) => {
        const r = measureItem(posed(t), frame.width, frame.height);
        const selected = selectedId === t.id;
        const isEditing = editing === t.id;
        return (
          <div
            key={t.id}
            role="button"
            tabIndex={0}
            aria-label={tr('text.overlay.item', { text: t.item.text.split('\n')[0] ?? '' })}
            className={cn(
              'pointer-events-auto absolute touch-none rounded-md outline-offset-2 transition-[box-shadow] duration-100',
              selected ? 'cursor-move shadow-[0_0_0_1.5px_var(--accent)]' : 'cursor-pointer hover:shadow-[0_0_0_1px_color-mix(in_srgb,var(--accent)_70%,transparent)]',
            )}
            style={{ left: `${r.x * 100}%`, top: `${r.y * 100}%`, width: `${r.w * 100}%`, height: `${r.h * 100}%` }}
            onPointerDown={(e) => begin(e, t, 'move')}
            onPointerMove={move}
            onPointerUp={(e) => end(e, t)}
            onPointerCancel={cancelDrag}
            onLostPointerCapture={cancelDrag}
            onDoubleClick={(e) => {
              e.stopPropagation();
              onSelect(t.id);
              startEditing(t);
            }}
            onClick={(e) => e.stopPropagation()}
            onKeyDown={(e) => {
              if (e.key === 'Enter') {
                startEditing(t);
              }
            }}
          >
            {isEditing ? (
              <textarea
                autoFocus
                defaultValue={original.current}
                aria-label={tr('text.overlay.type')}
                onFocus={(e) => e.currentTarget.select()}
                onBlur={() => {
                  setEditing(null);
                  // The preview already shows the typing (live); compare with what was there when editing began.
                  finishEditing(true);
                }}
                onChange={(e) => {
                  if (draft.current) {
                    draft.current.text = e.target.value;
                  }
                  onLive(t.id, { text: e.target.value });
                }}
                onKeyDown={(e) => {
                  e.stopPropagation();
                  if (e.key === 'Escape') {
                    // Escape gives up the typing: the text stays as it was.
                    e.preventDefault();
                    finishEditing(false);
                    e.currentTarget.blur();
                  } else if (e.key === 'Enter' && !e.shiftKey) {
                    e.preventDefault();
                    e.currentTarget.blur();
                  }
                }}
                className="absolute left-0 top-0 min-h-full w-[min(380px,60vw)] min-w-full resize-none select-text rounded-md border-0 bg-black/80 p-1.5 text-white outline-2 outline-accent"
                style={{ fontSize: Math.max(12, Math.min(26, t.item.size * Math.min(frame.height, frame.width * 0.75) * scale * 0.7)) }}
              />
            ) : null}
            {selected && !isEditing ? (
              <span
                role="slider"
                tabIndex={0}
                aria-label={tr('text.overlay.resize')}
                aria-valuemin={2}
                aria-valuemax={30}
                aria-valuenow={Math.round(t.item.size * 100)}
                onKeyDown={(e) => {
                  const step = e.key === 'ArrowUp' || e.key === 'ArrowRight' ? 0.01 : e.key === 'ArrowDown' || e.key === 'ArrowLeft' ? -0.01 : 0;
                  if (step !== 0) {
                    e.preventDefault();
                    e.stopPropagation();
                    const size = Math.max(0.02, Math.min(0.3, Math.round((t.item.size + step) * 100) / 100));
                    onLive(t.id, { size });
                    onCommit(t.id, { size });
                  }
                }}
                onPointerDown={(e) => begin(e, t, 'resize')}
                onPointerMove={move}
                onPointerUp={(e) => end(e, t)}
                onPointerCancel={cancelDrag}
                onLostPointerCapture={cancelDrag}
                className="absolute -bottom-2 -right-2 size-4 cursor-nwse-resize rounded-full border-2 border-accent bg-background shadow"
              />
            ) : null}
          </div>
        );
      })}
    </div>
  );
}
