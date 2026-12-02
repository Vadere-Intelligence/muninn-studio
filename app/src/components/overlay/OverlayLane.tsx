import { PARTICLE_STYLES } from 'muninn-renderer';
import { Layers } from 'lucide-react';
import * as React from 'react';
import { useRef, useState } from 'react';
import type { PlanOverlay } from 'muninn-renderer';
import { Tip } from '@/components/ui/tooltip';
import { fileName, overlayLabel } from '@/lib/overlay';
import { cn } from '@/lib/utils';

/** Label cell of the overlay lane (same grid as the text and music lanes). */
export function OverlayLabel({ count }: { count: number }): React.JSX.Element {
  return (
    <div className="flex h-7 items-center gap-1.5 text-xs text-muted-foreground">
      <Layers className="size-3.5" />
      Capas{count > 0 ? <span className="tabular">{count}</span> : null}
    </div>
  );
}

function nameOf(o: PlanOverlay): string {
  if (o.item.kind === 'particles') {
    return PARTICLE_STYLES.find((s) => `particles:${s.id}` === o.item.source)?.label ?? 'Partículas';
  }
  if (o.item.kind === 'blur') {
    return overlayLabel(o.item);
  }
  if (o.item.kind === 'sticker') {
    return o.item.source.replace('sticker:', '').replace(/-/g, ' ');
  }
  return fileName(o.item.source).replace(/\.[^.]+$/, '') || overlayLabel(o.item);
}

type Gesture = { id: string; kind: 'move' | 'resize'; startX: number; start: number; length: number; moved: boolean };

/**
 * Compact lane under the timeline: every picture, video and sticker as a bar over the time it is on screen. Click to select; drag the bar to move it
 * in time, drag its right end to make it longer or shorter.
 */
export function OverlayLane({
  overlays,
  fps,
  duration,
  time,
  selectedId,
  onSelect,
  onTime,
  onAdd,
}: {
  overlays: PlanOverlay[];
  fps: number;
  duration: number;
  time: number;
  selectedId: string | null;
  onSelect: (id: string) => void;
  /** A bar was moved or stretched: the new start (seconds from the start of the film) and length. */
  onTime: (id: string, start: number, length: number) => void;
  onAdd: () => void;
}): React.JSX.Element {
  const lane = useRef<HTMLDivElement>(null);
  const gesture = useRef<Gesture | null>(null);
  const [ghost, setGhost] = useState<{ id: string; start: number; length: number } | null>(null);

  const rows: PlanOverlay[][] = [[], []];
  for (const o of [...overlays].sort((a, b) => a.startFrame - b.startFrame)) {
    const row = rows.find((r) => (r[r.length - 1] ? (r[r.length - 1] as PlanOverlay).startFrame + (r[r.length - 1] as PlanOverlay).frames <= o.startFrame : true)) ?? rows[1]!;
    row.push(o);
  }

  const begin = (e: React.PointerEvent, o: PlanOverlay, kind: Gesture['kind']): void => {
    e.stopPropagation();
    (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
    gesture.current = { id: o.id, kind, startX: e.clientX, start: o.startFrame / fps, length: o.frames / fps, moved: false };
    onSelect(o.id);
  };
  const move = (e: React.PointerEvent): void => {
    const g = gesture.current;
    const width = lane.current?.getBoundingClientRect().width;
    if (!g || !width) {
      return;
    }
    const dt = ((e.clientX - g.startX) / width) * duration;
    if (Math.abs(e.clientX - g.startX) > 3) {
      g.moved = true;
    }
    if (!g.moved) {
      return;
    }
    if (g.kind === 'move') {
      setGhost({ id: g.id, start: Math.min(Math.max(0, g.start + dt), Math.max(0, duration - 0.5)), length: g.length });
    } else {
      setGhost({ id: g.id, start: g.start, length: Math.min(Math.max(0.5, g.length + dt), Math.max(0.5, duration - g.start)) });
    }
  };
  const end = (): void => {
    const g = gesture.current;
    gesture.current = null;
    const shown = ghost;
    setGhost(null);
    if (g?.moved && shown) {
      onTime(shown.id, Math.round(shown.start * 10) / 10, Math.round(shown.length * 10) / 10);
    }
  };

  return (
    <div ref={lane} className="relative h-7 rounded-md bg-raised/60" aria-label="Fotos, vídeos y pegatinas de la película">
      {overlays.length === 0 ? (
        <button type="button" onClick={onAdd} className="absolute inset-0 px-3 text-left text-xs text-muted-foreground transition-colors hover:text-accent-text">
          Aquí aparecen las fotos, vídeos y pegatinas que pongas encima. Pulsa Añadir.
        </button>
      ) : null}
      {rows.map((row, ri) =>
        row.map((o) => {
          const g = ghost?.id === o.id ? ghost : null;
          const start = g ? g.start : o.startFrame / fps;
          const length = g ? g.length : o.frames / fps;
          const left = (start / duration) * 100;
          const width = Math.max(0.8, (length / duration) * 100);
          const label = `${overlayLabel(o.item)}: ${nameOf(o)}`;
          return (
            <Tip key={o.id} label={label}>
              <div
                role="button"
                tabIndex={0}
                aria-pressed={selectedId === o.id}
                aria-label={label}
                onPointerDown={(e) => begin(e, o, 'move')}
                onPointerMove={move}
                onPointerUp={end}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' || e.key === ' ') {
                    e.preventDefault();
                    onSelect(o.id);
                  }
                }}
                className={cn(
                  'absolute h-3 cursor-grab touch-none overflow-hidden rounded-sm px-1 text-left text-[9px] leading-3 transition-colors active:cursor-grabbing',
                  ri === 0 ? 'top-0.5' : 'top-[15px]',
                  selectedId === o.id ? 'bg-accent text-accent-foreground' : o.item.kind === 'sticker' ? 'bg-sky-500/45 text-foreground hover:bg-sky-500/70' : 'bg-emerald-500/45 text-foreground hover:bg-emerald-500/70',
                )}
                style={{ left: `${left}%`, width: `${Math.min(width, 100 - left)}%` }}
              >
                {width > 5 ? nameOf(o) : ''}
                <span
                  aria-hidden="true"
                  onPointerDown={(e) => begin(e, o, 'resize')}
                  onPointerMove={move}
                  onPointerUp={end}
                  className="absolute inset-y-0 right-0 w-1.5 cursor-ew-resize bg-foreground/30 opacity-0 hover:opacity-100"
                />
              </div>
            </Tip>
          );
        }),
      )}
      <span className="pointer-events-none absolute inset-y-0 w-px bg-foreground/60" style={{ left: `${(time / duration) * 100}%` }} />
    </div>
  );
}
