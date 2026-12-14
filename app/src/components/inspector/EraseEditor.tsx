import { Eraser, Loader2, MousePointerClick, Paintbrush, Redo2, Trash2, Undo2 } from 'lucide-react';
import type { EraseOp, ErasePoint, EraseStroke } from 'muninn-renderer';
import * as React from 'react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { BeforeAfter, type RestorePair } from '@/components/inspector/RestorePanel';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { friendlyError } from '@/lib/errors';
import { f, t, useT } from '@/lib/i18n';
import { thumbnail } from '@/lib/media';
import { fileUrl, isCancelled, rpc, type CallHandle } from '@/lib/rpc';
import { ModelOffer } from '@/components/ModelOffer';
import { useModelsRevision } from '@/lib/modelFeatures';
import { PeopleLayer, usePeople } from './ErasePeopleLayer';
import { PEOPLE_GROW, personAt, personFromBox, togglePerson, type PersonPrompt } from './erasePeople';

/** Share of the photo above which a removal rarely looks natural (same threshold as the server's `ErasePolicy.BigMask`). */
export const BIG_MASK = 0.35;
export const DEFAULT_GROW = 6;
const DRAG_PIXELS = 8;

export interface EraseInfo {
  fill: boolean;
  select: boolean;
  /** The diffusion model of "Calidad alta" is installed. */
  high?: boolean;
  /** The "Personas" tool can find people (Florence-2 and SAM 2 are installed). */
  people?: boolean;
}

export type Quality = 'standard' | 'high';

interface Variant {
  seed: number;
  after: string;
  seconds: number;
}

/** True when the high quality engine should be offered up front: it is installed and the selection is a big area (LaMa smears those). */
export function suggestHigh(coverage: number, high: boolean | undefined): boolean {
  return high === true && coverage > BIG_MASK;
}

/** "35 %" for a 0..1 fraction. */
export const percentText = (v: number): string => f.percent(Math.round(Math.min(1, Math.max(0, v)) * 100) / 100, 0);

interface Selection {
  points: ErasePoint[];
  box: { x: number; y: number; w: number; h: number } | null;
  strokes: EraseStroke[];
  /** Whole people chosen with the "Personas" tool. */
  people?: PersonPrompt[];
}

interface SelectReply {
  width: number;
  height: number;
  mask: string;
  coverage: number;
  overlay: string;
  seconds: number;
}

type Mode = 'pick' | 'people' | 'brush' | 'rub';

const EMPTY: Selection = { points: [], box: null, strokes: [] };
const clamp01 = (v: number): number => Math.min(1, Math.max(0, v));

/** Warning text for a selection, or null when its size is fine. */
export function coverageWarning(coverage: number): string | null {
  return coverage > BIG_MASK ? t('tools.erase.big') : null;
}

/** Seconds as the interface shows them: "3,4 s". */
export const secondsText = (s: number): string => t('common.seconds_short', { value: f.number(Math.round(s * 10) / 10, 1) });

export function newRemovalId(): string {
  return Math.random().toString(36).slice(2, 10);
}

/** The removal that a finished selection becomes (mask for the export, clicks and strokes to reopen it). */
export function buildOp(sel: Selection, reply: Pick<SelectReply, 'width' | 'height' | 'mask'>, grow: number, quality: Quality = 'standard', seed = 0): EraseOp {
  return {
    id: newRemovalId(),
    maskWidth: reply.width,
    maskHeight: reply.height,
    mask: reply.mask,
    grow: grow === DEFAULT_GROW ? null : grow,
    points: sel.points.length > 0 ? sel.points : null,
    box: sel.box,
    strokes: sel.strokes.length > 0 ? sel.strokes : null,
    quality: quality === 'high' ? 'high' : null,
    seed: quality === 'high' ? seed : null,
  };
}

