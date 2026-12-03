import { ChevronDown, Dices, FileUp, Search, X } from 'lucide-react';
import { registerTransitionMasks } from 'muninn-renderer';
import { toast } from 'sonner';
import * as React from 'react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { TRANSITION_FAMILIES, transitionFamily, transitionLabel } from '@/lib/edit';
import { rpc } from '@/lib/rpc';
import { importShader, loadUserShaders } from '@/lib/shaders';
import type { Style, TransitionInfo } from '@/lib/types';
import { TransitionPreviewer } from '@/lib/transitionPreview';
import { cn } from '@/lib/utils';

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

/** A random transition that suits the style, different from the current one. */
export function randomTransition(list: TransitionInfo[], style: Style, current: string): string | null {
  const pool = list.filter((t) => !t.banned && t.weights[style] > 0 && t.name !== current);
  if (pool.length === 0) {
    return null;
  }
  const total = pool.reduce((s, t) => s + t.weights[style], 0);
  let r = Math.random() * total;
  for (const t of pool) {
    r -= t.weights[style];
    if (r <= 0) {
      return t.name;
    }
  }
  return pool[0]?.name ?? null;
}

const RECOMMENDED = 15;

function ease(p: number): number {
  return 0.5 - 0.5 * Math.cos(Math.PI * p);
}

function Tile({ info, selected, register, onHover, onPick, previewer, visible }: { info: TransitionInfo; selected: boolean; register: (name: string, ctx: CanvasRenderingContext2D | null) => void; onHover: (name: string | null) => void; onPick: () => void; previewer: TransitionPreviewer; visible: boolean }): React.JSX.Element {
  const canvas = useRef<HTMLCanvasElement>(null);
  const done = useRef(false);
  useEffect(() => {
    const ctx = canvas.current?.getContext('2d') ?? null;
    register(info.name, ctx);
    if (ctx && visible && !done.current) {
      done.current = true;
      void previewer.draw(info.name, 0.5, ctx);
    }
    return () => register(info.name, null);
  }, [info.name, previewer, register, visible]);
  return (
    <button
      type="button"
      onClick={onPick}
      onPointerEnter={() => onHover(info.name)}
      onPointerLeave={() => onHover(null)}
      onFocus={() => onHover(info.name)}
      onBlur={() => onHover(null)}
      aria-pressed={selected}
      aria-label={transitionLabel(info.name)}
      className={cn('group relative block overflow-hidden rounded-lg bg-raised outline-offset-2 transition-shadow', selected ? 'shadow-[0_0_0_2px_var(--accent)]' : 'hover:shadow-[0_0_0_1.5px_var(--muted-foreground)]')}
    >
      <canvas ref={canvas} width={192} height={108} className="block aspect-video w-full" />
      <span className="absolute inset-x-0 bottom-0 line-clamp-2 bg-gradient-to-t from-black/80 via-black/50 to-transparent px-1.5 pb-1 pt-5 text-left text-[11px] leading-tight text-white">{transitionLabel(info.name)}</span>
    </button>
  );
}

