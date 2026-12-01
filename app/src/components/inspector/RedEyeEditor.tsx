import { Minus, Plus, Redo2, Scan, Undo2 } from 'lucide-react';
import type { RedEyeSpot } from 'muninn-renderer';
import * as React from 'react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Slider } from '@/components/ui/slider';
import { Tip } from '@/components/ui/tooltip';
import { thumbnail } from '@/lib/media';
import { fileUrl } from '@/lib/rpc';

export interface EyeCandidate {
  x: number;
  y: number;
  r: number;
  red: boolean;
}

export const DEFAULT_SPOT_RADIUS = 0.012;
export const MAX_SPOTS = 16;

/** The mark a click at (x, y) makes: it snaps to a detected eye when one is close, otherwise it is free with `radius`. */
export function markAt(x: number, y: number, aspect: number, radius: number, eyes: EyeCandidate[]): RedEyeSpot {
  let best: EyeCandidate | null = null;
  let bestDistance = Infinity;
  for (const e of eyes) {
    const d = Math.hypot((e.x - x) * aspect, e.y - y);
    if (d < bestDistance) {
      best = e;
      bestDistance = d;
    }
  }
  if (best && bestDistance <= Math.max(best.r * 2.5, 0.02)) {
    return { x: best.x, y: best.y, r: best.r };
  }
  return { x, y, r: radius };
}

/** Index of the mark under a click, or -1. */
export function markIndexAt(spots: RedEyeSpot[], x: number, y: number, aspect: number): number {
  return spots.findIndex((s) => Math.hypot((s.x - x) * aspect, s.y - y) <= Math.max(s.r, 0.008));
}

const MIN_ZOOM = 1;
const MAX_ZOOM = 12;
const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));

