import { Aperture, Check, Play } from 'lucide-react';
import * as React from 'react';
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { Skeleton } from '@/components/ui/skeleton';
import { baseName, clock } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { formatDay, gridLayout, sameRows, scrollToRow, visibleRows, type GridLayout, type LibRow, type RowRange } from '@/lib/library';
import { cn } from '@/lib/utils';
import { Stars, useThumb } from './bits';

interface Props {
  items: LibRow[];
  selected: Set<number>;
  onClickItem: (id: number, mods: { shift: boolean; toggle: boolean }) => void;
  onClear: () => void;
  onSelectAll: () => void;
  /** Bumps when the filter changes: the grid goes back to the top. */
  resetKey: string;
  /** The photos are on their way (the library opens, a filter that takes long): grey cells in their place. */
  loading?: boolean;
}

/**
 * The photo grid. Square cells that fill the width, and only the rows near the viewport exist in the page, so thousands of photos scroll
 * as smoothly as ten. Arrow keys move the selection, Shift extends it, Ctrl+A selects all, Esc clears.
 */
export function PhotoGrid({ items, selected, onClickItem, onClear, onSelectAll, resetKey, loading = false }: Props): React.JSX.Element {
  const { t } = useT();
  const scroller = useRef<HTMLDivElement>(null);
  const [size, setSize] = useState({ width: 900, height: 600 });
  const layout = useMemo(() => gridLayout(size.width), [size.width]);
  const count = items.length;
  const rowsAt = useCallback((top: number): RowRange => visibleRows(top, size.height, layout.rowHeight, count, layout.columns), [size.height, layout, count]);
  // only the rows on screen are state: scrolling within a row, which is what most wheel steps do, draws nothing
  const [scrolled, setScrolled] = useState<RowRange>(() => rowsAt(0));
  const onScrolled = useCallback((top: number): void => setScrolled((old) => {
    const next = rowsAt(top);
    return sameRows(old, next) ? old : next;
  }), [rowsAt]);

  useLayoutEffect(() => {
    const el = scroller.current;
    if (!el) {
      return;
    }
    const measure = (): void => setSize({ width: el.clientWidth, height: el.clientHeight });
    measure();
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  useEffect(() => {
    scroller.current?.scrollTo({ top: 0 });
  }, [resetKey]);
  // the window or the list changed under the same scroll position (and the first time, once the size is known)
  useLayoutEffect(() => onScrolled(scroller.current?.scrollTop ?? 0), [onScrolled, resetKey]);

  // a list that has just got shorter can still have the rows of the long one
  const range = scrolled.rows === Math.ceil(count / layout.columns) ? scrolled : rowsAt(scroller.current?.scrollTop ?? 0);
  const first = range.start * layout.columns;
  const last = Math.min(items.length, range.end * layout.columns);
  const slice = items.slice(first, last);

  const move = useCallback(
    (delta: number, shift: boolean) => {
      if (items.length === 0) {
        return;
      }
      // the last photo of the selection that is in the grid (with everything selected, looking each one up would be the list times itself)
      const last = [...selected].at(-1);
      let from = last === undefined ? -1 : items.findIndex((i) => i.id === last);
      if (from < 0) {
        from = delta > 0 ? -1 : items.length;
      }
      const to = Math.min(items.length - 1, Math.max(0, from + delta));
      onClickItem(items[to]!.id, { shift, toggle: false });
      const el = scroller.current;
      if (el) {
        const target = scrollToRow(Math.floor(to / layout.columns), el.scrollTop, el.clientHeight, layout.rowHeight);
        if (target != null) {
          el.scrollTo({ top: target });
        }
      }
    },
    [items, selected, onClickItem, layout],
  );

  const onKeyDown = (e: React.KeyboardEvent): void => {
    if ((e.target as HTMLElement).tagName === 'INPUT') {
      return;
    }
    const key = e.key;
    if (key === 'ArrowRight') {
      e.preventDefault();
      move(1, e.shiftKey);
    } else if (key === 'ArrowLeft') {
      e.preventDefault();
      move(-1, e.shiftKey);
    } else if (key === 'ArrowDown') {
      e.preventDefault();
      move(layout.columns, e.shiftKey);
    } else if (key === 'ArrowUp') {
      e.preventDefault();
      move(-layout.columns, e.shiftKey);
    } else if (key === 'Escape') {
      onClear();
    } else if ((e.ctrlKey || e.metaKey) && key.toLowerCase() === 'a') {
      e.preventDefault();
      onSelectAll();
    }
  };

  return (
    <div className="relative h-full min-h-0">
    <div
      ref={scroller}
      role="listbox"
      aria-multiselectable="true"
      aria-label={t('library.grid.label')}
      aria-busy={loading}
      tabIndex={0}
      onKeyDown={onKeyDown}
      onScroll={(e) => onScrolled(e.currentTarget.scrollTop)}
      // the scroll bar keeps its place: the cells are the same size with a screen of photos, with thousands and while they load
      style={{ scrollbarGutter: 'stable' }}
      className="relative h-full min-h-0 overflow-y-auto rounded-xl pr-1 outline-none focus-visible:ring-2 focus-visible:ring-ring/60"
      data-testid="library-grid"
    >
      {loading ? (
        <GreyCells layout={layout} height={size.height} />
      ) : (
        <div style={{ height: range.rows * layout.rowHeight, position: 'relative' }}>
          {slice.map((item, k) => (
            <Cell key={item.id} item={item} selected={selected.has(item.id)} index={first + k} layout={layout} onClick={onClickItem} />
          ))}
        </div>
      )}
    </div>
      {loading ? null : <DateBadge items={items} first={first} />}
    </div>
  );
}

/** Where the cell number `index` goes. */
function placeOf(index: number, layout: GridLayout): React.CSSProperties {
  return { position: 'absolute', top: Math.floor(index / layout.columns) * layout.rowHeight, left: (index % layout.columns) * (layout.cell + layout.gap), width: layout.cell, height: layout.cell };
}

/** A screen of grey cells, each the size and in the place of the photo that will take it. */
function GreyCells({ layout, height }: { layout: GridLayout; height: number }): React.JSX.Element {
  const { t } = useT();
  const count = Math.max(1, Math.ceil(height / layout.rowHeight)) * layout.columns;
  return (
    <div className="relative h-full overflow-hidden" role="status">
      <span className="sr-only">{t('library.loading')}</span>
      {Array.from({ length: count }, (_, i) => (
        <Skeleton key={i} style={placeOf(i, layout)} />
      ))}
    </div>
  );
}

/** The month of the first row in view, floating at the top while the grid scrolls (a long library needs to say where you are). */
function DateBadge({ items, first }: { items: LibRow[]; first: number }): React.JSX.Element | null {
  const item = items[Math.min(first + 2, items.length - 1)];
  if (!item || first === 0) {
    return null;
  }
  return (
    <div className="pointer-events-none absolute bottom-3 right-5 rounded-full bg-background/85 px-3 py-1.5 text-xs font-medium text-foreground shadow-lg ring-1 ring-border backdrop-blur" aria-hidden="true">
      {formatDay(item.takenAt, false)}
    </div>
  );
}

const Cell = React.memo(function Cell({ item, selected, index, layout, onClick }: { item: LibRow; selected: boolean; index: number; layout: GridLayout; onClick: Props['onClickItem'] }): React.JSX.Element {
  const { t } = useT();
  const url = useThumb(item.path, 360);
  return (
    <button
      type="button"
      role="option"
      aria-selected={selected}
      aria-label={baseName(item.path)}
      data-testid="library-cell"
      onClick={(e) => onClick(item.id, { shift: e.shiftKey, toggle: e.ctrlKey || e.metaKey })}
      style={placeOf(index, layout)}
      className={cn('group overflow-hidden rounded-lg bg-raised outline-none transition-[box-shadow,transform] focus-visible:ring-2 focus-visible:ring-ring', selected && 'ring-[3px] ring-accent')}
    >
      {url ? <img src={url} alt="" loading="lazy" decoding="async" draggable={false} className={cn('pop-in size-full object-cover transition-transform duration-300 group-hover:scale-[1.03]', selected && 'scale-[0.94] rounded-md')} /> : <Skeleton className="size-full" />}
      <span className="pointer-events-none absolute inset-x-0 bottom-0 flex items-end justify-between bg-gradient-to-t from-black/60 to-transparent px-1.5 pb-1 pt-6 text-white opacity-0 transition-opacity group-hover:opacity-100">
        {item.rating > 0 ? <Stars value={item.rating} size="sm" label={t('library.stars.n', { count: item.rating })} /> : <span />}
        {item.kind === 'video' ? <span className="text-[11px] tabular">{clock(item.duration)}</span> : null}
      </span>
      {item.rating > 0 ? (
        <span className="pointer-events-none absolute bottom-1 left-1.5 flex items-center gap-0.5 rounded-full bg-black/55 px-1.5 py-0.5 text-[11px] font-medium text-accent group-hover:hidden" aria-hidden="true">
          {'★'.repeat(item.rating)}
        </span>
      ) : null}
      {item.kind === 'video' ? (
        <span className="pointer-events-none absolute right-1.5 top-1.5 grid size-6 place-items-center rounded-full bg-black/55 text-white" aria-label={t('library.grid.video')}>
          <Play className="size-3 fill-current" />
        </span>
      ) : null}
      {item.motion && item.kind === 'photo' ? (
        <span className="pointer-events-none absolute right-1.5 top-1.5 grid size-6 place-items-center rounded-full bg-black/55 text-white" role="img" aria-label={t('library.grid.motion')}>
          <Aperture className="size-3.5" />
        </span>
      ) : null}
      <span
        className={cn('pointer-events-none absolute left-1.5 top-1.5 grid size-6 place-items-center rounded-full border-2 transition-opacity', selected ? 'border-accent bg-accent text-accent-foreground opacity-100' : 'border-white/80 bg-black/30 text-transparent opacity-0 group-hover:opacity-100')}
        aria-hidden="true"
      >
        <Check className="size-3.5" strokeWidth={3} />
      </span>
    </button>
  );
});
