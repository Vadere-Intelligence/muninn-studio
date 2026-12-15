import { Ban, ChevronDown, Dices, FileUp, Heart, Search, X } from 'lucide-react';
import { registerTransitionMasks } from 'muninn-renderer';
import { toast } from 'sonner';
import * as React from 'react';
import { useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { TRANSITION_FAMILIES, transitionFamily, transitionLabel } from '@/lib/edit';
import { rpc } from '@/lib/rpc';
import { importShader, loadUserShaders } from '@/lib/shaders';
import type { Style, TransitionInfo } from '@/lib/types';
import { REST, TransitionPreviewer } from '@/lib/transitionPreview';
import { pickTransition } from '@/lib/bulk';
import { getTransitionPrefs, prefState, togglePref, useTransitionPrefs, type PrefState, type TransitionPrefs } from '@/lib/transitionPrefs';
import { cn } from '@/lib/utils';
import { dataLabel } from '@/lib/dataLabels';
import { getLocale, t, useT } from '@/lib/i18n';

/** The name of a transition in the active language. */
function labelOf(name: string): string {
  return dataLabel('transition', name, transitionLabel(name));
}

/** The family that holds the imported transitions («Mis efectos»): the last one of the list. */
const MINE_FAMILY: string = TRANSITION_FAMILIES[TRANSITION_FAMILIES.length - 1]!;
const RECOMMENDED_ID = 'recommended';

function familyName(family: string): string {
  if (family === RECOMMENDED_ID) {
    return t('inspector.picker.recommended');
  }
  return family === MINE_FAMILY ? t('inspector.fx.mine') : dataLabel('transitionFamily', family, family);
}

let listPromise: Promise<TransitionInfo[]> | null = null;

/** The transition catalogue of the server (loaded once). */
export function loadTransitions(): Promise<TransitionInfo[]> {
  if (!listPromise) {
    listPromise = Promise.all([rpc<{ transitions: TransitionInfo[] }>('transition.list', {}).promise, loadUserShaders().catch(() => [])]).then(([r]) => {
      registerTransitionMasks(Object.fromEntries(r.transitions.filter((t) => t.mask).map((t) => [t.name, t.mask as string])));
      return r.transitions;
    });
    listPromise.catch(() => {
      listPromise = null;
    });
  }
  return listPromise;
}

/** Forget the loaded list (after importing a transition) so the next load asks the server again. */
export function resetTransitions(): void {
  listPromise = null;
}

export function useTransitions(reload = 0): TransitionInfo[] {
  const [list, setList] = useState<TransitionInfo[]>([]);
  useEffect(() => {
    let alive = true;
    void loadTransitions().then((l) => alive && setList(l));
    return () => {
      alive = false;
    };
  }, [reload]);
  return list;
}

/** A random transition that suits the style, different from the current one; honours the favourites and bans. */
export function randomTransition(list: TransitionInfo[], style: Style, current: string, rng: () => number = Math.random, prefs: TransitionPrefs = getTransitionPrefs()): string | null {
  return pickTransition(list, style, new Set([current]), rng, prefs);
}

const RECOMMENDED = 15;

function ease(p: number): number {
  return 0.5 - 0.5 * Math.cos(Math.PI * p);
}

/** Heart (favourite) and ban toggles: visible on hover or focus, and always when active. */
export function PrefButtons({ state, label, onFavourite, onBan, className, compact = false }: { state: PrefState; label: string; onFavourite: () => void; onBan: () => void; className?: string; compact?: boolean }): React.JSX.Element {
  const { t } = useT();
  const base = (compact ? 'grid size-5' : 'grid size-6') + ' place-items-center rounded-md bg-black/60 text-white outline-offset-1 transition-opacity hover:bg-black/80 focus-visible:opacity-100 focus-visible:outline-2 focus-visible:outline-[var(--accent)]';
  return (
    <span className={cn('flex gap-1', className)}>
      <button type="button" aria-pressed={state === 'favourite'} aria-label={t('inspector.picker.favouriteOf', { name: label })} title={t('inspector.picker.favourite')} onClick={onFavourite} className={cn(base, state === 'favourite' ? 'opacity-100' : 'opacity-0 group-focus-within:opacity-100 group-hover:opacity-100')}>
        <Heart className={cn(compact ? 'size-3' : 'size-3.5', state === 'favourite' && 'fill-[var(--accent)] text-[var(--accent)]')} aria-hidden />
      </button>
      <button type="button" aria-pressed={state === 'banned'} aria-label={t('inspector.picker.banOf', { name: label })} title={t('inspector.picker.ban')} onClick={onBan} className={cn(base, state === 'banned' ? 'opacity-100' : 'opacity-0 group-focus-within:opacity-100 group-hover:opacity-100')}>
        <Ban className={cn(compact ? 'size-3' : 'size-3.5', state === 'banned' && 'text-red-400')} aria-hidden />
      </button>
    </span>
  );
}

function Tile({ info, selected, state, onPref, register, onHover, onPick, previewer }: { info: TransitionInfo; selected: boolean; state: PrefState; onPref: (kind: 'favourite' | 'banned') => void; register: (name: string, ctx: CanvasRenderingContext2D | null) => void; onHover: (name: string | null) => void; onPick: () => void; previewer: TransitionPreviewer }): React.JSX.Element {
  useT();
  const canvas = useRef<HTMLCanvasElement>(null);
  const [drawn, setDrawn] = useState(false);
  useLayoutEffect(() => {
    const ctx = canvas.current?.getContext('2d') ?? null;
    register(info.name, ctx);
    let alive = true;
    if (ctx) {
      if (previewer.paintKept(info.name, ctx)) {
        setDrawn(true);
      } else {
        // a tile that cannot be drawn stops breathing too: its name is what is left
        setDrawn(false);
        void previewer.draw(info.name, REST, ctx).then(() => alive && setDrawn(true));
      }
    }
    return () => {
      alive = false;
      register(info.name, null);
    };
  }, [info.name, previewer, register]);
  const label = labelOf(info.name);
  return (
    <div className="group relative" onPointerEnter={() => onHover(info.name)} onPointerLeave={() => onHover(null)}>
      <button
        type="button"
        onClick={onPick}
        onFocus={() => onHover(info.name)}
        onBlur={() => onHover(null)}
        aria-pressed={selected}
        aria-label={label}
        aria-busy={!drawn}
        data-transition={info.name}
        className={cn('relative block w-full overflow-hidden rounded-lg bg-raised outline-offset-2 transition-shadow', selected ? 'shadow-[0_0_0_2px_var(--accent)]' : 'hover:shadow-[0_0_0_1.5px_var(--muted-foreground)]')}
      >
        <canvas ref={canvas} width={192} height={108} className={cn('block aspect-video w-full', state === 'banned' && 'opacity-40 grayscale')} />
        {drawn ? null : <Skeleton className="absolute inset-0" />}
        <span className="absolute inset-x-0 bottom-0 line-clamp-2 bg-gradient-to-t from-black/80 via-black/50 to-transparent px-1.5 pb-1 pt-5 text-left text-[11px] leading-tight text-white">{label}</span>
      </button>
      <PrefButtons state={state} label={label} onFavourite={() => onPref('favourite')} onBan={() => onPref('banned')} className="absolute right-1 top-1 flex-col gap-0.5" compact />
    </div>
  );
}

/** Grid of live previews: every tile is the real transition between the two neighbouring scenes. */
export function TransitionPicker({ current, style, fromThumb, toThumb, onPick }: { current: string; style: Style; fromThumb: string; toThumb: string; onPick: (name: string) => void }): React.JSX.Element {
  const { t, locale } = useT();
  const [reload, setReload] = useState(0);
  const list = useTransitions(reload);
  const [onlyFavourites, setOnlyFavourites] = useState(false);
  const [prefs, setPrefs] = useTransitionPrefs();
  const [hover, setHover] = useState<string | null>(null);
  const ctxs = useRef(new Map<string, CanvasRenderingContext2D>());
  const previewer = useMemo(() => new TransitionPreviewer(fromThumb, toThumb), [fromThumb, toThumb]);
  useEffect(() => () => previewer.dispose(), [previewer]);

  const [query, setQuery] = useState('');
  const [openFamilies, setOpenFamilies] = useState<Set<string>>(() => new Set([RECOMMENDED_ID]));
  const groups = useMemo(() => {
    const usable = list.filter((t) => !t.banned && (!onlyFavourites || prefState(prefs, t.name, t.family) === 'favourite'));
    const byLabel = (a: TransitionInfo, b: TransitionInfo): number => labelOf(a.name).localeCompare(labelOf(b.name), locale);
    const recommended = usable.filter((t) => t.weights[style] > 0).sort((a, b) => b.weights[style] - a.weights[style] || byLabel(a, b)).slice(0, RECOMMENDED);
    const families = TRANSITION_FAMILIES.map((family) => ({ title: family as string, items: usable.filter((t) => transitionFamily(t.name) === family).sort(byLabel) })).filter((g) => g.items.length > 0);
    return [{ title: RECOMMENDED_ID, items: recommended }, ...families];
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [list, style, onlyFavourites, prefs, locale]);
  const needle = query.trim().toLocaleLowerCase(locale).normalize('NFD').replace(/[\u0300-\u036f]/g, '');
  const matches = useMemo(() => {
    if (!needle) {
      return null;
    }
    const fold = (x: string): string => x.toLocaleLowerCase(locale).normalize('NFD').replace(/[\u0300-\u036f]/g, '');
    return list.filter((t) => !t.banned && (!onlyFavourites || prefState(prefs, t.name, t.family) === 'favourite') && (fold(labelOf(t.name)).includes(needle) || fold(familyName(transitionFamily(t.name))).includes(needle)));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [list, needle, onlyFavourites, prefs, locale]);
  const toggle = (title: string): void =>
    setOpenFamilies((prev) => {
      const next = new Set(prev);
      if (!next.delete(title)) {
        next.add(title);
      }
      return next;
    });
  const currentFamily = transitionFamily(current);
  useEffect(() => {
    setOpenFamilies((prev) => (prev.has(currentFamily) ? prev : new Set([...prev, currentFamily])));
  }, [currentFamily]);

  const register = React.useCallback((name: string, ctx: CanvasRenderingContext2D | null) => {
    if (ctx) {
      ctxs.current.set(name, ctx);
    } else {
      ctxs.current.delete(name);
    }
  }, []);

  useEffect(() => {
    if (!previewer.ok || window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
      return;
    }
    let raf = 0;
    let busy = false;
    const t0 = performance.now();
    const tick = (): void => {
      raf = requestAnimationFrame(tick);
      if (busy) {
        return;
      }
      const names = [...new Set([current, hover].filter((n): n is string => !!n))];
      const phase = ((performance.now() - t0) % 2200) / 2200;
      const p = phase < 0.12 ? 0 : phase > 0.88 ? 1 : (phase - 0.12) / 0.76;
      busy = true;
      void Promise.all(
        names.map((n) => {
          const ctx = ctxs.current.get(n);
          return ctx ? previewer.draw(n, ease(p), ctx, true) : Promise.resolve();
        }),
      ).finally(() => {
        busy = false;
      });
    };
    raf = requestAnimationFrame(tick);
    return () => {
      cancelAnimationFrame(raf);
      // put the tiles back to their resting frame
      for (const n of [current, hover]) {
        const ctx = n ? ctxs.current.get(n) : undefined;
        if (n && ctx) {
          void previewer.draw(n, REST, ctx);
        }
      }
    };
  }, [previewer, current, hover]);

  const tiles = (items: TransitionInfo[]): React.JSX.Element => (
    <div className="grid grid-cols-3 gap-2" role="group">
      {items.map((t) => (
        <Tile key={t.name} info={t} selected={t.name === current} state={prefState(prefs, t.name, t.family)} onPref={(kind) => setPrefs(togglePref(prefs, t.name, kind))} register={register} onHover={setHover} onPick={() => onPick(t.name)} previewer={previewer} />
      ))}
    </div>
  );

  return (
    <div className="space-y-3" role="group" aria-label={t('inspector.picker.transitions')}>
      <div className="relative">
        <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted-foreground" aria-hidden />
        <input
          type="search"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          placeholder={t('inspector.picker.search')}
          aria-label={t('inspector.picker.search')}
          className="h-10 w-full rounded-lg border border-border bg-raised pl-9 pr-9 text-sm outline-none [&::-webkit-search-cancel-button]:hidden [&::-webkit-search-decoration]:hidden placeholder:text-muted-foreground focus-visible:ring-2 focus-visible:ring-accent"
        />
        {query ? (
          <button type="button" aria-label={t('inspector.picker.clearSearch')} onClick={() => setQuery('')} className="absolute right-2 top-1/2 grid size-6 -translate-y-1/2 place-items-center rounded-md text-muted-foreground hover:text-foreground">
            <X className="size-4" />
          </button>
        ) : null}
      </div>
      <button
        type="button"
        aria-pressed={onlyFavourites}
        onClick={() => setOnlyFavourites((v) => !v)}
        className={cn('inline-flex h-9 items-center gap-1.5 rounded-full border px-3 text-sm outline-offset-2', onlyFavourites ? 'border-[var(--accent)] bg-raised text-foreground' : 'border-border text-muted-foreground hover:text-foreground')}
      >
        <Heart className={cn('size-4', onlyFavourites && 'fill-[var(--accent)] text-[var(--accent)]')} aria-hidden /> {t('inspector.picker.favourites')}
      </button>
      {list.length === 0 ? (
        <div className="grid grid-cols-3 gap-2" aria-busy="true">
          {Array.from({ length: RECOMMENDED }, (_, i) => (
            <Skeleton key={i} className="aspect-video" />
          ))}
        </div>
      ) : matches ? (
        matches.length > 0 ? (
          tiles(matches)
        ) : (
          <p className="py-6 text-center text-sm text-muted-foreground">{onlyFavourites ? t('inspector.picker.noFavouriteMatch') : t('inspector.picker.noMatch')}</p>
        )
      ) : (
        groups.map((g) => {
          const open = openFamilies.has(g.title);
          return (
            <section key={g.title} className="space-y-2">
              <div className="group flex items-center gap-1">
                <button type="button" onClick={() => toggle(g.title)} aria-expanded={open} className="flex h-9 min-w-0 flex-1 items-center justify-between rounded-lg px-1 text-left text-sm font-medium hover:bg-raised">
                  <span>
                    {familyName(g.title)} <span className="font-normal text-muted-foreground">· {g.items.length}</span>
                  </span>
                  <ChevronDown className={cn('size-4 text-muted-foreground transition-transform', open && 'rotate-180')} aria-hidden />
                </button>
                {g.title !== RECOMMENDED_ID ? <PrefButtons state={prefState(prefs, g.title)} label={t('inspector.picker.family', { name: familyName(g.title) })} onFavourite={() => setPrefs(togglePref(prefs, g.title, 'favourite'))} onBan={() => setPrefs(togglePref(prefs, g.title, 'banned'))} /> : null}
              </div>
              {open ? tiles(g.items) : null}
            </section>
          );
        })
      )}
      <Button
        variant="secondary"
        className="w-full"
        data-testid="import-transition"
        onClick={() => {
          void importShader()
            .then((shader) => {
              if (shader) {
                resetTransitions();
                setReload((n) => n + 1);
                setOpenFamilies((prev) => new Set([...prev, MINE_FAMILY]));
                toast.success(shader.kind === 'transition' ? t('inspector.picker.transitionImported') : t('inspector.picker.effectImported'), { description: shader.kind === 'transition' ? t('inspector.picker.transitionInMine', { name: shader.label }) : t('inspector.picker.effectInMine', { name: shader.label }) });
              }
            })
            .catch((e: unknown) => toast.error(t('inspector.fx.importFailed'), { description: e instanceof Error ? e.message : String(e) }));
        }}
      >
        <FileUp /> {t('inspector.picker.import')}
      </Button>
    </div>
  );
}

export function RandomButton({ onClick, label }: { onClick: () => void; label?: string }): React.JSX.Element {
  const { t } = useT();
  return (
    <Button variant="secondary" onClick={onClick}>
      <Dices /> {label ?? t('inspector.picker.random')}
    </Button>
  );
}
