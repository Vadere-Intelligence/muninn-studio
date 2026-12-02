import { FileWarning, ImagePlus, LayoutGrid, Lock, Map as MapIcon, Film as FilmIcon } from 'lucide-react';
import { MapThumb } from '@/components/map/MapThumb';
import { Reorder } from 'motion/react';
import { ContextMenu as C } from 'radix-ui';
import * as React from 'react';
import { memo, useCallback, useEffect, useRef, useState } from 'react';
import { Tip } from '@/components/ui/tooltip';
import { transitionLabel, seconds1 } from '@/lib/edit';
import { fileUrl } from '@/lib/rpc';
import { mergeWindowOrder, sameRange, scrollLeftFor, visibleRange, type Range } from '@/lib/virtual';
import type { Clip, Film } from '@/lib/types';
import { cn } from '@/lib/utils';

export type Selection = { type: 'text'; id: string | null; clipId?: string | null } | { type: 'overlay'; id: string | null; mode?: 'sticker' | 'collage'; clipIds?: string[] } | { type: 'clips'; ids: string[] } | { type: 'transition'; clipId: string } | { type: 'intro' } | { type: 'introTransition' } | null;

interface Props {
  film: Film;
  visible: number[];
  thumbnails: Record<string, string>;
  /** Id of the clip under the playhead ("intro" for the opening slide). */
  currentId: string | null;
  selection: Selection;
  onSelect: (selection: Selection, seek: { clipId: string } | null) => void;
  onReorder: (ids: string[]) => void;
  onAdd: () => void;
  /** An entry of the right-click menu of a scene (the scene is selected first). */
  onAction?: (action: SceneAction, clipId: string) => void;
  /** Sources of the project that are not on the disk any more. */
  missing?: Set<string>;
}

export type SceneAction = 'text' | 'duplicate' | 'copy' | 'paste' | 'before' | 'after' | 'remove';

const MENU: { action: SceneAction; label: string; danger?: boolean }[] = [
  { action: 'text', label: 'Añadir un texto aquí' },
  { action: 'duplicate', label: 'Duplicar' },
  { action: 'copy', label: 'Copiar' },
  { action: 'paste', label: 'Pegar después' },
  { action: 'before', label: 'Mover antes' },
  { action: 'after', label: 'Mover después' },
  { action: 'remove', label: 'Quitar de la película', danger: true },
];

/** «5 s» when whole, «5,5 s» otherwise. */
function shortSeconds(n: number): string {
  const r = Math.round(n * 10) / 10;
  return Number.isInteger(r) ? String(r) : seconds1(r);
}

/** Two overlapping squares: one picture giving way to the next. */
function TransitionIcon(): React.JSX.Element {
  return (
    <svg viewBox="0 0 16 16" className="size-3.5" fill="none" stroke="currentColor" strokeWidth="1.5" aria-hidden="true">
      <rect x="1.75" y="1.75" width="8" height="8" rx="1.5" />
      <rect x="6.25" y="6.25" width="8" height="8" rx="1.5" fill="currentColor" fillOpacity="0.25" />
    </svg>
  );
}

const TILE = 'h-[68px] w-[108px]';
/** One scene is a 108 px card plus the 36 px column of its transition chip. */
const ITEM_WIDTH = 144;

function Chip({ name, selected, onClick, label, stop, tabIndex, onFocusStop }: { name: string; selected: boolean; onClick: () => void; label: string; stop: string; tabIndex: number; onFocusStop: React.FocusEventHandler<HTMLButtonElement> }): React.JSX.Element {
  return (
    <Tip label={`${transitionLabel(name)} · cambiar`}>
      <button
        type="button"
        data-stop={stop}
        tabIndex={tabIndex}
        onFocus={onFocusStop}
        onClick={(e) => {
          e.stopPropagation();
          onClick();
        }}
        onPointerDown={(e) => e.stopPropagation()}
        aria-label={`${label}: ${transitionLabel(name)}. Cambiar`}
        aria-pressed={selected}
        className={cn(
          'grid size-6 place-items-center rounded-full border text-muted-foreground transition-[background,color,border-color,transform] duration-150 hover:scale-110 hover:border-accent hover:text-accent-text',
          selected ? 'border-accent bg-accent text-accent-foreground hover:text-accent-foreground' : 'border-border bg-surface',
        )}
      >
        <TransitionIcon />
      </button>
    </Tip>
  );
}

