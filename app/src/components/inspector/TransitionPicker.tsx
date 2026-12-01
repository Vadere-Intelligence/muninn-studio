import { Dices } from 'lucide-react';
import * as React from 'react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { humanize } from '@/lib/edit';
import { rpc } from '@/lib/rpc';
import type { Style, TransitionInfo } from '@/lib/types';
import { TransitionPreviewer } from '@/lib/transitionPreview';
import { cn } from '@/lib/utils';

let listPromise: Promise<TransitionInfo[]> | null = null;

/** The transition catalogue of the server (loaded once). */
export function loadTransitions(): Promise<TransitionInfo[]> {
  if (!listPromise) {
    listPromise = rpc<{ transitions: TransitionInfo[] }>('transition.list', {}).promise.then((r) => r.transitions);
    listPromise.catch(() => {
      listPromise = null;
    });
  }
  return listPromise;
}

export function useTransitions(): TransitionInfo[] {
  const [list, setList] = useState<TransitionInfo[]>([]);
  useEffect(() => {
    let alive = true;
    void loadTransitions().then((l) => alive && setList(l));
    return () => {
      alive = false;
    };
  }, []);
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
      aria-label={humanize(info.name)}
      className={cn('group relative block overflow-hidden rounded-lg bg-raised outline-offset-2 transition-shadow', selected ? 'shadow-[0_0_0_2px_var(--accent)]' : 'hover:shadow-[0_0_0_1.5px_var(--muted-foreground)]')}
    >
      <canvas ref={canvas} width={192} height={108} className="block aspect-video w-full" />
      <span className="absolute inset-x-0 bottom-0 truncate bg-gradient-to-t from-black/75 to-transparent px-1.5 pb-1 pt-4 text-left text-[11px] leading-none text-white">{humanize(info.name)}</span>
    </button>
  );
}

/** Grid of live previews: every tile is the real transition between the two neighbouring scenes. */
export function TransitionPicker({ current, style, fromThumb, toThumb, onPick }: { current: string; style: Style; fromThumb: string; toThumb: string; onPick: (name: string) => void }): React.JSX.Element {
  const list = useTransitions();
  const [all, setAll] = useState(false);
  const [hover, setHover] = useState<string | null>(null);
  const ctxs = useRef(new Map<string, CanvasRenderingContext2D>());
  const previewer = useMemo(() => new TransitionPreviewer(fromThumb, toThumb), [fromThumb, toThumb]);
  useEffect(() => () => previewer.dispose(), [previewer]);

  const sorted = useMemo(() => {
    const usable = list.filter((t) => !t.banned);
    const good = usable.filter((t) => t.weights[style] > 0).sort((a, b) => b.weights[style] - a.weights[style] || a.name.localeCompare(b.name));
    const rest = usable.filter((t) => t.weights[style] <= 0).sort((a, b) => a.name.localeCompare(b.name));
    return { recommended: good.slice(0, RECOMMENDED), more: [...good.slice(RECOMMENDED), ...rest] };
  }, [list, style]);
  const shown = all ? [...sorted.recommended, ...sorted.more] : sorted.recommended;
  const withCurrent = shown.some((t) => t.name === current) ? shown : [...list.filter((t) => t.name === current), ...shown];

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

  return (
    <div className="space-y-3">
      <div className="grid grid-cols-3 gap-2" role="group" aria-label="Transiciones">
        {withCurrent.map((t) => (
          <Tile key={t.name} info={t} selected={t.name === current} register={register} onHover={setHover} onPick={() => onPick(t.name)} previewer={previewer} visible />
        ))}
      </div>
      {list.length > RECOMMENDED ? (
        <Button variant="ghost" className="w-full" onClick={() => setAll((a) => !a)}>
          {all ? 'Ver solo las recomendadas' : `Ver las ${sorted.recommended.length + sorted.more.length} transiciones`}
        </Button>
      ) : null}
    </div>
  );
}

export function RandomButton({ onClick }: { onClick: () => void }): React.JSX.Element {
  return (
    <Button variant="secondary" onClick={onClick}>
      <Dices /> Aleatoria
    </Button>
  );
}
