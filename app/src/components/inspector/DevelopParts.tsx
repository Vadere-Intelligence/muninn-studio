import type { Look, PlanLut } from 'muninn-renderer';
import * as React from 'react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { Skeleton } from '@/components/ui/skeleton';
import { Slider } from '@/components/ui/slider';
import { maskPictureLook } from '@/lib/develop';
import { useLookPreviewer } from '@/lib/lookPreview';
import { cn } from '@/lib/utils';
import { useT } from '@/lib/i18n';

/** One labelled slider row (same grid as the "Ajustes finos" rows). Double click on the name goes back to `zero`. */
export function SliderRow({ label, value, min, max, step, zero = 0, dot, format, onLive, onCommit }: { label: string; value: number; min: number; max: number; step: number; zero?: number; dot?: string; format?: (v: number) => string; onLive: (v: number) => void; onCommit: (v: number) => void }): React.JSX.Element {
  const { t } = useT();
  const text = format ? format(value) : `${value > 0 && min < 0 ? '+' : ''}${Math.round(value * 100)}`;
  return (
    <div className="grid grid-cols-[6.5rem_1fr_2.5rem] items-center gap-2">
      <button type="button" className="flex min-w-0 items-center gap-2 text-left text-sm text-muted-foreground hover:text-foreground" onDoubleClick={() => onCommit(zero)} title={t('inspector.develop.resetHint')}>
        {dot ? <span className="size-2.5 shrink-0 rounded-full" style={{ background: dot }} /> : null}
        <span className="truncate">{label}</span>
      </button>
      <Slider aria-label={label} min={min} max={max} step={step} value={[value]} onValueChange={([v]) => v !== undefined && onLive(v)} onValueCommit={([v]) => v !== undefined && onCommit(v)} />
      <span className={cn('text-right text-xs tabular', value === zero ? 'text-muted-foreground' : 'text-foreground')}>{text}</span>
    </div>
  );
}

export type PicturePhase = 'down' | 'move' | 'up';

export interface PicturePoint {
  /** 0..1 of the picture, origin top-left. */
  x: number;
  y: number;
  /** Pixel of the picture as drawn now (graded), 0..1 each. */
  rgb: () => [number, number, number];
}

const PW = 312;

/**
 * The photo drawn by the real renderer (thumbnail, whole picture, the look as it is now) for tools that work on the picture itself: the
 * targeted colour picker and the local masks. Pointer events come back in picture coordinates; `children` is drawn over it (SVG handles).
 */
export function DevelopPicture({ thumb, luts, look, aspect, overlayId, onPointer, className, children, testId }: { thumb: string; luts: Record<string, PlanLut> | null | undefined; look: Look | null; aspect: number; overlayId?: string | null; onPointer?: (phase: PicturePhase, p: PicturePoint) => void; className?: string; children?: React.ReactNode; testId?: string }): React.JSX.Element {
  const canvas = useRef<HTMLCanvasElement>(null);
  const [drawn, setDrawn] = useState(false);
  const height = Math.max(40, Math.round(PW / aspect));
  const previewer = useLookPreviewer(thumb, luts, PW, height);
  // The whole picture, as the masks see it: no crop, turn, straightening or perspective.
  const shown = useMemo<Look | null>(() => maskPictureLook(look), [look]);
  useEffect(() => {
    const ctx = canvas.current?.getContext('2d', { willReadFrequently: true });
    if (ctx) {
      void previewer?.draw(shown, ctx, { maskOverlay: overlayId ?? null }).then((done) => done && setDrawn(true));
    }
  }, [previewer, shown, overlayId]);

  const point = (e: React.PointerEvent<HTMLDivElement>): PicturePoint => {
    const r = e.currentTarget.getBoundingClientRect();
    const x = Math.min(1, Math.max(0, (e.clientX - r.left) / r.width));
    const y = Math.min(1, Math.max(0, (e.clientY - r.top) / r.height));
    return {
      x,
      y,
      rgb: () => {
        const ctx = canvas.current?.getContext('2d');
        const px = ctx?.getImageData(Math.min(PW - 1, Math.floor(x * PW)), Math.min(height - 1, Math.floor(y * height)), 1, 1).data;
        return px ? [px[0]! / 255, px[1]! / 255, px[2]! / 255] : [0.5, 0.5, 0.5];
      },
    };
  };
  const down = useRef(false);
  return (
    <div
      className={cn('relative w-full touch-none select-none overflow-hidden rounded-xl bg-black ring-1 ring-border', className)}
      style={{ aspectRatio: String(aspect) }}
      data-testid={testId}
      onPointerDown={(e) => {
        if (!onPointer) {
          return;
        }
        e.currentTarget.setPointerCapture(e.pointerId);
        down.current = true;
        onPointer('down', point(e));
      }}
      onPointerMove={(e) => {
        if (down.current) {
          onPointer?.('move', point(e));
        }
      }}
      onPointerUp={(e) => {
        if (down.current) {
          down.current = false;
          onPointer?.('up', point(e));
        }
      }}
      onPointerCancel={(e) => {
        if (down.current) {
          down.current = false;
          onPointer?.('up', point(e));
        }
      }}
    >
      <canvas ref={canvas} width={PW} height={height} className="absolute inset-0 size-full" />
      {drawn ? null : <Skeleton className="absolute inset-0 rounded-none" />}
      {children}
    </div>
  );
}