const Thumb = memo(function Thumb({
  clip,
  index,
  seconds,
  thumbnail,
  current,
  selected,
  onClick,
  tabIndex,
  onFocusStop,
  absent,
}: {
  clip: Clip;
  index: number;
  seconds: number;
  thumbnail: string | null;
  current: boolean;
  selected: boolean;
  onClick: (e: React.MouseEvent) => void;
  tabIndex: number;
  onFocusStop: React.FocusEventHandler<HTMLButtonElement>;
  absent: boolean;
}): React.JSX.Element {
  return (
    <button
      type="button"
      data-stop={`card:${clip.id}`}
      tabIndex={tabIndex}
      onFocus={onFocusStop}
      onClick={onClick}
      aria-pressed={selected}
      aria-label={`Escena ${index + 1}, ${seconds1(seconds)} segundos${clip.kind === 'video' ? ', vídeo' : clip.kind === 'map' ? ', mapa del viaje' : clip.kind === 'collage' ? ', collage' : ''}`}
      className={cn(
        'group relative block overflow-hidden rounded-lg bg-raised outline-offset-2 transition-[box-shadow,opacity,transform] duration-150',
        TILE,
        selected ? 'shadow-[0_0_0_2px_var(--accent),0_10px_22px_-10px_var(--accent)]' : current ? 'shadow-[0_0_0_1.5px_color-mix(in_srgb,var(--accent)_55%,transparent)]' : 'opacity-80 hover:opacity-100',
      )}
    >
      {absent ? (
        <span className="absolute inset-0 grid place-items-center gap-0.5 bg-raised px-2 text-center text-[11px] font-medium leading-tight text-foreground">
          <FileWarning className="size-4 text-accent-text" />
          Falta el archivo
        </span>
      ) : null}
      {clip.kind === 'map' && clip.map ? <MapThumb spec={clip.map} className="size-full object-cover" /> : null}
      {thumbnail && clip.kind !== 'map' ? <img src={fileUrl(thumbnail)} alt="" loading="lazy" className="size-full object-cover" draggable={false} /> : null}
      {clip.kind === 'map' ? (
        <span className="absolute left-1.5 top-1.5 grid size-5 place-items-center rounded bg-black/60 text-white">
          <MapIcon className="size-3" />
        </span>
      ) : null}
      {clip.kind === 'collage' ? (
        <span className="absolute left-1.5 top-1.5 grid size-5 place-items-center rounded bg-black/60 text-white">
          <LayoutGrid className="size-3" />
        </span>
      ) : null}
      {clip.kind === 'video' ? (
        <span className="absolute left-1.5 top-1.5 grid size-5 place-items-center rounded bg-black/60 text-white">
          <FilmIcon className="size-3" />
        </span>
      ) : null}
      {clip.durationLocked ? (
        <span className="absolute right-1.5 top-1.5 grid size-5 place-items-center rounded bg-black/60 text-white">
          <Lock className="size-3" />
        </span>
      ) : null}
      {current ? <span className="absolute inset-x-0 bottom-0 h-[3px] bg-accent" /> : null}
      <span className="absolute bottom-1.5 left-1.5 rounded bg-black/65 px-1.5 text-[11px] leading-5 tabular text-white">{shortSeconds(seconds)} s</span>
    </button>
  );
});