/** "Borrar objetos": the list of removals of the photo and the editor that makes a new one (click, box or brush, then fill). */
export function EraseEditor({ source, ops, onChange }: { source: string; ops: EraseOp[]; onChange: (ops: EraseOp[] | null) => void }): React.JSX.Element {
  const { t } = useT();
  const [open, setOpen] = useState(false);
  const [info, setInfo] = useState<EraseInfo | null>(null);
  const models = useModelsRevision();
  useEffect(() => {
    let alive = true;
    void rpc<EraseInfo>('erase.info', {}).promise.then((i) => alive && setInfo(i)).catch(() => alive && setInfo({ fill: false, select: false }));
    return () => {
      alive = false;
    };
  }, [models]);
  const set = (next: EraseOp[]): void => onChange(next.length > 0 ? next : null);
  return (
    <div className="space-y-3" data-testid="erase-panel">
      {info && !info.fill ? <ModelOffer pack="erase" className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
      {info?.fill && !info.select ? <ModelOffer pack="erase-select" note={t('tools.erase.noSelectModel')} className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
      {ops.length > 0 ? (
        <ul className="space-y-1.5" data-testid="erase-list">
          {ops.map((o, i) => (
            <li key={o.id} className="flex items-center gap-2 rounded-lg bg-raised px-2.5 py-1.5 text-sm">
              <label className="flex flex-1 items-center gap-2">
                <input type="checkbox" checked={o.enabled !== false} onChange={(e) => set(ops.map((x) => (x.id === o.id ? { ...x, enabled: e.target.checked ? null : false } : x)))} />
                <span>{t('tools.erase.object', { n: i + 1 })}</span>
              </label>
              <Button variant="ghost" size="icon" className="size-7" aria-label={t('tools.erase.removeErase', { n: i + 1 })} onClick={() => set(ops.filter((x) => x.id !== o.id))}>
                <Trash2 />
              </Button>
            </li>
          ))}
        </ul>
      ) : null}
      <Button variant="secondary" className="h-9 w-full" disabled={!info?.fill} onClick={() => setOpen(true)} data-testid="erase-open">
        <Eraser /> {ops.length > 0 ? t('tools.erase.eraseAnother') : t('tools.erase.eraseObjects')}
      </Button>
      {open ? <EraseDialog source={source} ops={ops} info={info} onClose={() => setOpen(false)} onDone={(op) => set([...ops, op])} /> : null}
    </div>
  );
}

function EraseDialog({ source, ops, info, onClose, onDone }: { source: string; ops: EraseOp[]; info: EraseInfo | null; onClose: () => void; onDone: (op: EraseOp) => void }): React.JSX.Element {
  const { t } = useT();
  const canPick = info?.select ?? false;
  const [url, setUrl] = useState<string | null>(null);
  const [aspect, setAspect] = useState(1.5);
  const [mode, setMode] = useState<Mode>(canPick ? 'pick' : 'brush');
  const [sel, setSel] = useState<Selection>(EMPTY);
  const [past, setPast] = useState<Selection[]>([]);
  const [future, setFuture] = useState<Selection[]>([]);
  const [reply, setReply] = useState<SelectReply | null>(null);
  const [grow, setGrow] = useState(DEFAULT_GROW);
  const [radius, setRadius] = useState(0.012);
  const [draft, setDraft] = useState<{ x: number; y: number }[] | null>(null);
  const [drawing, setDrawing] = useState<{ x0: number; y0: number; x: number; y: number } | null>(null);
  const [pair, setPair] = useState<RestorePair | null>(null);
  const [busy, setBusy] = useState<'select' | 'fill' | null>(null);
  const [elapsed, setElapsed] = useState(0);
  const [quality, setQuality] = useState<Quality>('standard');
  const [variants, setVariants] = useState<Variant[]>([]);
  const [seed, setSeed] = useState(0);
  const [fraction, setFraction] = useState(0);
  const touchedQuality = useRef(false);
  const touchedGrow = useRef(false);
  const [hover, setHover] = useState(-1);
  const found = usePeople(source, mode === 'people' && info?.people === true);
  const people = found.status === 'ready' ? found.people : [];
  const running = useRef<CallHandle<unknown> | null>(null);
  const [error, setError] = useState<string | null>(null);
  // the last error came from the fill itself (not the selection): the person can run it again from the message
  const [fillFailed, setFillFailed] = useState(false);
  const picture = useRef<HTMLDivElement>(null);
  const gesture = useRef<{ x: number; y: number; moved: boolean; rub: boolean; stroke: number[][] } | null>(null);
  const ticket = useRef(0);
  const warning = reply ? coverageWarning(reply.coverage) : null;

  useEffect(() => {
    let alive = true;
    void thumbnail(source, 1600).then((p) => alive && setUrl(fileUrl(p)));
    return () => {
      alive = false;
    };
  }, [source]);
  useEffect(() => {
    // A big area: offer the slow, better engine up front (unless the user already chose).
    if (reply && !touchedQuality.current) {
      setQuality(suggestHigh(reply.coverage, info?.high) ? 'high' : 'standard');
    }
  }, [reply, info?.high]);
  useEffect(() => {
    if (!busy) {
      return;
    }
    const start = Date.now();
    setElapsed(0);
    const timer = setInterval(() => setElapsed((Date.now() - start) / 1000), 200);
    return () => clearInterval(timer);
  }, [busy]);

  const select = useCallback(
    async (next: Selection): Promise<void> => {
      const mine = ++ticket.current;
      setSel(next);
      setPair(null);
      setVariants([]);
      setError(null);
      if (next.points.length === 0 && !next.box && next.strokes.length === 0 && (next.people ?? []).length === 0) {
        setReply(null);
        return;
      }
      setBusy('select');
      try {
        const r = await rpc<SelectReply>('erase.select', { source, points: next.points, box: next.box, strokes: next.strokes, people: next.people ?? [] }).promise;
        if (mine === ticket.current) {
          setReply(r);
        }
      } catch (e) {
        if (mine === ticket.current) {
          setError(friendlyError(e));
        }
      } finally {
        if (mine === ticket.current) {
          setBusy(null);
        }
      }
    },
    [source],
  );
  const change = (next: Selection): void => {
    // whole people need a wider margin (hair, shoes, the soft edge): unless the margin was set by hand
    if ((next.people ?? []).length > 0 && !touchedGrow.current) {
      setGrow((g) => Math.max(g, PEOPLE_GROW));
    }
    setPast((p) => [...p, sel]);
    setFuture([]);
    void select(next);
  };
  const undo = (): void => {
    const last = past[past.length - 1];
    if (last) {
      setFuture((f) => [sel, ...f]);
      setPast((p) => p.slice(0, -1));
      void select(last);
    }
  };
  const redo = (): void => {
    const next = future[0];
    if (next) {
      setPast((p) => [...p, sel]);
      setFuture((f) => f.slice(1));
      void select(next);
    }
  };

  const at = (e: React.PointerEvent): { x: number; y: number } => {
    const box = picture.current?.getBoundingClientRect();
    return box ? { x: clamp01((e.clientX - box.left) / box.width), y: clamp01((e.clientY - box.top) / box.height) } : { x: 0, y: 0 };
  };
  const onDown = (e: React.PointerEvent): void => {
    if (busy === 'fill') {
      return;
    }
    e.currentTarget.setPointerCapture(e.pointerId);
    const p = at(e);
    const rub = mode === 'rub' || (mode === 'pick' && (e.button === 2 || e.altKey));
    gesture.current = { x: e.clientX, y: e.clientY, moved: false, rub, stroke: [[p.x, p.y]] };
    if (mode !== 'pick' && mode !== 'people') {
      setDraft([p]);
    }
  };
  const onMove = (e: React.PointerEvent): void => {
    const g = gesture.current;
    if (!g) {
      if (mode === 'people') {
        const p = at(e);
        setHover(personAt(people, p.x, p.y));
      }
      return;
    }
    const p = at(e);
    if (Math.hypot(e.clientX - g.x, e.clientY - g.y) > DRAG_PIXELS) {
      g.moved = true;
    }
    if (mode === 'pick' || mode === 'people') {
      if (g.moved && !g.rub) {
        const first = g.stroke[0] ?? [p.x, p.y];
        setDrawing({ x0: first[0] ?? 0, y0: first[1] ?? 0, x: p.x, y: p.y });
      }
    } else {
      g.stroke.push([p.x, p.y]);
      setDraft((d) => (d ? [...d, p] : d));
    }
  };
  const onUp = (e: React.PointerEvent): void => {
    const g = gesture.current;
    gesture.current = null;
    setDraft(null);
    setDrawing(null);
    if (!g) {
      return;
    }
    const p = at(e);
    if (mode === 'people') {
      const first = g.stroke[0] ?? [p.x, p.y];
      const x0 = first[0] ?? 0;
      const y0 = first[1] ?? 0;
      // a click picks (or drops) the person under it; a drag marks one the detector missed
      const person = g.moved ? personFromBox({ x: Math.min(x0, p.x), y: Math.min(y0, p.y), w: Math.abs(p.x - x0), h: Math.abs(p.y - y0) }) : (people[personAt(people, p.x, p.y)] ?? null);
      if (person) {
        change({ ...sel, people: togglePerson(sel.people ?? [], person) });
      }
      return;
    }
    if (mode === 'pick') {
      const first = g.stroke[0] ?? [p.x, p.y];
      const x0 = first[0] ?? 0;
      const y0 = first[1] ?? 0;
      if (g.moved && !g.rub) {
        change({ ...sel, box: { x: Math.min(x0, p.x), y: Math.min(y0, p.y), w: Math.abs(p.x - x0), h: Math.abs(p.y - y0) } });
      } else {
        change({ ...sel, points: [...sel.points, { x: p.x, y: p.y, add: !g.rub }] });
      }
      return;
    }
    change({ ...sel, strokes: [...sel.strokes, { points: g.stroke, radius, add: mode === 'brush' }] });
  };

  const fill = async (): Promise<void> => {
    if (!reply) {
      return;
    }
    setBusy('fill');
    setError(null);
    setFillFailed(false);
    setFraction(0);
    try {
      if (quality === 'high' && info?.high) {
        const op = buildOp(sel, reply, grow, 'high', 0);
        const call = rpc<{ before: string; variants: Variant[] }>('erase.variants', { source, removals: [...ops, op], opId: op.id, count: 3 }, (p) => setFraction(p.done / Math.max(1, p.total)));
        running.current = call;
        const r = await call.promise;
        const first = r.variants[0];
        if (first) {
          setVariants(r.variants);
          setSeed(first.seed);
          setPair({ before: r.before, after: first.after, faces: 0, seconds: r.variants.reduce((s, v) => s + v.seconds, 0) });
        }
      } else {
        const op = buildOp(sel, reply, grow);
        const r = await rpc<{ before: string; after: string; seconds: number }>('erase.preview', { source, removals: [...ops, op] }).promise;
        setPair({ before: r.before, after: r.after, faces: 0, seconds: r.seconds });
      }
    } catch (e) {
      if (!isCancelled(e)) {
        setError(friendlyError(e));
        setFillFailed(true);
      }
    } finally {
      running.current = null;
      setBusy(null);
    }
  };
  const pickVariant = (v: Variant): void => {
    setSeed(v.seed);
    setPair((p) => (p ? { ...p, after: v.after } : p));
  };

  const hasSelection = (reply?.coverage ?? 0) > 0;
  const hasSelectionNow = hasSelection;
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={t('tools.erase.eraseObjects')} description={t('tools.erase.description')} className="w-[min(980px,calc(100vw-48px))] p-6" data-testid="erase-editor">
        <div className="flex flex-col gap-3">
          <p className="text-sm text-muted-foreground" data-testid="erase-hint">
            {mode === 'pick' ? t('tools.erase.hintPick') : mode === 'people' ? t('tools.erase.hintPeople') : mode === 'brush' ? t('tools.erase.hintBrush') : t('tools.erase.hintRub')}
          </p>
          {mode === 'people' && info?.select && !info.people ? <ModelOffer pack="captions" note={t('tools.erase.peopleNeedsModel')} className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
          {mode === 'people' && found.status === 'failed' ? (
            <p className="text-sm text-destructive" data-testid="erase-people-error">
              {found.error}
            </p>
          ) : null}
          {mode === 'people' && found.status === 'ready' && found.people.length === 0 ? (
            <p className="text-sm text-muted-foreground" data-testid="erase-people-none">
              {t('tools.erase.peopleNone')}
            </p>
          ) : null}
          {pair ? (
            <div className="mx-auto w-full space-y-1.5" style={{ maxWidth: `calc(min(52vh, 500px) * ${Math.min(2.2, Math.max(0.5, aspect))})` }}>
              <BeforeAfter before={pair.before} after={pair.after} afterLabel={t('tools.erase.withoutObject')} />
              <p className="text-xs text-muted-foreground" data-testid="erase-result">
                {t('tools.erase.result', { time: pair.seconds > 0 ? t('tools.erase.resultTime', { time: secondsText(pair.seconds) }) : '' })}
              </p>
              {variants.length > 1 ? (
                <div className="flex items-center gap-2" data-testid="erase-variants" role="radiogroup" aria-label={t('tools.erase.variants')}>
                  <span className="text-xs text-muted-foreground">{t('tools.erase.chooseVariant')}</span>
                  {variants.map((v, i) => (
                    <button
                      key={v.seed}
                      type="button"
                      role="radio"
                      aria-checked={v.seed === seed}
                      aria-label={t('tools.erase.variant', { n: i + 1 })}
                      className={`h-14 overflow-hidden rounded-md ring-2 ${v.seed === seed ? 'ring-accent' : 'ring-border'}`}
                      onClick={() => pickVariant(v)}
                      data-testid={`erase-variant-${i}`}
                    >
                      <img src={fileUrl(v.after)} alt="" draggable={false} className="h-full w-auto" />
                    </button>
                  ))}
                </div>
              ) : null}
            </div>
          ) : (
            <div className="relative grid h-[min(56vh,540px)] place-items-center overflow-hidden rounded-xl bg-black ring-1 ring-border">
              <div
                ref={picture}
                className="relative touch-none select-none"
                style={{ aspectRatio: String(aspect), maxHeight: '100%', maxWidth: '100%', height: aspect > 1.6 ? undefined : '100%', width: aspect > 1.6 ? '100%' : undefined, cursor: mode === 'people' && hover >= 0 ? 'pointer' : 'crosshair' }}
                onPointerDown={onDown}
                onPointerMove={onMove}
                onPointerUp={onUp}
                onPointerCancel={() => (gesture.current = null)}
                onPointerLeave={() => setHover(-1)}
                onContextMenu={(e) => e.preventDefault()}
                data-testid="erase-stage"
              >
                {url ? <img src={url} alt={t('tools.erase.photoAlt')} draggable={false} className="size-full" onLoad={(e) => setAspect(e.currentTarget.naturalWidth / Math.max(1, e.currentTarget.naturalHeight))} /> : <p className="absolute inset-0 grid place-items-center text-sm text-muted-foreground">{t('tools.erase.loading')}</p>}
                {reply ? <img src={reply.overlay} alt="" draggable={false} className="pointer-events-none absolute inset-0 size-full" style={{ imageRendering: 'auto' }} data-testid="erase-overlay" /> : null}
                {mode === 'people' && people.length > 0 ? <PeopleLayer people={people} chosen={sel.people ?? []} hover={hover} /> : null}
                {sel.points.map((p, i) => (
                  <span key={i} className={`pointer-events-none absolute size-3 -translate-x-1/2 -translate-y-1/2 rounded-full ring-2 ring-white ${p.add === false ? 'bg-destructive' : 'bg-accent'}`} style={{ left: `${p.x * 100}%`, top: `${p.y * 100}%` }} />
                ))}
                {drawing ? <span className="pointer-events-none absolute border-2 border-dashed border-white" style={{ left: `${Math.min(drawing.x0, drawing.x) * 100}%`, top: `${Math.min(drawing.y0, drawing.y) * 100}%`, width: `${Math.abs(drawing.x - drawing.x0) * 100}%`, height: `${Math.abs(drawing.y - drawing.y0) * 100}%` }} /> : null}
                {draft && draft.length > 0 ? (
                  <svg className="pointer-events-none absolute inset-0 size-full" viewBox="0 0 1 1" preserveAspectRatio="none">
                    <polyline points={draft.map((d) => `${d.x},${d.y}`).join(' ')} fill="none" stroke={mode === 'brush' ? 'rgba(255,45,85,0.6)' : 'rgba(255,255,255,0.6)'} strokeWidth={radius * 2} strokeLinecap="round" strokeLinejoin="round" />
                  </svg>
                ) : null}
              </div>
              {busy ? (
                <span className="absolute left-3 top-3 flex items-center gap-2 rounded-full bg-black/70 px-3 py-1 text-xs text-white" data-testid="erase-progress">
                  <Loader2 className="size-3.5 animate-spin" /> {busy === 'fill' ? (quality === 'high' ? t('tools.erase.removingHigh', { percent: percentText(fraction) }) : t('tools.erase.removing')) : t('tools.erase.finding')} {secondsText(elapsed)}
                </span>
              ) : null}
              {mode === 'people' && found.status === 'finding' && !busy ? (
                <span className="absolute left-3 top-3 flex items-center gap-2 rounded-full bg-black/70 px-3 py-1 text-xs text-white" data-testid="erase-people-finding">
                  <Loader2 className="size-3.5 animate-spin" /> {t('tools.erase.findingPeople')}
                </span>
              ) : null}
            </div>
          )}

          {mode === 'people' && (sel.people ?? []).length > 0 && !warning ? (
            <p className="text-sm text-muted-foreground" data-testid="erase-people-note">
              {info?.high ? t('tools.erase.peopleNoteHigh') : t('tools.erase.peopleNote')}
            </p>
          ) : null}
          {warning ? (
            <p className="rounded-lg bg-destructive/10 p-2.5 text-sm text-destructive" role="alert" data-testid="erase-warning">
              {warning}
            </p>
          ) : null}
          {error ? (
            <div className="flex items-center gap-3">
              <p className="text-sm text-destructive" data-testid="erase-error">
                {error}
              </p>
              {fillFailed ? (
                <Button className="h-9 shrink-0" variant="outline" onClick={() => void fill()} disabled={!hasSelection || busy !== null} data-testid="erase-retry">
                  {t('common.retry')}
                </Button>
              ) : null}
            </div>
          ) : null}

          {!pair ? (
            <div className="flex flex-wrap items-center gap-3">
              <Segmented<Mode>
                label={t('tools.erase.tool')}
                value={mode}
                onChange={setMode}
                options={[
                  ...(canPick ? [{ value: 'pick' as Mode, label: t('tools.erase.toolPick') }] : []),
                  ...(canPick ? [{ value: 'people' as Mode, label: t('tools.erase.toolPeople') }] : []),
                  { value: 'brush', label: t('tools.erase.toolBrush') },
                  { value: 'rub', label: t('tools.erase.toolRub') },
                ]}
              />
              {mode === 'brush' || mode === 'rub' ? (
                <div className="grid w-56 grid-cols-[3.5rem_1fr] items-center gap-2">
                  <span className="text-sm text-muted-foreground">{t('tools.erase.size')}</span>
                  <Slider aria-label={t('tools.erase.brushSize')} min={0.003} max={0.05} step={0.001} value={[radius]} onValueChange={([v]) => v !== undefined && setRadius(v)} />
                </div>
              ) : null}
              <div className="ml-auto grid w-64 grid-cols-[4rem_1fr_2rem] items-center gap-2">
                <span className="text-sm text-muted-foreground">{t('tools.erase.margin')}</span>
                <Slider aria-label={t('tools.erase.marginLabel')} min={0} max={24} step={1} value={[grow]}
                  onValueChange={([v]) => {
                    if (v !== undefined) {
                      touchedGrow.current = true;
                      setGrow(v);
                    }
                  }}
                />
                <span className="text-right text-xs tabular">{grow}</span>
              </div>
              {info?.high && hasSelectionNow ? (
                <Segmented<Quality>
                  label={t('tools.erase.quality')}
                  value={quality}
                  onChange={(q) => {
                    touchedQuality.current = true;
                    setQuality(q);
                  }}
                  options={[
                    { value: 'standard', label: t('tools.erase.qualityStandard') },
                    { value: 'high', label: t('tools.erase.qualityHigh') },
                  ]}
                />
              ) : null}
            </div>
          ) : null}

          <div className="flex flex-wrap items-center gap-2">
            <Button variant="secondary" className="h-9 px-3" onClick={undo} disabled={past.length === 0 || busy === 'fill'} data-testid="erase-undo">
              <Undo2 /> {t('common.undo')}
            </Button>
            <Button variant="secondary" className="h-9 px-3" onClick={redo} disabled={future.length === 0 || busy === 'fill'}>
              <Redo2 /> {t('common.redo')}
            </Button>
            <Button variant="ghost" className="h-9 px-3" onClick={() => change(EMPTY)} disabled={!hasSelection && sel.strokes.length === 0 && (sel.people ?? []).length === 0}>
              {t('tools.erase.startAgain')}
            </Button>
            {pair ? (
              <Button variant="ghost" className="h-9 px-3" onClick={() => setPair(null)}>
                <MousePointerClick /> {t('tools.erase.backToSelection')}
              </Button>
            ) : null}
            <span className="ml-auto" />
            {busy === 'fill' ? (
              <Button variant="secondary" className="h-9" onClick={() => running.current?.cancel()} disabled={!running.current} data-testid="erase-cancel">
                {t('tools.erase.stop')}
              </Button>
            ) : null}
            <Button variant="secondary" className="h-9" onClick={onClose}>
              {t('common.cancel')}
            </Button>
            {!pair ? (
              <Button className="h-9" onClick={() => void fill()} disabled={!hasSelection || busy !== null} data-testid="erase-run">
                {busy === 'fill' ? <Loader2 className="animate-spin" /> : <Paintbrush />} {t('tools.erase.remove')}
              </Button>
            ) : (
              <Button
                className="h-9"
                onClick={() => {
                  if (reply) {
                    onDone(buildOp(sel, reply, grow, pair && variants.length > 0 ? 'high' : quality === 'high' && info?.high ? 'high' : 'standard', seed));
                  }
                  onClose();
                }}
                data-testid="erase-apply"
              >
                {t('tools.erase.apply')}
              </Button>
            )}
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}
