import { Aperture, Check, Play } from 'lucide-react';
import * as React from 'react';
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { baseName, clock } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { formatDay, gridLayout, scrollToRow, visibleRows, type LibRow } from '@/lib/library';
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
}

/**
 * The photo grid. Square cells that fill the width, and only the rows near the viewport exist in the page, so thousands of photos scroll
 * as smoothly as ten. Arrow keys move the selection, Shift extends it, Ctrl+A selects all, Esc clears.
 */
export function PhotoGrid({ items, selected, onClickItem, onClear, onSelectAll, resetKey }: Props): React.JSX.Element {
  const { t } = useT();
  const scroller = useRef<HTMLDivElement>(null);
  const [size, setSize] = useState({ width: 900, height: 600 });
  const [scrollTop, setScrollTop] = useState(0);
  const layout = useMemo(() => gridLayout(size.width), [size.width]);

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
    setScrollTop(0);
  }, [resetKey]);

  const range = visibleRows(scrollTop, size.height, layout.rowHeight, items.length, layout.columns);
  const first = range.start * layout.columns;
  const last = Math.min(items.length, range.end * layout.columns);
  const slice = items.slice(first, last);

  const move = useCallback(
    (delta: number, shift: boolean) => {
      if (items.length === 0) {
        return;
      }
      const ids = items.map((i) => i.id);
      const current = [...selected].map((id) => ids.indexOf(id)).filter((i) => i >= 0);
      const from = current.length > 0 ? current[current.length - 1]! : delta > 0 ? -1 : items.length;
      const to = Math.min(items.length - 1, Math.max(0, from + delta));
      onClickItem(ids[to]!, { shift, toggle: false });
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
      tabIndex={0}
      onKeyDown={onKeyDown}
      onScroll={(e) => setScrollTop(e.currentTarget.scrollTop)}
      className="relative h-full min-h-0 overflow-y-auto rounded-xl pr-1 outline-none focus-visible:ring-2 focus-visible:ring-ring/60"
      data-testid="library-grid"
    >
      <div style={{ height: range.rows * layout.rowHeight, position: 'relative' }}>
        {slice.map((item, k) => {
          const index = first + k;
          const row = Math.floor(index / layout.columns);
          const col = index % layout.columns;
          return (
            <Cell
              key={item.id}
              item={item}
              selected={selected.has(item.id)}
              style={{ position: 'absolute', top: row * layout.rowHeight, left: col * (layout.cell + layout.gap), width: layout.cell, height: layout.cell }}
              onClick={onClickItem}
            />
          );
        })}
      </div>
    </div>
      <DateBadge items={items} first={first} />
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

const Cell = React.memo(function Cell({ item, selected, style, onClick }: { item: LibRow; selected: boolean; style: React.CSSProperties; onClick: Props['onClickItem'] }): React.JSX.Element {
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
      style={style}
      className={cn('group overflow-hidden rounded-lg bg-raised outline-none transition-[box-shadow,transform] focus-visible:ring-2 focus-visible:ring-ring', selected && 'ring-[3px] ring-accent')}
    >
      {url ? <img src={url} alt="" loading="lazy" draggable={false} className={cn('pop-in size-full object-cover transition-transform duration-300 group-hover:scale-[1.03]', selected && 'scale-[0.94] rounded-md')} /> : <span className="breathe block size-full bg-raised" />}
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