/** Grid of live previews: every tile is the real transition between the two neighbouring scenes. */
export function TransitionPicker({ current, style, fromThumb, toThumb, onPick }: { current: string; style: Style; fromThumb: string; toThumb: string; onPick: (name: string) => void }): React.JSX.Element {
  const [reload, setReload] = useState(0);
  const list = useTransitions(reload);
  const [all, setAll] = useState(false);
  const [hover, setHover] = useState<string | null>(null);
  const ctxs = useRef(new Map<string, CanvasRenderingContext2D>());
  const previewer = useMemo(() => new TransitionPreviewer(fromThumb, toThumb), [fromThumb, toThumb]);
  useEffect(() => () => previewer.dispose(), [previewer]);

  const [query, setQuery] = useState('');
  const [openFamilies, setOpenFamilies] = useState<Set<string>>(() => new Set(['Recomendadas']));
  const groups = useMemo(() => {
    const usable = list.filter((t) => !t.banned);
    const byLabel = (a: TransitionInfo, b: TransitionInfo): number => transitionLabel(a.name).localeCompare(transitionLabel(b.name), 'es');
    const recommended = usable.filter((t) => t.weights[style] > 0).sort((a, b) => b.weights[style] - a.weights[style] || byLabel(a, b)).slice(0, RECOMMENDED);
    const families = TRANSITION_FAMILIES.map((family) => ({ title: family as string, items: usable.filter((t) => transitionFamily(t.name) === family).sort(byLabel) })).filter((g) => g.items.length > 0);
    return [{ title: 'Recomendadas', items: recommended }, ...families];
  }, [list, style]);
  const needle = query.trim().toLocaleLowerCase('es').normalize('NFD').replace(/[\u0300-\u036f]/g, '');
  const matches = useMemo(() => {
    if (!needle) {
      return null;
    }
    const fold = (x: string): string => x.toLocaleLowerCase('es').normalize('NFD').replace(/[\u0300-\u036f]/g, '');
    return list.filter((t) => !t.banned && (fold(transitionLabel(t.name)).includes(needle) || fold(transitionFamily(t.name)).includes(needle)));
  }, [list, needle]);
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
          return ctx ? previewer.draw(n, ease(p), ctx) : Promise.resolve();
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
          void previewer.draw(n, 0.5, ctx);
        }
      }
    };
  }, [previewer, current, hover]);

  const tiles = (items: TransitionInfo[]): React.JSX.Element => (
    <div className="grid grid-cols-3 gap-2" role="group">
      {items.map((t) => (
        <Tile key={t.name} info={t} selected={t.name === current} register={register} onHover={setHover} onPick={() => onPick(t.name)} previewer={previewer} visible />
      ))}
    </div>
  );

  return (
    <div className="space-y-3" role="group" aria-label="Transiciones">
      <div className="relative">
        <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted-foreground" aria-hidden />
        <input
          type="search"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          placeholder="Buscar transición"
          aria-label="Buscar transición"
          className="h-10 w-full rounded-lg border border-border bg-raised pl-9 pr-9 text-sm outline-none [&::-webkit-search-cancel-button]:hidden [&::-webkit-search-decoration]:hidden placeholder:text-muted-foreground focus-visible:ring-2 focus-visible:ring-accent"
        />
        {query ? (
          <button type="button" aria-label="Borrar búsqueda" onClick={() => setQuery('')} className="absolute right-2 top-1/2 grid size-6 -translate-y-1/2 place-items-center rounded-md text-muted-foreground hover:text-foreground">
            <X className="size-4" />
          </button>
        ) : null}
      </div>
      {matches ? (
        matches.length > 0 ? (
          tiles(matches)
        ) : (
          <p className="py-6 text-center text-sm text-muted-foreground">No hay ninguna con ese nombre.</p>
        )
      ) : (
        groups.map((g) => {
          const open = openFamilies.has(g.title);
          return (
            <section key={g.title} className="space-y-2">
              <button type="button" onClick={() => toggle(g.title)} aria-expanded={open} className="flex h-9 w-full items-center justify-between rounded-lg px-1 text-left text-sm font-medium hover:bg-raised">
                <span>
                  {g.title} <span className="font-normal text-muted-foreground">· {g.items.length}</span>
                </span>
                <ChevronDown className={cn('size-4 text-muted-foreground transition-transform', open && 'rotate-180')} aria-hidden />
              </button>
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
                setOpenFamilies((prev) => new Set([...prev, 'Mis efectos']));
                toast.success(shader.kind === 'transition' ? 'Transición importada' : 'Efecto importado', { description: shader.kind === 'transition' ? `«${shader.label}» está en «Mis efectos».` : `«${shader.label}» está en Aspecto, Efectos de imagen, «Mis efectos».` });
              }
            })
            .catch((e: unknown) => toast.error('No se ha podido importar', { description: e instanceof Error ? e.message : String(e) }));
        }}
      >
        <FileUp /> Importar transición…
      </Button>
    </div>
  );
}

export function RandomButton({ onClick, label = 'Aleatoria' }: { onClick: () => void; label?: string }): React.JSX.Element {
  return (
    <Button variant="secondary" onClick={onClick}>
      <Dices /> {label}
    </Button>
  );
}
