import { Film } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef } from 'react';
import { fileUrl } from '@/lib/rpc';
import { cn } from '@/lib/utils';

export interface StripItem {
  id: string;
  kind: 'photo' | 'video' | 'intro';
  start: number;
  seconds: number;
  thumbnail: string | null;
}

/** Clips as thumbnails: the current one is lit and follows the playhead; a click jumps there. */
export function Filmstrip({ items, currentId, onSelect }: { items: StripItem[]; currentId: string | null; onSelect: (item: StripItem) => void }): React.JSX.Element {
  const refs = useRef(new Map<string, HTMLButtonElement>());
  useEffect(() => {
    if (!currentId) {
      return;
    }
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    refs.current.get(currentId)?.scrollIntoView({ inline: 'center', block: 'nearest', behavior: reduced ? 'auto' : 'smooth' });
  }, [currentId]);

  return (
    <ul className="flex h-full items-center gap-2 overflow-x-auto px-1 pb-3 pt-2" aria-label="Escenas de la película">
      {items.map((item, i) => {
        const current = item.id === currentId;
        return (
          <li key={item.id} className="shrink-0">
            <button
              type="button"
              ref={(el) => {
                if (el) {
                  refs.current.set(item.id, el);
                }
              }}
              onClick={() => onSelect(item)}
              aria-current={current ? 'true' : undefined}
              aria-label={`${item.kind === 'intro' ? 'Portada' : `Escena ${i}`}, ${item.seconds.toFixed(1).replace('.', ',')} segundos`}
              className={cn(
                'group relative block h-[68px] w-[104px] overflow-hidden rounded-lg bg-raised outline-offset-2 transition-[transform,box-shadow] duration-150 hover:-translate-y-0.5',
                current ? 'shadow-[0_0_0_2px_var(--accent),0_8px_20px_-8px_var(--accent)]' : 'opacity-70 hover:opacity-100',
              )}
            >
              {item.thumbnail ? <img src={fileUrl(item.thumbnail)} alt="" loading="lazy" className="size-full object-cover" draggable={false} /> : null}
              {item.kind === 'intro' ? <span className="absolute inset-0 grid place-items-center bg-black/55 text-xs font-medium text-white">Portada</span> : null}
              {item.kind === 'video' ? (
                <span className="absolute left-1.5 top-1.5 grid size-5 place-items-center rounded bg-black/60 text-white">
                  <Film className="size-3" />
                </span>
              ) : null}
              <span className="absolute bottom-1 right-1.5 rounded bg-black/60 px-1 text-[11px] tabular text-white">{item.seconds.toFixed(1).replace('.', ',')} s</span>
            </button>
          </li>
        );
      })}
    </ul>
  );
}
