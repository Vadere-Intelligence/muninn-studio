import { Blend, ImagePlus, LayoutGrid, Lock, Map as MapIcon, Film as FilmIcon } from 'lucide-react';
import { MapThumb } from '@/components/map/MapThumb';
import { Reorder } from 'motion/react';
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
}

const TILE = 'h-[68px] w-[108px]';
/** One scene is a 108 px card plus the 36 px column of its transition chip. */
const ITEM_WIDTH = 144;

function Chip({ name, selected, onClick, label }: { name: string; selected: boolean; onClick: () => void; label: string }): React.JSX.Element {
  return (
    <Tip label={`${label}: ${transitionLabel(name)}`}>
      <button
        type="button"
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
        <Blend className="size-3.5" />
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
}: {
  clip: Clip;
  index: number;
  seconds: number;
  thumbnail: string | null;
  current: boolean;
  selected: boolean;
  onClick: (e: React.MouseEvent) => void;
}): React.JSX.Element {
  return (
    <button
      type="button"
      onClick={onClick}
      aria-pressed={selected}
      aria-label={`Escena ${index + 1}, ${seconds1(seconds)} segundos${clip.kind === 'video' ? ', vídeo' : clip.kind === 'map' ? ', mapa del viaje' : clip.kind === 'collage' ? ', collage' : ''}`}
      className={cn(
        'group relative block overflow-hidden rounded-lg bg-raised outline-offset-2 transition-[box-shadow,opacity,transform] duration-150',
        TILE,
        selected ? 'shadow-[0_0_0_2px_var(--accent),0_10px_22px_-10px_var(--accent)]' : current ? 'shadow-[0_0_0_1.5px_color-mix(in_srgb,var(--accent)_55%,transparent)]' : 'opacity-80 hover:opacity-100',
      )}
    >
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
      <span className="absolute bottom-1.5 left-1.5 rounded bg-black/65 px-1.5 text-[11px] leading-5 tabular text-white">{seconds1(seconds)} s</span>
    </button>
  );
});

/** The film as cards: drag to reorder, click to select (Ctrl or Shift for several), the chips between cards change the transition. */
export function Storyboard({ film, visible, thumbnails, currentId, selection, onSelect, onReorder, onAdd }: Props): React.JSX.Element {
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
  const firstThumb = thumbnails[clips[0]?.id ?? ''] ?? null;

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
    <div ref={scroller} onScroll={updateRange} className="flex h-full items-center overflow-x-auto overflow-y-hidden px-1 pb-2 pt-1" aria-label="Escenas de la película" role="list">
      {hasIntro ? (
        <div className="flex shrink-0 items-center" role="listitem">
          <button
            type="button"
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
            <span className="absolute inset-0 grid place-items-center px-2 text-center text-xs font-medium leading-tight text-white">
              {film.intro?.place?.trim() || 'Portada'}
            </span>
          </button>
          <div className="grid w-9 place-items-center">
            {film.intro?.transition ? <Chip name={film.intro.transition.name} selected={selection?.type === 'introTransition'} onClick={() => onSelect({ type: 'introTransition' }, null)} label="Paso a la primera escena" /> : null}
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
              <Thumb
                clip={clip}
                index={index}
                seconds={visible[index] ?? clip.duration}
                thumbnail={thumbnails[id] ?? null}
                current={currentId === id}
                selected={selected.has(id)}
                onClick={(e) => click(id, e)}
              />
              <div className="grid w-9 place-items-center">
                {!isLast && clip.transition ? <Chip name={clip.transition.name} selected={selection?.type === 'transition' && selection.clipId === id} onClick={() => onSelect({ type: 'transition', clipId: id }, null)} label="Transición" /> : null}
              </div>
            </Reorder.Item>
          );
        })}
      </Reorder.Group>
      <div className="shrink-0" style={{ width: Math.max(0, order.length - end) * ITEM_WIDTH }} aria-hidden />
      <Tip label="Añadir fotos o vídeos">
        <button
          type="button"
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
