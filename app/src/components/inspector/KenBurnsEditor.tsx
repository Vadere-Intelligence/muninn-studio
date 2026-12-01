import * as React from 'react';
import { useRef, useState } from 'react';
import { fileUrl } from '@/lib/rpc';
import type { Clip, KenBurns, Rect } from '@/lib/types';
import { cn } from '@/lib/utils';

const MIN = 0.25;

type Which = 'from' | 'to';
type Handle = 'move' | 'nw' | 'ne' | 'sw' | 'se';

function clamp(v: number, lo: number, hi: number): number {
  return Math.min(hi, Math.max(lo, v));
}

/** Moves or resizes a window of the output frame (the zoom is the same on both axes, so the window keeps the film's shape). */
function drag(start: Rect, handle: Handle, dx: number, dy: number): Rect {
  if (handle === 'move') {
    return { ...start, x: clamp(start.x + dx, 0, 1 - start.w), y: clamp(start.y + dy, 0, 1 - start.h) };
  }
  // Corner resize: the opposite corner stays where it is.
  const ax = handle.includes('w') ? start.x + start.w : start.x;
  const ay = handle.includes('n') ? start.y + start.h : start.y;
  const grow = handle === 'se' || handle === 'nw' ? (dx + dy) / 2 : (dx - dy) / 2;
  const sign = handle === 'se' || handle === 'ne' ? 1 : -1;
  const maxW = Math.min(handle.includes('w') ? ax : 1 - ax, handle.includes('n') ? ay : 1 - ay);
  const w = clamp(start.w + sign * grow, MIN, Math.max(MIN, maxW));
  return { x: handle.includes('w') ? ax - w : ax, y: handle.includes('n') ? ay - w : ay, w, h: w };
}

/** Thumbnail in the film's frame with two draggable windows: where the camera starts and where it ends. */
export function KenBurnsEditor({ clip, thumbnail, value, onChange }: { clip: Clip; thumbnail: string | null; value: KenBurns; onChange: (kb: KenBurns) => void }): React.JSX.Element {
  const box = useRef<HTMLDivElement>(null);
  const [which, setWhich] = useState<Which>('from');
  const [draft, setDraft] = useState<KenBurns | null>(null);
  const kb = draft ?? value;
  const active = kb[which];
  const other = kb[which === 'from' ? 'to' : 'from'];
  const act = useRef<{ handle: Handle; x: number; y: number; start: Rect } | null>(null);

  const begin = (handle: Handle) => (e: React.PointerEvent): void => {
    e.stopPropagation();
    e.currentTarget.setPointerCapture(e.pointerId);
    act.current = { handle, x: e.clientX, y: e.clientY, start: kb[which] };
  };
  const move = (e: React.PointerEvent): void => {
    const a = act.current;
    const r = box.current?.getBoundingClientRect();
    if (!a || !r) {
      return;
    }
    const rect = drag(a.start, a.handle, (e.clientX - a.x) / r.width, (e.clientY - a.y) / r.height);
    setDraft({ ...value, [which]: rect });
  };
  const end = (): void => {
    if (act.current && draft) {
      onChange(draft);
    }
    act.current = null;
    setDraft(null);
  };

  const pct = (r: Rect): React.CSSProperties => ({ left: `${r.x * 100}%`, top: `${r.y * 100}%`, width: `${r.w * 100}%`, height: `${r.h * 100}%` });
  const corner = 'absolute size-3.5 rounded-sm border-2 border-accent bg-background';

  return (
    <div className="space-y-2.5">
      <div className="flex h-10 items-center gap-1 rounded-lg bg-raised p-1" role="group" aria-label="Qué parte del movimiento editas">
        {(['from', 'to'] as const).map((w) => (
          <button
            key={w}
            type="button"
            onClick={() => setWhich(w)}
            aria-pressed={which === w}
            className={cn('h-8 flex-1 rounded-md text-sm font-medium transition-colors', which === w ? 'bg-surface text-foreground shadow-sm' : 'text-muted-foreground hover:text-foreground')}
          >
            {w === 'from' ? 'Empieza aquí' : 'Acaba aquí'}
          </button>
        ))}
      </div>
      <div ref={box} className="relative aspect-video w-full touch-none select-none overflow-hidden rounded-xl bg-black ring-1 ring-border" onPointerMove={move} onPointerUp={end} onPointerCancel={end}>
        {thumbnail ? (
          <>
            {clip.fit === 'contain-blur' ? <img src={fileUrl(thumbnail)} alt="" className="absolute inset-0 size-full scale-125 object-cover opacity-60 blur-xl" draggable={false} /> : null}
            <img src={fileUrl(thumbnail)} alt="" className={cn('absolute inset-0 size-full', clip.fit === 'cover' ? 'object-cover' : 'object-contain')} draggable={false} />
          </>
        ) : null}
        <div className="pointer-events-none absolute inset-0 bg-black/55" style={{ clipPath: `polygon(0 0, 100% 0, 100% 100%, 0 100%, 0 0, ${active.x * 100}% ${active.y * 100}%, ${active.x * 100}% ${(active.y + active.h) * 100}%, ${(active.x + active.w) * 100}% ${(active.y + active.h) * 100}%, ${(active.x + active.w) * 100}% ${active.y * 100}%, ${active.x * 100}% ${active.y * 100}%)` }} />
        <div className="pointer-events-none absolute rounded-sm border border-dashed border-white/60" style={pct(other)} />
        <div className="absolute cursor-move rounded-sm border-2 border-accent" style={pct(active)} onPointerDown={begin('move')} role="presentation">
          <span className={cn(corner, '-left-2 -top-2 cursor-nwse-resize')} onPointerDown={begin('nw')} />
          <span className={cn(corner, '-right-2 -top-2 cursor-nesw-resize')} onPointerDown={begin('ne')} />
          <span className={cn(corner, '-bottom-2 -left-2 cursor-nesw-resize')} onPointerDown={begin('sw')} />
          <span className={cn(corner, '-bottom-2 -right-2 cursor-nwse-resize')} onPointerDown={begin('se')} />
        </div>
      </div>
      <p className="text-xs text-muted-foreground">Arrastra el recuadro para moverlo y las esquinas para acercar o alejar. La cámara va del primero al segundo.</p>
    </div>
  );
}
