import { Aperture, FileWarning, ImagePlus, LayoutGrid, Lock, Map as MapIcon, Film as FilmIcon } from 'lucide-react';
import { MapThumb } from '@/components/map/MapThumb';
import { motion as animated, Reorder } from 'motion/react';
import { ContextMenu as C } from 'radix-ui';
import * as React from 'react';
import { memo, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Skeleton } from '@/components/ui/skeleton';
import { Tip } from '@/components/ui/tooltip';
import { transitionLabel, seconds1 } from '@/lib/edit';
import { f, useT } from '@/lib/i18n';
import { fileUrl } from '@/lib/rpc';
import { useStable } from '@/lib/stable';
import { mergeWindowOrder, sameRange, scrollLeftFor, visibleRange, type Range } from '@/lib/virtual';
import { motionModeOf } from '@/lib/motion';
import { companionId } from '@/lib/pair';
import type { Clip, Film, MotionMode } from '@/lib/types';
import type { TKey } from '@/locales';
import { cn } from '@/lib/utils';

export type Selection = { type: 'text'; id: string | null; clipId?: string | null } | { type: 'overlay'; id: string | null; mode?: 'sticker' | 'collage'; clipIds?: string[] } | { type: 'clips'; ids: string[] } | { type: 'transition'; clipId: string } | { type: 'intro' } | { type: 'introTransition' } | { type: 'song'; index: number } | null;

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
  /** The other sections of the film: the right-click menu offers to move the scenes there. The same object while they do not change. */
  sections?: readonly { id: string; name: string }[];
  onMoveTo?: (section: string, clipId: string) => void;
}

export type SceneAction = 'text' | 'duplicate' | 'copy' | 'paste' | 'before' | 'after' | 'remove';

const MENU: { action: SceneAction; labelKey: TKey; danger?: boolean }[] = [
  { action: 'text', labelKey: 'editor.storyboard.menuText' },
  { action: 'duplicate', labelKey: 'editor.storyboard.menuDuplicate' },
  { action: 'copy', labelKey: 'common.copy' },
  { action: 'paste', labelKey: 'editor.storyboard.menuPaste' },
  { action: 'before', labelKey: 'editor.storyboard.menuBefore' },
  { action: 'after', labelKey: 'editor.storyboard.menuAfter' },
  { action: 'remove', labelKey: 'editor.storyboard.menuRemove', danger: true },
];