export function RedEyeEditor({ open, onOpenChange, source, spots, eyes, onDone }: { open: boolean; onOpenChange: (open: boolean) => void; source: string; spots: RedEyeSpot[]; eyes: EyeCandidate[]; onDone: (spots: RedEyeSpot[]) => void }): React.JSX.Element {
  const [url, setUrl] = useState<string | null>(null);
  const [aspect, setAspect] = useState(1.5);
  const [past, setPast] = useState<RedEyeSpot[][]>([]);
  const [future, setFuture] = useState<RedEyeSpot[][]>([]);
  const [marks, setMarks] = useState<RedEyeSpot[]>(spots);
  const [radius, setRadius] = useState(DEFAULT_SPOT_RADIUS);
  const [zoom, setZoom] = useState(1);
  const [pan, setPan] = useState({ x: 0, y: 0 });
  const [box, setBox] = useState({ w: 0, h: 0 });
  const stage = useRef<HTMLDivElement>(null);
  const picture = useRef<HTMLDivElement>(null);
  const drag = useRef<{ x: number; y: number; px: number; py: number; moved: boolean } | null>(null);

  useEffect(() => {
    if (open) {
      setMarks(spots);
      setPast([]);
      setFuture([]);
      setZoom(1);
      setPan({ x: 0, y: 0 });
    }
    // The editor starts from the committed marks every time it opens.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open]);
  useEffect(() => {
    if (!open) {
      return;
    }
    let alive = true;
    void thumbnail(source, 2400).then((p) => alive && setUrl(fileUrl(p)));
    return () => {
      alive = false;
    };
  }, [open, source]);

  useEffect(() => {
    const el = stage.current;
    if (!el || !open) {
      return;
    }
    const measure = (): void => setBox({ w: el.clientWidth, h: el.clientHeight });
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(el);
    return () => observer.disconnect();
  }, [open, url]);
  const fitW = Math.min(box.w, box.h * aspect);
  const fitH = fitW / aspect;

  const change = useCallback(
    (next: RedEyeSpot[]) => {
      setPast((p) => [...p, marks]);
      setFuture([]);
      setMarks(next);
    },
    [marks],
  );
  const undo = (): void => {
    const last = past[past.length - 1];
    if (last) {
      setFuture((f) => [marks, ...f]);
      setPast((p) => p.slice(0, -1));
      setMarks(last);
    }
  };
  const redo = (): void => {
    const next = future[0];
    if (next) {
      setPast((p) => [...p, marks]);
      setFuture((f) => f.slice(1));
      setMarks(next);
    }
  };

  const limit = useCallback(
    (z: number, p: { x: number; y: number }): { x: number; y: number } => {
      const box = stage.current?.getBoundingClientRect();
      if (!box) {
        return p;
      }
      const slackX = (box.width * (z - 1)) / 2;
      const slackY = (box.height * (z - 1)) / 2;
      return { x: clamp(p.x, -slackX, slackX), y: clamp(p.y, -slackY, slackY) };
    },
    [],
  );
  const zoomTo = (z: number, at?: { x: number; y: number }): void => {
    const next = clamp(z, MIN_ZOOM, MAX_ZOOM);
    const box = stage.current?.getBoundingClientRect();
    let target = pan;
    if (box && at) {
      // Keep the point under the cursor where it is.
      const cx = at.x - (box.left + box.width / 2);
      const cy = at.y - (box.top + box.height / 2);
      const k = next / zoom;
      target = { x: cx - (cx - pan.x) * k, y: cy - (cy - pan.y) * k };
    }
    setZoom(next);
    setPan(next === 1 ? { x: 0, y: 0 } : limit(next, target));
  };

  useEffect(() => {
    const el = stage.current;
    if (!el || !open) {
      return;
    }
    const wheel = (e: WheelEvent): void => {
      e.preventDefault();
      zoomTo(zoom * Math.exp(-e.deltaY * 0.0018), { x: e.clientX, y: e.clientY });
    };
    el.addEventListener('wheel', wheel, { passive: false });
    return () => el.removeEventListener('wheel', wheel);
  });

  const onDown = (e: React.PointerEvent): void => {
    e.currentTarget.setPointerCapture(e.pointerId);
    drag.current = { x: e.clientX, y: e.clientY, px: pan.x, py: pan.y, moved: false };
  };
  const onMove = (e: React.PointerEvent): void => {
    const d = drag.current;
    if (!d) {
      return;
    }
    if (Math.hypot(e.clientX - d.x, e.clientY - d.y) > 4) {
      d.moved = true;
    }
    if (d.moved && zoom > 1) {
      setPan(limit(zoom, { x: d.px + e.clientX - d.x, y: d.py + e.clientY - d.y }));
    }
  };
  const onUp = (e: React.PointerEvent): void => {
    const d = drag.current;
    drag.current = null;
    const box = picture.current?.getBoundingClientRect();
    if (!d || d.moved || !box) {
      return;
    }
    const x = (e.clientX - box.left) / box.width;
    const y = (e.clientY - box.top) / box.height;
    if (x < 0 || y < 0 || x > 1 || y > 1) {
      return;
    }
    const hit = markIndexAt(marks, x, y, aspect);
    if (hit >= 0) {
      change(marks.filter((_, i) => i !== hit));
    } else if (marks.length < MAX_SPOTS) {
      change([...marks, markAt(x, y, aspect, radius, eyes)]);
    }
  };

  const suggested = useMemo(() => eyes.filter((e) => e.red).map((e) => ({ x: e.x, y: e.y, r: e.r })), [eyes]);
  const sizeText = `${Math.round(radius * 1000) / 10}`.replace('.', ',');

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent title="Marcar ojos rojos" description="Haz clic en cada pupila roja. Con la rueda te acercas; arrastra para moverte." className="w-[min(960px,calc(100vw-48px))] p-6" data-testid="redeye-editor">
        <div className="flex flex-col gap-3">
          <div
            ref={stage}
            className="relative h-[min(58vh,560px)] touch-none select-none overflow-hidden rounded-xl bg-black ring-1 ring-border"
            style={{ cursor: zoom > 1 ? 'grab' : 'crosshair' }}
            onPointerDown={onDown}
            onPointerMove={onMove}
            onPointerUp={onUp}
            onPointerCancel={() => (drag.current = null)}
            data-testid="redeye-stage"
          >
            <div className="absolute inset-0 grid place-items-center">
              <div ref={picture} className="relative" style={{ width: fitW, height: fitH, transform: `translate(${pan.x}px, ${pan.y}px) scale(${zoom})`, transformOrigin: 'center' }}>
                {url ? <img src={url} alt="La foto" draggable={false} className="size-full" onLoad={(e) => setAspect(e.currentTarget.naturalWidth / Math.max(1, e.currentTarget.naturalHeight))} /> : null}
                {eyes.map((e, i) => (
                  <span
                    key={`eye${i}`}
                    className="pointer-events-none absolute -translate-x-1/2 -translate-y-1/2 rounded-full border border-dashed border-white/60"
                    style={{ left: `${e.x * 100}%`, top: `${e.y * 100}%`, height: `${Math.max(e.r * 2, 0.016) * 100}%`, aspectRatio: '1', borderWidth: 1 / zoom + 0.3 }}
                  />
                ))}
                {marks.map((m, i) => (
                  <span
                    key={`mark${i}`}
                    data-testid="redeye-mark"
                    className="pointer-events-none absolute -translate-x-1/2 -translate-y-1/2 rounded-full bg-accent/25"
                    style={{ left: `${m.x * 100}%`, top: `${m.y * 100}%`, height: `${m.r * 2 * 100}%`, aspectRatio: '1', boxShadow: `0 0 0 ${1.6 / zoom}px var(--accent)` }}
                  />
                ))}
              </div>
            </div>
            {!url ? <p className="absolute inset-0 grid place-items-center text-sm text-muted-foreground">Cargando la foto…</p> : null}
          </div>

          <div className="flex flex-wrap items-center gap-2">
            <Tip label="Acercar">
              <Button variant="secondary" size="icon" className="size-9" aria-label="Acercar" onClick={() => zoomTo(zoom * 1.6)}>
                <Plus />
              </Button>
            </Tip>
            <Tip label="Alejar">
              <Button variant="secondary" size="icon" className="size-9" aria-label="Alejar" onClick={() => zoomTo(zoom / 1.6)}>
                <Minus />
              </Button>
            </Tip>
            <Button variant="ghost" className="h-9 px-3" onClick={() => zoomTo(1)} disabled={zoom === 1}>
              Ver entera
            </Button>
            <span className="w-12 text-xs tabular text-muted-foreground">{Math.round(zoom * 100)} %</span>
            <div className="ml-auto grid w-64 grid-cols-[3.5rem_1fr_2rem] items-center gap-2">
              <span className="text-sm text-muted-foreground">Tamaño</span>
              <Slider aria-label="Tamaño de la marca" min={0.004} max={0.05} step={0.001} value={[radius]} onValueChange={([v]) => v !== undefined && setRadius(v)} />
              <span className="text-right text-xs tabular">{sizeText}</span>
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-2">
            <Button variant="secondary" className="h-9 px-3" onClick={undo} disabled={past.length === 0} data-testid="redeye-undo">
              <Undo2 /> Deshacer
            </Button>
            <Button variant="secondary" className="h-9 px-3" onClick={redo} disabled={future.length === 0}>
              <Redo2 /> Rehacer
            </Button>
            <Button variant="ghost" className="h-9 px-3" onClick={() => change(suggested.slice(0, MAX_SPOTS))} disabled={suggested.length === 0}>
              <Scan /> Usar los detectados
            </Button>
            <Button variant="ghost" className="h-9 px-3" onClick={() => change([])} disabled={marks.length === 0}>
              Quitar todas
            </Button>
            <span className="ml-auto text-sm text-muted-foreground">{marks.length === 0 ? 'Sin marcas' : marks.length === 1 ? '1 marca' : `${marks.length} marcas`}</span>
            <Button variant="secondary" className="h-9" onClick={() => onOpenChange(false)}>
              Cancelar
            </Button>
            <Button
              className="h-9"
              onClick={() => {
                onDone(marks);
                onOpenChange(false);
              }}
              data-testid="redeye-done"
            >
              Listo
            </Button>
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}
