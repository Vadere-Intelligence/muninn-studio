import type { LocalMask, Look, MaskKind, PlanLut } from 'muninn-renderer';
import { Brush, Circle, Cloud, Eye, EyeOff, Layers, Minus, Undo2, User, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { DevelopPicture, SliderRow, type PicturePhase, type PicturePoint } from '@/components/inspector/DevelopParts';
import { Button } from '@/components/ui/button';
import { Spinner } from '@/components/ui/spinner';
import { Segmented } from '@/components/ui/segmented';
import { Skeleton } from '@/components/ui/skeleton';
import { Tip } from '@/components/ui/tooltip';
import { canAddMask, extendStroke, MASK_KINDS, MASK_SLIDERS, maskLabel, newMask, removeMask, selectionFor, setMaskAdjust, smartMask, SMART_KINDS, startStroke, undoStroke, updateMask } from '@/lib/develop';
import { friendlyError } from '@/lib/errors';
import { rpc } from '@/lib/rpc';
import { useT } from '@/lib/i18n';
import { cn } from '@/lib/utils';

const ICONS: Record<MaskKind, React.JSX.Element> = { linear: <Minus />, radial: <Circle />, brush: <Brush />, subject: <User />, sky: <Cloud />, background: <Layers /> };

interface SelectReply {
  width: number;
  height: number;
  data: string;
  coverage: number;
}
type Handle = 'p0' | 'p1' | 'centre' | 'rx' | 'ry' | 'paint' | null;
interface BrushTool {
  erase: boolean;
  size: number;
  feather: number;
  flow: number;
}

/** Handle positions of a mask in the picture (0..1), for drawing and for hit testing. `a` is the picture's width / height. */
function handlesOf(m: LocalMask, a: number): { id: Handle; x: number; y: number }[] {
  if (m.kind === 'linear') {
    return [
      { id: 'p0', x: m.x0 ?? 0.5, y: m.y0 ?? 0.3 },
      { id: 'p1', x: m.x1 ?? 0.5, y: m.y1 ?? 0.7 },
    ];
  }
  if (m.kind === 'radial') {
    const cx = m.cx ?? 0.5;
    const cy = m.cy ?? 0.5;
    const ang = ((m.angle ?? 0) * Math.PI) / 180;
    const rx = (m.rx ?? 0.3) * a;
    const ry = m.ry ?? 0.3;
    return [
      { id: 'centre', x: cx, y: cy },
      { id: 'rx', x: cx + (Math.cos(ang) * rx) / a, y: cy + Math.sin(ang) * rx },
      { id: 'ry', x: cx + (-Math.sin(ang) * ry) / a, y: cy + Math.cos(ang) * ry },
    ];
  }
  return [];
}

/** Outline of the mask for the overlay: the gradient axis or the ellipse, as percentages of the picture. */
function outline(m: LocalMask, a: number): string {
  if (m.kind === 'linear') {
    return `M${(m.x0 ?? 0.5) * 100} ${(m.y0 ?? 0.3) * 100} L${(m.x1 ?? 0.5) * 100} ${(m.y1 ?? 0.7) * 100}`;
  }
  if (m.kind !== 'radial') {
    return '';
  }
  const ang = ((m.angle ?? 0) * Math.PI) / 180;
  const rx = (m.rx ?? 0.3) * a;
  const ry = m.ry ?? 0.3;
  const pts = Array.from({ length: 65 }, (_, i) => {
    const t = (i / 64) * Math.PI * 2;
    const u = Math.cos(t) * rx;
    const v = Math.sin(t) * ry;
    const x = (m.cx ?? 0.5) + (Math.cos(ang) * u - Math.sin(ang) * v) / a;
    const y = (m.cy ?? 0.5) + Math.sin(ang) * u + Math.cos(ang) * v;
    return `${i === 0 ? 'M' : 'L'}${(x * 100).toFixed(2)} ${(y * 100).toFixed(2)}`;
  });
  return pts.join(' ');
}

/**
 * Local adjustments: up to eight masks (linear gradient, radial gradient, brush), each with its own light and colour sliders. The shapes are
 * edited on the photo itself; they are stored in picture coordinates, so they follow crops and turns and do not depend on the output size.
 */
export function MaskPanel({ masks, onLive, onCommit, thumb, luts, look, aspect, onOverlay, source }: { source?: string; masks: LocalMask[] | null | undefined; onLive: (m: LocalMask[] | null) => void; onCommit: (m: LocalMask[] | null) => void; thumb: string | null; luts: Record<string, PlanLut> | null | undefined; look: Look | null; aspect: number; onOverlay?: (id: string | null) => void }): React.JSX.Element {
  const { t } = useT();
  const list = masks ?? [];
  const [selected, setSelected] = useState<string | null>(list[0]?.id ?? null);
  const [showMask, setShowMask] = useState(false);
  const [tool, setTool] = useState<BrushTool>({ erase: false, size: 0.12, feather: 0.6, flow: 1 });
  const work = useRef<LocalMask[]>(list);
  const handle = useRef<Handle>(null);
  const current = list.find((m) => m.id === selected) ?? null;
  const index = current ? list.indexOf(current) : -1;
  const overlayId = showMask && current ? current.id : null;

  useEffect(() => {
    work.current = list;
  });
  useEffect(() => {
    if (selected && !list.some((m) => m.id === selected)) {
      setSelected(list[0]?.id ?? null);
    }
  }, [list, selected]);
  useEffect(() => {
    onOverlay?.(overlayId);
  }, [overlayId, onOverlay]);
  useEffect(() => () => onOverlay?.(null), [onOverlay]);

  const [smart, setSmart] = useState<{ subject: boolean; sky: boolean } | null>(null);
  const [busy, setBusy] = useState<MaskKind | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  useEffect(() => {
    if (!source) {
      return;
    }
    let alive = true;
    void rpc<{ subject: boolean; sky: boolean }>('masks.info', {}).promise.then((i) => alive && setSmart(i)).catch(() => alive && setSmart({ subject: false, sky: false }));
    return () => {
      alive = false;
    };
  }, [source]);
  const addSmart = async (kind: MaskKind): Promise<void> => {
    if (!source || busy) {
      return;
    }
    setBusy(kind);
    setProblem(null);
    try {
      const r = await rpc<SelectReply>('masks.select', { source, kind: selectionFor(kind) }).promise;
      if (r.coverage < 0.004) {
        setProblem(t('tools.mask.nothingFound'));
        return;
      }
      const m = smartMask(kind, list, { width: r.width, height: r.height, data: r.data });
      setSelected(m.id);
      setShowMask(true);
      onCommit([...list, m]);
    } catch (e) {
      setProblem(t('tools.mask.selectFailed', { message: friendlyError(e) }));
    } finally {
      setBusy(null);
    }
  };

  const live = (next: LocalMask[]): void => {
    work.current = next;
    onLive(next);
  };
  const add = (kind: MaskKind): void => {
    const m = newMask(kind, list);
    setSelected(m.id);
    setShowMask(kind === 'brush' ? true : showMask);
    onCommit([...list, m]);
  };

  const pointer = (phase: PicturePhase, p: PicturePoint): void => {
    if (!current) {
      return;
    }
    const id = current.id;
    const a = aspect;
    if (phase === 'down') {
      if (current.kind === 'brush') {
        handle.current = 'paint';
        live(startStroke(work.current, id, { erase: tool.erase, size: tool.size, feather: tool.feather, flow: tool.flow }, { x: p.x, y: p.y }));
        return;
      }
      const near = handlesOf(current, a).find((h) => Math.hypot((h.x - p.x) * a, h.y - p.y) < 0.07);
      if (near) {
        handle.current = near.id;
        return;
      }
      if (current.kind === 'linear') {
        // A press away from the handles draws a new gradient: the start is where you pressed, the end follows the pointer.
        handle.current = 'p1';
        live(updateMask(work.current, id, { x0: p.x, y0: p.y, x1: p.x, y1: p.y }));
      } else {
        handle.current = 'centre';
        live(updateMask(work.current, id, { cx: p.x, cy: p.y }));
      }
      return;
    }
    const h = handle.current;
    if (h === 'paint' && phase === 'move') {
      live(extendStroke(work.current, id, { x: p.x, y: p.y }));
    } else if (h === 'p0' && phase === 'move') {
      live(updateMask(work.current, id, { x0: p.x, y0: p.y }));
    } else if (h === 'p1' && phase === 'move') {
      live(updateMask(work.current, id, { x1: p.x, y1: p.y }));
    } else if (h === 'centre' && phase === 'move') {
      live(updateMask(work.current, id, { cx: p.x, cy: p.y }));
    } else if ((h === 'rx' || h === 'ry') && phase === 'move') {
      const ang = ((current.angle ?? 0) * Math.PI) / 180;
      const dx = (p.x - (current.cx ?? 0.5)) * a;
      const dy = p.y - (current.cy ?? 0.5);
      if (h === 'rx') {
        live(updateMask(work.current, id, { rx: Math.min(1.5, Math.max(0.02, (Math.cos(ang) * dx + Math.sin(ang) * dy) / a)) }));
      } else {
        live(updateMask(work.current, id, { ry: Math.min(1.5, Math.max(0.02, -Math.sin(ang) * dx + Math.cos(ang) * dy)) }));
      }
    }
    if (phase === 'up') {
      handle.current = null;
      onCommit(work.current);
    }
  };

  const commitCurrent = (patch: Partial<LocalMask>): void => {
    if (current) {
      onCommit(updateMask(list, current.id, patch));
    }
  };

  return (
    <div className="space-y-3" data-testid="mask-panel">
      <div className="grid grid-cols-3 gap-1.5" role="group" aria-label={t('tools.mask.addGroup')}>
        {MASK_KINDS.map((k) => (
          <Tip key={k.id} label={canAddMask(list) ? t('tools.mask.add', { kind: k.label.toLowerCase() }) : t('tools.mask.full')}>
            <Button variant="secondary" className="h-14 flex-col gap-1 px-1 text-xs" disabled={!canAddMask(list)} onClick={() => add(k.id)} data-testid={`mask-add-${k.id}`}>
              {ICONS[k.id]}
              <span className="max-w-full truncate">{k.label}</span>
            </Button>
          </Tip>
        ))}
      </div>

      {source && !smart ? (
        <div className="space-y-1.5" aria-hidden="true">
          <Skeleton className="h-4 w-full rounded" />
          <div className="grid grid-cols-3 gap-1.5">
            {[0, 1, 2].map((i) => (
              <Skeleton key={i} className="h-14" />
            ))}
          </div>
        </div>
      ) : null}
      {source && smart ? (
        <div className="space-y-1.5" data-testid="mask-smart">
          <p className="text-xs text-muted-foreground">{t('tools.mask.smartHint')}</p>
          <div className="grid grid-cols-3 gap-1.5" role="group" aria-label={t('tools.mask.smartGroup')}>
            {SMART_KINDS.filter((k) => (k.id === 'sky' ? smart.sky : smart.subject)).map((k) => (
              <Button key={k.id} variant="secondary" className="h-14 flex-col gap-1 px-1 text-xs" disabled={!canAddMask(list) || busy !== null} onClick={() => void addSmart(k.id)} data-testid={`mask-add-${k.id}`}>
                {busy === k.id ? <Spinner /> : ICONS[k.id]}
                <span className="max-w-full truncate">{busy === k.id ? t('tools.mask.selecting') : k.label}</span>
              </Button>
            ))}
          </div>
          {problem ? (
            <p className="text-xs text-destructive" role="alert">
              {problem}
            </p>
          ) : null}
        </div>
      ) : null}

      {list.length > 0 ? (
        <div className="flex flex-wrap gap-1.5" role="group" aria-label={t('tools.mask.listLabel')}>
          {list.map((m, i) => (
            <span key={m.id} className={cn('inline-flex h-8 items-center overflow-hidden rounded-full text-xs font-medium transition-colors', m.id === selected ? 'bg-accent text-accent-foreground' : 'bg-raised text-muted-foreground')}>
              <button type="button" className="h-8 pl-3 pr-1.5 hover:opacity-80" aria-pressed={m.id === selected} onClick={() => setSelected(m.id)} data-testid={`mask-chip-${m.id}`}>
                {maskLabel(m, i)}
              </button>
              <button type="button" className="grid size-8 place-items-center hover:opacity-80" aria-label={t('tools.mask.removeItem', { name: maskLabel(m, i) })} onClick={() => onCommit(removeMask(list, m.id))}>
                <X className="size-3.5" />
              </button>
            </span>
          ))}
        </div>
      ) : (
        <p className="text-xs text-muted-foreground">{t('tools.mask.intro')}</p>
      )}

      {current && thumb ? (
        <>
          <DevelopPicture thumb={thumb} luts={luts} look={look} aspect={aspect} overlayId={overlayId} onPointer={pointer} className={current.kind === 'brush' ? 'cursor-crosshair' : 'cursor-pointer'} testId="mask-picture">
            {current.kind !== 'brush' ? (
              <>
                <svg viewBox="0 0 100 100" preserveAspectRatio="none" className="pointer-events-none absolute inset-0 size-full">
                  <path d={outline(current, aspect)} fill="none" stroke="rgba(0,0,0,0.55)" strokeWidth="4" vectorEffect="non-scaling-stroke" />
                  <path d={outline(current, aspect)} fill="none" stroke="#fff" strokeWidth="2" vectorEffect="non-scaling-stroke" strokeDasharray={current.kind === 'radial' ? undefined : '6 4'} />
                </svg>
                {handlesOf(current, aspect).map((h) => (
                  <span key={h.id} className="pointer-events-none absolute size-3.5 -translate-x-1/2 -translate-y-1/2 rounded-full border-2 border-white bg-accent shadow ring-1 ring-black/40" style={{ left: `${h.x * 100}%`, top: `${h.y * 100}%` }} />
                ))}
              </>
            ) : null}
          </DevelopPicture>
          <div className="flex flex-wrap items-center gap-2">
            <Button variant={showMask ? 'primary' : 'secondary'} className="h-9 px-3" aria-pressed={showMask} onClick={() => setShowMask((s) => !s)} data-testid="mask-overlay">
              {showMask ? <Eye /> : <EyeOff />} {t('tools.mask.show')}
            </Button>
            {current.kind !== 'brush' ? (
              <Button variant={current.invert ? 'primary' : 'secondary'} className="h-9 px-3" aria-pressed={!!current.invert} onClick={() => commitCurrent({ invert: !current.invert })}>
                {t('tools.mask.invert')}
              </Button>
            ) : (
              <Button variant="secondary" className="h-9 px-3" disabled={(current.strokes?.length ?? 0) === 0} onClick={() => onCommit(undoStroke(list, current.id))}>
                <Undo2 /> {t('tools.mask.undoStroke')}
              </Button>
            )}
            <Button variant={current.enabled === false ? 'primary' : 'ghost'} className="ml-auto h-9 px-3" aria-pressed={current.enabled === false} onClick={() => commitCurrent({ enabled: current.enabled === false })}>
              {current.enabled === false ? t('tools.mask.enable') : t('tools.mask.disable')}
            </Button>
          </div>

          {current.kind === 'brush' ? (
            <div className="space-y-1">
              <Segmented<'paint' | 'erase'> label={t('tools.mask.brushTool')} value={tool.erase ? 'erase' : 'paint'} onChange={(v) => setTool((o) => ({ ...o, erase: v === 'erase' }))} options={[{ value: 'paint', label: t('tools.mask.paint') }, { value: 'erase', label: t('tools.mask.erase') }]} fill />
              <SliderRow label={t('tools.mask.size')} value={tool.size} min={0.02} max={0.5} step={0.01} zero={0.12} format={(v) => `${Math.round(v * 100)}`} onLive={(v) => setTool((o) => ({ ...o, size: v }))} onCommit={(v) => setTool((o) => ({ ...o, size: v }))} />
              <SliderRow label={t('tools.mask.feather')} value={tool.feather} min={0} max={1} step={0.02} zero={0.6} format={(v) => `${Math.round(v * 100)}`} onLive={(v) => setTool((o) => ({ ...o, feather: v }))} onCommit={(v) => setTool((o) => ({ ...o, feather: v }))} />
              <SliderRow label={t('tools.mask.flow')} value={tool.flow} min={0.05} max={1} step={0.05} zero={1} format={(v) => `${Math.round(v * 100)}`} onLive={(v) => setTool((o) => ({ ...o, flow: v }))} onCommit={(v) => setTool((o) => ({ ...o, flow: v }))} />
            </div>
          ) : null}
          {current.kind === 'radial' ? (
            <div className="space-y-1">
              <SliderRow label={t('tools.mask.feather')} value={current.feather ?? 0.5} min={0} max={1} step={0.02} zero={0.5} format={(v) => `${Math.round(v * 100)}`} onLive={(v) => live(updateMask(work.current, current.id, { feather: v }))} onCommit={(v) => commitCurrent({ feather: v })} />
              <SliderRow label={t('tools.mask.angle')} value={current.angle ?? 0} min={-90} max={90} step={1} format={(v) => `${Math.round(v)}°`} onLive={(v) => live(updateMask(work.current, current.id, { angle: v }))} onCommit={(v) => commitCurrent({ angle: v })} />
            </div>
          ) : null}

          <div className="space-y-1 border-t border-border pt-3" aria-label={t('tools.mask.adjustmentsOf', { name: maskLabel(current, index) })}>
            {MASK_SLIDERS.map((s) => (
              <SliderRow key={s.key} label={s.label} value={current.adjust?.[s.key] ?? 0} min={s.min} max={s.max} step={s.step} format={(v) => `${v > 0 && s.min < 0 ? '+' : ''}${Math.round(s.key === 'exposure' ? v * 50 : v * 100)}`} onLive={(v) => live(setMaskAdjust(work.current, current.id, s.key, v))} onCommit={(v) => onCommit(setMaskAdjust(list, current.id, s.key, v))} />
            ))}
          </div>
        </>
      ) : null}
    </div>
  );
}