/** «5» when whole, «5,5» otherwise. */
function shortSeconds(n: number): string {
  return f.number(Math.round(n * 10) / 10, 1);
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
  const { t } = useT();
  return (
    <Tip label={t('editor.storyboard.changeTransitionTip', { name: transitionLabel(name) })}>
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
        aria-label={t('editor.storyboard.changeTransition', { label, name: transitionLabel(name) })}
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
  secondThumbnail,
  current,
  selected,
  onClick,
  tabIndex,
  onFocusStop,
  absent,
  motion,
}: {
  clip: Clip;
  index: number;
  seconds: number;
  thumbnail: string | null;
  /** The right photo of a diptych scene: the card shows both side by side. */
  secondThumbnail: string | null;
  current: boolean;
  selected: boolean;
  onClick: (e: React.MouseEvent) => void;
  tabIndex: number;
  onFocusStop: React.FocusEventHandler<HTMLButtonElement>;
  absent: boolean;
  /** What the scene does with its clip (always `still` for a plain photo). */
  motion: MotionMode;
}): React.JSX.Element {
  const { t } = useT();
  return (
    <button
      type="button"
      data-stop={`card:${clip.id}`}
      tabIndex={tabIndex}
      onFocus={onFocusStop}
      onClick={onClick}
      aria-pressed={selected}
      aria-label={t(clip.kind === 'video' ? 'editor.storyboard.sceneVideo' : clip.kind === 'map' ? 'editor.storyboard.sceneMap' : clip.kind === 'collage' ? 'editor.storyboard.sceneCollage' : clip.pair ? 'editor.storyboard.scenePair' : 'editor.storyboard.scene', { n: index + 1, seconds: seconds1(seconds) })}
      className={cn(
        'group relative block overflow-hidden rounded-lg bg-raised outline-offset-2 transition-[box-shadow,opacity,transform] duration-150',
        TILE,
        selected ? 'shadow-[0_0_0_2px_var(--accent),0_10px_22px_-10px_var(--accent)]' : current ? 'shadow-[0_0_0_1.5px_color-mix(in_srgb,var(--accent)_55%,transparent)]' : 'opacity-80 hover:opacity-100',
      )}
    >
      {absent ? (
        <span className="absolute inset-0 grid place-items-center gap-0.5 bg-raised px-2 text-center text-[11px] font-medium leading-tight text-foreground">
          <FileWarning className="size-4 text-accent-text" />
          {t('editor.storyboard.fileMissing')}
        </span>
      ) : null}
      {!thumbnail && !absent && (clip.kind === 'photo' || clip.kind === 'video') ? <Skeleton className="absolute inset-0 rounded-none" /> : null}
      {clip.kind === 'map' && clip.map ? <MapThumb spec={clip.map} className="size-full object-cover" /> : null}
      {thumbnail && clip.kind !== 'map' && !secondThumbnail ? <img src={fileUrl(thumbnail)} alt="" loading="lazy" decoding="async" className="size-full object-cover" draggable={false} /> : null}
      {thumbnail && secondThumbnail ? (
        <span className="flex size-full gap-px bg-black" data-pair-thumbs="">
          <img src={fileUrl(thumbnail)} alt="" loading="lazy" decoding="async" className="h-full min-w-0 flex-1 object-cover" draggable={false} />
          <img src={fileUrl(secondThumbnail)} alt="" loading="lazy" decoding="async" className="h-full min-w-0 flex-1 object-cover" draggable={false} />
        </span>
      ) : null}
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
      {motion !== 'still' ? (
        <span className="absolute left-1.5 top-1.5 grid size-5 place-items-center rounded bg-black/60 text-white" title={t(motion === 'motion' ? 'editor.storyboard.motionBadge' : 'editor.storyboard.motionStillBadge')}>
          <Aperture className="size-3" aria-label={t(motion === 'motion' ? 'editor.storyboard.motionBadge' : 'editor.storyboard.motionStillBadge')} role="img" />
        </span>
      ) : null}
      {clip.durationLocked ? (
        <span className="absolute right-1.5 top-1.5 grid size-5 place-items-center rounded bg-black/60 text-white">
          <Lock className="size-3" />
        </span>
      ) : null}
      {current ? <span className="absolute inset-x-0 bottom-0 h-[3px] bg-accent" /> : null}
      <span className="absolute bottom-1.5 left-1.5 rounded bg-black/65 px-1.5 text-[11px] leading-5 tabular text-white">{t('common.seconds_short', { value: shortSeconds(seconds) })}</span>
    </button>
  );
});

/** What a card does. The same object for the life of the storyboard, so the cards are only drawn again when what they show changes. */
interface CardActions {
  click: (id: string, e: React.MouseEvent) => void;
  menuOpened: (id: string) => void;
  action: (action: SceneAction, id: string) => void;
  moveTo: (section: string, id: string) => void;
  transition: (id: string) => void;
  dragStart: () => void;
  dragEnd: () => void;
  focusStop: React.FocusEventHandler<HTMLButtonElement>;
}

const NO_SECTIONS: readonly { id: string; name: string }[] = [];

const WHILE_DRAG = { scale: 1.06, zIndex: 20, boxShadow: '0 18px 30px -12px rgba(0,0,0,0.6)' };
const SPRING = { type: 'spring', stiffness: 520, damping: 40, mass: 0.8 } as const;

