import type { Look } from 'muninn-renderer';
import * as React from 'react';
import { useLayoutEffect, useRef, useState } from 'react';
import { Skeleton } from '@/components/ui/skeleton';
import { TILE_H, TILE_W, type LookPreviewer } from '@/lib/lookPreview';
import { cn } from '@/lib/utils';

/** A filter or an effect as a small picture of the photo with it: grey and breathing until it is drawn. */
export function LookTile({ label, look, previewer, selected, onPick, testId }: { label: string; look: Look | null; previewer: LookPreviewer; selected: boolean; onPick: () => void; testId?: string }): React.JSX.Element {
  const canvas = useRef<HTMLCanvasElement>(null);
  const [drawn, setDrawn] = useState(false);
  // by content: the panel makes a new object on every render, and the tiles were all drawn again each time
  const key = JSON.stringify(look);
  useLayoutEffect(() => {
    const ctx = canvas.current?.getContext('2d');
    if (!ctx) {
      return;
    }
    const wanted = JSON.parse(key) as Look | null;
    if (previewer.paintKept(wanted, ctx)) {
      setDrawn(true);
      return;
    }
    let alive = true;
    setDrawn(false);
    // a tile that cannot be drawn stops breathing too: its name is what is left
    void previewer.draw(wanted, ctx).then(() => alive && setDrawn(true));
    return () => {
      alive = false;
    };
  }, [previewer, key]);
  return (
    <button
      type="button"
      onClick={onPick}
      aria-pressed={selected}
      aria-label={label}
      aria-busy={!drawn}
      data-testid={testId}
      className={cn('group relative block overflow-hidden rounded-lg bg-raised outline-offset-2 transition-shadow', selected ? 'shadow-[0_0_0_2px_var(--accent)]' : 'hover:shadow-[0_0_0_1.5px_var(--muted-foreground)]')}
    >
      <canvas ref={canvas} width={TILE_W} height={TILE_H} className={cn('block aspect-video w-full', !drawn && 'invisible')} />
      {drawn ? null : <Skeleton className="absolute inset-0" />}
      <span className="absolute inset-x-0 bottom-0 truncate bg-gradient-to-t from-black/80 via-black/45 to-transparent px-1.5 pb-1 pt-4 text-left text-[11px] leading-tight text-white">{label}</span>
    </button>
  );
}