/** The film as cards: drag to reorder, click to select (Ctrl or Shift for several), the chips between cards change the transition. */
export function Storyboard({ film, visible, thumbnails, currentId, selection, onSelect, onReorder, onAdd, onAction, missing }: Props): React.JSX.Element {
  const clips = film.tracks.visual;
  const [order, setOrder] = useState(() => clips.map((c) => c.id));
  const orderRef = useRef(order);
  const dragged = useRef(false);
  const anchor = useRef<string | null>(null);
  const scroller = useRef<HTMLDivElement>(null);
  const hasIntro = !!film.intro && film.intro.enabled !== false && (!!film.intro.place?.trim() || !!film.intro.date?.trim());
  const leading = hasIntro ? ITEM_WIDTH : 0;
  // Only the cards near the viewport are mounted (a film can have thousands of scenes): the rest is empty space of the right width.
  const [range, setRange] = useState<Range>(() => visibleRange(0, 1800, ITEM_WIDTH, clips.length));
  const countRef = useRef(clips.length);
  countRef.current = clips.length;

  const updateRange = useCallback(() => {
    const el = scroller.current;
    if (!el) {
      return;
    }
    const next = visibleRange(el.scrollLeft - leading, el.clientWidth, ITEM_WIDTH, countRef.current);
    setRange((prev) => (dragged.current || sameRange(prev, next) ? prev : next));
  }, [leading]);

  useEffect(() => {
    // A new film while a card is being dragged (the server answered an earlier edit) must not throw the drag away: the drop applies it.
    if (dragged.current) {
      return;
    }
    const ids = clips.map((c) => c.id);
    orderRef.current = ids;
    setOrder(ids);
    updateRange();
  }, [clips, updateRange]);

  useEffect(() => {
    const el = scroller.current;
    if (!el) {
      return;
    }
    updateRange();
    const observer = new ResizeObserver(() => updateRange());
    observer.observe(el);
    return () => observer.disconnect();
  }, [updateRange]);

  useEffect(() => {
    const el = scroller.current;
    if (!currentId || !el) {
      return;
    }
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const index = currentId === 'intro' ? -1 : orderRef.current.indexOf(currentId);
    const left = index < 0 ? 0 : scrollLeftFor(index, el.clientWidth, ITEM_WIDTH, orderRef.current.length, leading);
    // keep the scroll still while the card is fully in view; otherwise centre it
    if (index >= 0) {
      const cardLeft = leading + index * ITEM_WIDTH;
      if (cardLeft >= el.scrollLeft && cardLeft + ITEM_WIDTH <= el.scrollLeft + el.clientWidth) {
        return;
      }
    }
    el.scrollTo({ left, behavior: reduced ? 'auto' : 'smooth' });
  }, [currentId, leading]);

  const byId = new Map(clips.map((c, i) => [c.id, { clip: c, index: i }]));
  const start = Math.min(range.start, order.length);
  const end = Math.min(Math.max(range.end, start), order.length);
  const windowIds = order.slice(start, end);
  const selected = new Set(selection?.type === 'clips' ? selection.ids : []);
  // The cover borrows the picture of the first scene that has one (a map scene in front has none).
  const firstThumb = clips.map((c) => thumbnails[c.id]).find((t): t is string => !!t) ?? null;

  // One tab stop for the whole row: the arrow keys move between cards and transitions.
  const [activeStop, setActiveStop] = useState<string | null>(null);
  const stopOf = (key: string): number => ((activeStop ?? (selection?.type === 'clips' && selection.ids[0] ? `card:${selection.ids[0]}` : currentId && currentId !== 'intro' ? `card:${currentId}` : hasIntro ? 'intro' : `card:${clips[0]?.id ?? ''}`)) === key ? 0 : -1);
  const onFocusStop = (e: React.FocusEvent<HTMLElement>): void => setActiveStop(e.currentTarget.dataset.stop ?? null);
  const onKeyDown = (e: React.KeyboardEvent<HTMLDivElement>): void => {
    if ((e.key !== 'ArrowRight' && e.key !== 'ArrowLeft') || e.altKey || e.shiftKey || e.ctrlKey || e.metaKey) {
      return;
    }
    const stops = [...e.currentTarget.querySelectorAll<HTMLElement>('[data-stop]')];
    const at = stops.indexOf(document.activeElement as HTMLElement);
    if (at < 0) {
      return;
    }
    e.preventDefault();
    e.stopPropagation();
    stops[Math.min(stops.length - 1, Math.max(0, at + (e.key === 'ArrowRight' ? 1 : -1)))]?.focus();
  };

  const click = (id: string, e: React.MouseEvent): void => {
    if (dragged.current) {
      return;
    }
    let ids: string[];
    const a = anchor.current ? order.indexOf(anchor.current) : -1;
    if (e.shiftKey && a >= 0) {
      const b = order.indexOf(id);
      ids = order.slice(Math.min(a, b), Math.max(a, b) + 1);
    } else if (e.ctrlKey || e.metaKey) {
      ids = selected.has(id) ? [...selected].filter((x) => x !== id) : [...selected, id];
      anchor.current = id;
    } else {
      ids = [id];
      anchor.current = id;
    }
    onSelect(ids.length ? { type: 'clips', ids } : null, ids.length === 1 ? { clipId: id } : null);
  };

  return (
    <div ref={scroller} onScroll={updateRange} className="flex h-full items-center overflow-x-auto overflow-y-hidden px-1 pb-2 pt-1" aria-label="Escenas de la película" role="list" onKeyDown={onKeyDown}>
      {hasIntro ? (
        <div className="flex shrink-0 items-center" role="listitem">
          <button
            type="button"
            data-stop="intro"
            tabIndex={stopOf('intro')}
            onFocus={onFocusStop}
            onClick={() => onSelect({ type: 'intro' }, { clipId: 'intro' })}
            aria-pressed={selection?.type === 'intro'}
            aria-label="Portada con el lugar y la fecha"
            className={cn(
              'relative block overflow-hidden rounded-lg bg-raised transition-[box-shadow,opacity] duration-150',
              TILE,
              selection?.type === 'intro' ? 'shadow-[0_0_0_2px_var(--accent),0_10px_22px_-10px_var(--accent)]' : currentId === 'intro' ? 'shadow-[0_0_0_1.5px_color-mix(in_srgb,var(--accent)_55%,transparent)]' : 'opacity-80 hover:opacity-100',
            )}
          >
            {firstThumb ? <img src={fileUrl(firstThumb)} alt="" className="size-full object-cover blur-[3px] brightness-50" draggable={false} /> : null}
            <span className={cn('absolute inset-0 grid place-items-center px-2 text-center text-xs font-medium leading-tight', firstThumb ? 'text-white' : 'text-foreground')}>
              {film.intro?.place?.trim() || 'Portada'}
            </span>
          </button>
          <div className="grid w-9 place-items-center">
            {film.intro?.transition ? <Chip name={film.intro.transition.name} selected={selection?.type === 'introTransition'} onClick={() => onSelect({ type: 'introTransition' }, null)} label="Paso a la primera escena" stop="chip:intro" tabIndex={stopOf('chip:intro')} onFocusStop={onFocusStop} /> : null}
          </div>
        </div>
      ) : null}
      <div className="shrink-0" style={{ width: Math.min(range.start, order.length) * ITEM_WIDTH }} aria-hidden />
      <Reorder.Group
        as="div"
        axis="x"
        values={windowIds}
        onReorder={(next) => {
          const merged = mergeWindowOrder(orderRef.current, { start, end }, next);
          orderRef.current = merged;
          setOrder(merged);
        }}
        className="flex items-center"
      >
        {windowIds.map((id) => {
          const entry = byId.get(id);
          if (!entry) {
            return null;
          }
          const { clip, index } = entry;
          const isLast = index === clips.length - 1;
          return (
            <Reorder.Item
              key={id}
              as="div"
              value={id}
              role="listitem"
              className="flex shrink-0 items-center"
              whileDrag={{ scale: 1.06, zIndex: 20, boxShadow: '0 18px 30px -12px rgba(0,0,0,0.6)' }}
              transition={{ type: 'spring', stiffness: 520, damping: 40, mass: 0.8 }}
              onDragStart={() => {
                dragged.current = true;
              }}
              onDragEnd={() => {
                window.setTimeout(() => {
                  dragged.current = false;
                }, 60);
                const next = orderRef.current;
                const now = clips.map((c) => c.id);
                if (next.join() !== now.join()) {
                  onReorder(next);
                } else {
                  orderRef.current = now;
                  setOrder(now);
                }
              }}
            >
              <C.Root
                onOpenChange={(open) => {
                  if (open && !selected.has(id)) {
                    anchor.current = id;
                    onSelect({ type: 'clips', ids: [id] }, { clipId: id });
                  }
                }}
              >
                <C.Trigger asChild>
                  <div className="contents">
                    <Thumb
                      clip={clip}
                      index={index}
                      seconds={visible[index] ?? clip.duration}
                      thumbnail={thumbnails[id] ?? null}
                      current={currentId === id}
                      selected={selected.has(id)}
                      onClick={(e) => click(id, e)}
                      tabIndex={stopOf(`card:${id}`)}
                      onFocusStop={onFocusStop}
                      absent={!!missing?.has(clip.source)}
                    />
                  </div>
                </C.Trigger>
                <C.Portal>
                  <C.Content className="z-50 min-w-[200px] rounded-xl border border-border bg-surface p-1.5 shadow-2xl outline-none data-[state=open]:animate-in data-[state=open]:fade-in-0 motion-reduce:animate-none">
                    {MENU.map((m) => (
                      <C.Item
                        key={m.action}
                        onSelect={() => onAction?.(m.action, id)}
                        className={cn('flex cursor-default select-none items-center rounded-lg px-3 py-2 text-sm outline-none data-[highlighted]:bg-raised', m.danger && 'text-destructive')}
                      >
                        {m.label}
                      </C.Item>
                    ))}
                  </C.Content>
                </C.Portal>
              </C.Root>
              <div className="grid w-9 place-items-center">
                {!isLast && clip.transition ? <Chip name={clip.transition.name} selected={selection?.type === 'transition' && selection.clipId === id} onClick={() => onSelect({ type: 'transition', clipId: id }, null)} label="Transición" stop={`chip:${id}`} tabIndex={stopOf(`chip:${id}`)} onFocusStop={onFocusStop} /> : null}
              </div>
            </Reorder.Item>
          );
        })}
      </Reorder.Group>
      <div className="shrink-0" style={{ width: Math.max(0, order.length - end) * ITEM_WIDTH }} aria-hidden />
      <Tip label="Añadir fotos o vídeos">
        <button
          type="button"
          data-stop="add"
          tabIndex={stopOf('add')}
          onFocus={onFocusStop}
          onClick={onAdd}
          aria-label="Añadir fotos o vídeos"
          className={cn('mx-2 grid shrink-0 place-items-center rounded-lg border border-dashed border-border text-muted-foreground transition-colors hover:border-accent hover:text-accent-text', TILE)}
        >
          <span className="flex flex-col items-center gap-1 text-xs">
            <ImagePlus className="size-5" />
            Añadir
          </span>
        </button>
      </Tip>
    </div>
  );
}