/** One scene of the strip: its card, its right-click menu and the chip of its transition. */
const SceneCard = memo(function SceneCard({
  clip,
  index,
  seconds,
  thumbnail,
  secondThumbnail,
  current,
  selected,
  absent,
  motion,
  transition,
  transitionSelected,
  cardStop,
  chipStop,
  sections,
  actions,
}: {
  clip: Clip;
  index: number;
  seconds: number;
  thumbnail: string | null;
  secondThumbnail: string | null;
  current: boolean;
  selected: boolean;
  absent: boolean;
  motion: MotionMode;
  /** Name of the transition to the next scene; null for the last one. */
  transition: string | null;
  transitionSelected: boolean;
  cardStop: number;
  chipStop: number;
  sections: readonly { id: string; name: string }[];
  actions: CardActions;
}): React.JSX.Element {
  const { t } = useT();
  const id = clip.id;
  return (
    <Reorder.Item as="div" value={id} role="listitem" className="flex shrink-0 items-center" whileDrag={WHILE_DRAG} transition={SPRING} onDragStart={actions.dragStart} onDragEnd={actions.dragEnd}>
      <C.Root onOpenChange={(open) => open && actions.menuOpened(id)}>
        <C.Trigger asChild>
          <div className="contents">
            <Thumb clip={clip} index={index} seconds={seconds} thumbnail={thumbnail} secondThumbnail={secondThumbnail} current={current} selected={selected} onClick={(e) => actions.click(id, e)} tabIndex={cardStop} onFocusStop={actions.focusStop} absent={absent} motion={motion} />
          </div>
        </C.Trigger>
        <C.Portal>
          <C.Content className="z-50 min-w-[200px] rounded-xl border border-border bg-surface p-1.5 shadow-2xl outline-none data-[state=open]:animate-in data-[state=open]:fade-in-0 motion-reduce:animate-none">
            {MENU.map((m) => (
              <C.Item key={m.action} onSelect={() => actions.action(m.action, id)} className={cn('flex cursor-default select-none items-center rounded-lg px-3 py-2 text-sm outline-none data-[highlighted]:bg-raised', m.danger && 'text-destructive')}>
                {t(m.labelKey)}
              </C.Item>
            ))}
            {sections.length > 0 ? <C.Separator className="my-1 h-px bg-border" /> : null}
            {sections.map((s) => (
              <C.Item key={s.id} onSelect={() => actions.moveTo(s.id, id)} className="flex max-w-[280px] cursor-default select-none items-center rounded-lg px-3 py-2 text-sm outline-none data-[highlighted]:bg-raised">
                <span className="truncate">{t('sections.moveScenesTo', { name: s.name })}</span>
              </C.Item>
            ))}
          </C.Content>
        </C.Portal>
      </C.Root>
      <div className="grid w-9 place-items-center">
        {transition !== null ? <Chip name={transition} selected={transitionSelected} onClick={() => actions.transition(id)} label={t('editor.storyboard.transition')} stop={`chip:${id}`} tabIndex={chipStop} onFocusStop={actions.focusStop} /> : null}
      </div>
    </Reorder.Item>
  );
});

