import { ChevronDown, EyeOff, Film, FolderPlus, Sparkles } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { Spinner } from '@/components/ui/spinner';
import { Tip } from '@/components/ui/tooltip';
import { useT } from '@/lib/i18n';
import { formatSpan, labelKey, type Memory, type MemoryPhoto } from '@/lib/memories';
import { thumbnail } from '@/lib/media';
import { fileUrl } from '@/lib/rpc';
import { cn } from '@/lib/utils';

/** A picture of a suggestion: a cached thumbnail of the photo, a soft placeholder while it is made or when it cannot be. */
function Picture({ photo, size, className }: { photo: MemoryPhoto | undefined; size: number; className?: string }): React.JSX.Element {
  const [src, setSrc] = useState<string | null>(null);
  const path = photo?.path;
  useEffect(() => {
    setSrc(null);
    if (!path) {
      return;
    }
    let alive = true;
    void thumbnail(path, size)
      .then((p) => alive && setSrc(p))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [path, size]);
  // absolutely placed in a relative box: the size of the box (not the shape of the photo) decides the size of the card
  return src ? <img src={fileUrl(src)} alt="" draggable={false} className={cn('pop-in absolute inset-0 size-full object-cover', className)} /> : <Skeleton className={cn('absolute inset-0 size-full rounded-none', className)} />;
}

/** The cover big on the left and the other thumbnails stacked beside it: the whole story at a glance. */
function Mosaic({ memory, compact, wide }: { memory: Memory; compact: boolean; wide: boolean }): React.JSX.Element {
  const rest = memory.thumbs.filter((p) => p.id !== memory.cover.id).slice(0, 3);
  if (wide) {
    // the cover with the other thumbnails in a strip under it
    return (
      <div className="flex w-[148px] shrink-0 flex-col gap-0.5 self-stretch overflow-hidden bg-background" aria-hidden="true">
        <div className="relative min-h-[104px] flex-1 overflow-hidden">
          <Picture photo={memory.cover} size={480} />
        </div>
        {rest.length > 0 ? (
          <div className="grid h-9 shrink-0 gap-0.5" style={{ gridTemplateColumns: `repeat(${rest.length}, minmax(0, 1fr))` }}>
            {rest.map((p) => (
              <div key={p.id} className="relative min-w-0 overflow-hidden">
                <Picture photo={p} size={240} />
              </div>
            ))}
          </div>
        ) : null}
      </div>
    );
  }
  return (
    <div className={cn('grid gap-0.5 overflow-hidden bg-background', compact ? 'aspect-[16/8]' : 'aspect-[16/10]', rest.length > 0 ? 'grid-cols-[2fr_1fr] grid-rows-3' : 'grid-cols-1')} aria-hidden="true">
      <div className="relative row-span-3 min-h-0 overflow-hidden">
        <Picture photo={memory.cover} size={480} />
      </div>
      {rest.map((p) => (
        <div key={p.id} className="relative min-h-0 overflow-hidden">
          <Picture photo={p} size={240} />
        </div>
      ))}
    </div>
  );
}

export interface MemoryCardProps {
  memory: Memory;
  /** The name of the theme the film starts with (the card says so; the person can still change it on the next screen). */
  themeName: string | null;
  busy: boolean;
  compact?: boolean;
  /** `poster`: the pictures on top (the start screen); `wide`: the pictures on the left, a low card for the library. */
  layout?: 'poster' | 'wide';
  className?: string;
  onCreate: (memory: Memory) => void;
  onDismiss: (memory: Memory) => void;
}

export function MemoryCard({ memory, themeName, busy, compact = false, layout = 'poster', className, onCreate, onDismiss }: MemoryCardProps): React.JSX.Element {
  const { t } = useT();
  const counts = [t('common.photos', { count: memory.photos }), memory.videos > 0 ? t('common.videos', { count: memory.videos }) : null].filter(Boolean).join(' · ');
  const wide = layout === 'wide';
  return (
    <article
      data-testid="memory-card"
      data-kind={memory.kind}
      data-key={memory.key}
      aria-label={memory.title}
      className={cn('group relative flex min-w-0 overflow-hidden rounded-2xl border border-border bg-surface transition-[border-color,box-shadow] duration-200 hover:border-accent/60 hover:shadow-[0_10px_34px_-18px_var(--accent)] motion-reduce:transition-none', wide ? 'flex-row' : 'flex-col', className)}
    >
      <Mosaic memory={memory} compact={compact} wide={wide} />
      <div className={cn('flex min-h-0 min-w-0 flex-1 flex-col gap-1.5', compact || wide ? 'p-3' : 'p-3.5')}>
        <span className="flex items-center gap-2 text-[11px] font-medium uppercase tracking-wide text-accent-text">
          <span className="shrink-0">{t(labelKey(memory))}</span>
          {themeName ? <span className="truncate font-normal normal-case tracking-normal text-muted-foreground">· {t('memories.theme', { name: themeName })}</span> : null}
        </span>
        <h3 className="line-clamp-2 break-words font-display text-[17px] font-semibold leading-snug tracking-tight" title={memory.title}>
          {memory.title}
        </h3>
        <p className="truncate text-xs text-muted-foreground tabular">
          {formatSpan(memory)} · {counts}
        </p>
        <p className="line-clamp-2 text-xs text-muted-foreground" title={memory.reason}>
          {memory.reason}
        </p>
        <div className="mt-auto flex items-center gap-2 pt-2">
          <Button variant="primary" className="h-9 min-w-0 flex-1 px-3" disabled={busy} onClick={() => onCreate(memory)}>
            {busy ? <Spinner /> : <Film />} {t('memories.create')}
          </Button>
          <Tip label={t('memories.dismiss')}>
            <Button variant="ghost" size="icon" className="size-9" aria-label={`${t('memories.dismiss')}: ${memory.title}`} disabled={busy} onClick={() => onDismiss(memory)}>
              <EyeOff />
            </Button>
          </Tip>
        </div>
      </div>
    </article>
  );
}

interface RowProps {
  items: Memory[];
  themeNames: Record<string, string>;
  busyKey: string | null;
  onCreate: (memory: Memory) => void;
  onDismiss: (memory: Memory) => void;
  compact?: boolean;
  layout?: 'poster' | 'wide';
  /** How wide each card is (a row scrolls sideways; a grid wraps). */
  cardClass?: string;
}

/** The suggestions as cards in one row that scrolls sideways. */
export function MemoryRow({ items, themeNames, busyKey, onCreate, onDismiss, compact = false, layout = 'poster', cardClass = 'w-[272px]' }: RowProps): React.JSX.Element {
  return (
    <ul className="-mx-1 flex snap-x gap-4 overflow-x-auto px-1 pb-2 pt-1" data-testid="memories-row">
      {items.map((m) => (
        <li key={m.key} className={cn('flex shrink-0 snap-start', cardClass)}>
          <MemoryCard memory={m} themeName={themeNames[m.theme] ?? null} busy={busyKey === m.key} compact={compact} layout={layout} className="w-full" onCreate={onCreate} onDismiss={onDismiss} />
        </li>
      ))}
    </ul>
  );
}

/** The title of the section: the name, what it is and (in the library) a way to fold it away. */
export function MemoriesHeader({ count, collapsed, onToggle }: { count: number; collapsed?: boolean; onToggle?: () => void }): React.JSX.Element {
  const { t } = useT();
  const title = (
    <>
      <Sparkles className="size-4 text-accent-text" aria-hidden="true" />
      <h2 className="font-display text-lg font-semibold tracking-tight">{t('memories.title')}</h2>
      <span className="tabular rounded-full bg-raised px-2 py-0.5 text-xs text-muted-foreground">{count}</span>
    </>
  );
  return (
    <div className="flex items-center gap-3">
      {onToggle ? (
        <button
          type="button"
          onClick={onToggle}
          aria-expanded={!collapsed}
          aria-label={collapsed ? t('memories.show') : t('memories.hide')}
          className="-ml-1 flex items-center gap-2 rounded-lg px-1 py-0.5 outline-none hover:bg-raised focus-visible:ring-2 focus-visible:ring-accent"
        >
          {title}
          <ChevronDown className={cn('size-4 text-muted-foreground transition-transform motion-reduce:transition-none', collapsed && '-rotate-90')} aria-hidden="true" />
        </button>
      ) : (
        <div className="flex items-center gap-2">{title}</div>
      )}
      <span className="hidden truncate text-sm text-muted-foreground min-[1100px]:block">{t('memories.subtitle')}</span>
    </div>
  );
}

/** A soft hint for an empty library: add a folder and films will be suggested. */
export function MemoriesHint({ onAddFolder }: { onAddFolder: () => void }): React.JSX.Element {
  const { t } = useT();
  return (
    <div data-testid="memories-hint" className="flex items-center gap-3 rounded-xl border border-dashed border-border px-4 py-3 text-sm text-muted-foreground">
      <Sparkles className="size-4 shrink-0 text-accent-text" aria-hidden="true" />
      <span className="min-w-0 flex-1">{t('memories.hint')}</span>
      <Button variant="outline" className="h-9 shrink-0" onClick={onAddFolder}>
        <FolderPlus /> {t('memories.hint.action')}
      </Button>
    </div>
  );
}