/** The film as cards: drag to reorder, click to select (Ctrl or Shift for several), the chips between cards change the transition. */
export const Storyboard = memo(function Storyboard({ film, visible, thumbnails, currentId, selection, onSelect, onReorder, onAdd, onAction, missing, sections = NO_SECTIONS, onMoveTo }: Props): React.JSX.Element {
  const { t } = useT();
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

  const byId = useMemo(() => new Map(clips.map((c, i) => [c.id, { clip: c, index: i }])), [clips]);
  const start = Math.min(range.start, order.length);
  const end = Math.min(Math.max(range.end, start), order.length);
  const windowIds = order.slice(start, end);
  const selected = useMemo(() => new Set(selection?.type === 'clips' ? selection.ids : []), [selection]);
  // The cover borrows the picture of the first scene that has one (a map scene in front has none).
  const firstThumb = useMemo(() => clips.map((c) => thumbnails[c.id]).find((t): t is string => !!t) ?? null, [clips, thumbnails]);

  // One tab stop for the whole row: the arrow keys move between cards and transitions.
  const [activeStop, setActiveStop] = useState<string | null>(null);
  const stopOf = (key: string): number => ((activeStop ?? (selection?.type === 'clips' && selection.ids[0] ? `card:${selection.ids[0]}` : currentId && currentId !== 'intro' ? `card:${currentId}` : hasIntro ? 'intro' : `card:${clips[0]?.id ?? ''}`)) === key ? 0 : -1);
  const onFocusStop = useCallback((e: React.FocusEvent<HTMLElement>): void => setActiveStop(e.currentTarget.dataset.stop ?? null), []);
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
  const stableClick = useStable(click);
  const menuOpened = useStable((id: string) => {
    if (!selected.has(id)) {
      anchor.current = id;
      onSelect({ type: 'clips', ids: [id] }, { clipId: id });
    }
  });
  const action = useStable((what: SceneAction, id: string) => onAction?.(what, id));
  const transition = useStable((id: string) => onSelect({ type: 'transition', clipId: id }, null));
  const dragEnd = useStable(() => {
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
  });
  const moveTo = useStable((section: string, id: string) => onMoveTo?.(section, id));
  const actions = useMemo<CardActions>(
    () => ({
      click: stableClick,
      menuOpened,
      action,
      moveTo,
      transition,
      dragStart: () => {
        dragged.current = true;
      },
      dragEnd,
      focusStop: onFocusStop,
    }),
    [stableClick, menuOpened, action, moveTo, transition, dragEnd, onFocusStop],
  );

  return (
    // `layoutScroll`: the cards did not move when the strip did. Without it they slid by as much as it had scrolled (closing the side panel scrolls it), and a drag started then took nothing.
    <animated.div ref={scroller} layoutScroll onScroll={updateRange} className="flex h-full items-center overflow-x-auto overflow-y-hidden px-1 pb-2 pt-1" aria-label={t('editor.storyboard.scenes')} role="list" onKeyDown={onKeyDown}>
      {hasIntro ? (
        <div className="flex shrink-0 items-center" role="listitem">
          <button
            type="button"
            data-stop="intro"
            tabIndex={stopOf('intro')}
            onFocus={onFocusStop}
            onClick={() => onSelect({ type: 'intro' }, { clipId: 'intro' })}
            aria-pressed={selection?.type === 'intro'}
            aria-label={t('editor.storyboard.cover')}
            className={cn(
              'relative block overflow-hidden rounded-lg bg-raised transition-[box-shadow,opacity] duration-150',
              TILE,
              selection?.type === 'intro' ? 'shadow-[0_0_0_2px_var(--accent),0_10px_22px_-10px_var(--accent)]' : currentId === 'intro' ? 'shadow-[0_0_0_1.5px_color-mix(in_srgb,var(--accent)_55%,transparent)]' : 'opacity-80 hover:opacity-100',
            )}
          >
            {firstThumb ? <img src={fileUrl(firstThumb)} alt="" className="size-full object-cover blur-[3px] brightness-50" draggable={false} /> : null}
            <span className={cn('absolute inset-0 grid place-items-center px-2 text-center text-xs font-medium leading-tight', firstThumb ? 'text-white' : 'text-foreground')}>
              {film.intro?.place?.trim() || t('editor.storyboard.coverShort')}
            </span>
          </button>
          <div className="grid w-9 place-items-center">
            {film.intro?.transition ? <Chip name={film.intro.transition.name} selected={selection?.type === 'introTransition'} onClick={() => onSelect({ type: 'introTransition' }, null)} label={t('editor.storyboard.toFirst')} stop="chip:intro" tabIndex={stopOf('chip:intro')} onFocusStop={onFocusStop} /> : null}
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
          return (
            <SceneCard
              key={id}
              clip={clip}
              index={index}
              seconds={visible[index] ?? clip.duration}
              thumbnail={thumbnails[id] ?? null}
              secondThumbnail={clip.pair ? (thumbnails[companionId(id)] ?? null) : null}
              current={currentId === id}
              selected={selected.has(id)}
              absent={!!missing?.has(clip.source)}
              motion={motionModeOf(film, clip)}
              transition={index < clips.length - 1 && clip.transition ? clip.transition.name : null}
              transitionSelected={selection?.type === 'transition' && selection.clipId === id}
              cardStop={stopOf(`card:${id}`)}
              chipStop={stopOf(`chip:${id}`)}
              sections={sections}
              actions={actions}
            />
          );
        })}
      </Reorder.Group>
      <div className="shrink-0" style={{ width: Math.max(0, order.length - end) * ITEM_WIDTH }} aria-hidden />
      <Tip label={t('editor.storyboard.addMedia')}>
        <button
          type="button"
          data-stop="add"
          tabIndex={stopOf('add')}
          onFocus={onFocusStop}
          onClick={onAdd}
          aria-label={t('editor.storyboard.addMedia')}
          className={cn('mx-2 grid shrink-0 place-items-center rounded-lg border border-dashed border-border text-muted-foreground transition-colors hover:border-accent hover:text-accent-text', TILE)}
        >
          <span className="flex flex-col items-center gap-1 text-xs">
            <ImagePlus className="size-5" />
            {t('common.add')}
          </span>
        </button>
      </Tip>
    </animated.div>
  );
});
