import { Eraser, ListPlus, MousePointerClick, Paintbrush, Redo2, Trash2, Undo2 } from 'lucide-react';
import type { EraseOp, ErasePoint, EraseStroke } from 'muninn-renderer';
import * as React from 'react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { BeforeAfter, type RestorePair } from '@/components/inspector/RestorePanel';
import { Button } from '@/components/ui/button';
import { Spinner } from '@/components/ui/spinner';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { friendlyError } from '@/lib/errors';
import { useFullPatches } from '@/lib/fullPatches';
import { f, t, useT } from '@/lib/i18n';
import { thumbnail } from '@/lib/media';
import { fileUrl, isCancelled, rpc, type CallHandle } from '@/lib/rpc';
import { ModelOffer } from '@/components/ModelOffer';
import { ZoomBar } from '@/components/photo/ZoomBar';
import { useZoomPan } from '@/components/photo/useZoomPan';
import { SharpeningNote } from '@/components/photo/SharpeningNote';
import { aspectOf, TiledPicture, usePhotoInfo, useZoomedIn } from '@/components/photo/TiledPicture';
import type { PhotoPatch } from '@/player/PictureTiles';
import { Tip } from '@/components/ui/tooltip';
import { chainOps, chainResult, erasePicture, keepRemoving, opsToApply, patchNow, pendingSelection, record, redo, startHistory, undo, withSelection, type EraseHistory } from '@/lib/eraseChain';
import { cn } from '@/lib/utils';
import { useSlow } from '@/lib/slow';
import { useModelsRevision } from '@/lib/modelFeatures';
import { PictureWait } from './PictureWait';
import { PeopleLayer, usePeople } from './ErasePeopleLayer';
import { handPersonAt, PEOPLE_GROW, personAt, personFromBox, togglePerson, type PersonPrompt } from './erasePeople';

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

const NO_PATCHES: PhotoPatch[] = [];
/** Names a list of removals as the server makes it. */
const removalsKey = (ops: EraseOp[]): string => ops.filter((o) => o.enabled !== false).map((o) => `${o.id}:${o.grow ?? ''}:${o.quality ?? ''}:${o.seed ?? ''}`).join('|');
const EMPTY: Selection = { points: [], box: null, strokes: [] };
/** A stroke for an SVG polyline; a single point is drawn as a dot. */
const strokePoints = (stroke: number[][]): string => (stroke.length === 1 ? [...stroke, ...stroke] : stroke).map((p) => p.join(',')).join(' ');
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
export function EraseEditor({ source, aspect, ops, onChange }: { source: string; /** Width over height of the photo, so its place is kept while it loads. */ aspect?: number; ops: EraseOp[]; onChange: (ops: EraseOp[] | null) => void }): React.JSX.Element {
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
  const looking = useSlow(info === null);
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
      <Button variant="secondary" className="h-9 w-full" disabled={!info?.fill} aria-busy={info === null} onClick={() => setOpen(true)} data-testid="erase-open">
        {looking ? <Spinner /> : <Eraser />} {ops.length > 0 ? t('tools.erase.eraseAnother') : t('tools.erase.eraseObjects')}
      </Button>
      {open ? <EraseDialog source={source} photoAspect={aspect} ops={ops} info={info} onClose={() => setOpen(false)} onDone={(added) => set([...ops, ...added])} /> : null}
    </div>
  );
}

type History = EraseHistory<Selection, SelectReply, RestorePair>;

const isEmptySelection = (s: Selection): boolean => s.points.length === 0 && !s.box && s.strokes.length === 0 && (s.people ?? []).length === 0;

function EraseDialog({ source, photoAspect = 1.5, ops, info, onClose, onDone }: { source: string; photoAspect?: number; ops: EraseOp[]; info: EraseInfo | null; onClose: () => void; onDone: (added: EraseOp[]) => void }): React.JSX.Element {
  const { t } = useT();
  const canPick = info?.select ?? false;
  const [url, setUrl] = useState<string | null>(null);
  const full = usePhotoInfo(source);
  const [pictureAspect, setPictureAspect] = useState(photoAspect);
  const aspect = aspectOf(full, pictureAspect);
  const [natural, setNatural] = useState(0);
  const [mode, setMode] = useState<Mode>(canPick ? 'pick' : 'brush');
  // what the dialog shows (selection, its answer, the before / after of trying it, the removals kept with «Seguir quitando»), as an undo history
  const [hist, setHist] = useState<History>(() => startHistory<Selection, SelectReply, RestorePair>(EMPTY));
  const { sel, reply, pair } = hist.now;
  const chain = hist.now.chain;
  const [grow, setGrow] = useState(DEFAULT_GROW);
  const [radius, setRadius] = useState(0.012);
  // the stroke being painted is drawn without React: the dialog does not change until it is let go
  const [painting, setPainting] = useState(false);
  const line = useRef<SVGPolylineElement>(null);
  const [drawing, setDrawing] = useState<{ x0: number; y0: number; x: number; y: number } | null>(null);
  const [busy, setBusy] = useState<'select' | 'fill' | null>(null);
  const [elapsed, setElapsed] = useState(0);
  const [quality, setQuality] = useState<Quality>('standard');
  const [variants, setVariants] = useState<Variant[]>([]);
  const [seed, setSeed] = useState(0);
  const [fraction, setFraction] = useState(0);
  const touchedQuality = useRef(false);
  const touchedGrow = useRef(false);
  const [hover, setHover] = useState(-1);
  // the removals the photo already has: the dialog opens on their result, not on the original with the removed objects back (R1-7)
  const active = ops.filter((o) => o.enabled !== false);
  const [opened, setOpened] = useState<{ status: 'none' | 'loading' | 'ready' | 'failed'; after?: string }>({ status: active.length > 0 ? 'loading' : 'none' });
  const kept = chainOps(hist.now);
  const found = usePeople(source, mode === 'people' && info?.people === true, [...ops, ...kept]);
  const people = found.status === 'ready' ? found.people : [];
  const running = useRef<CallHandle<unknown> | null>(null);
  const [error, setError] = useState<string | null>(null);
  // the last error came from the fill itself (not the selection): the person can run it again from the message
  const [fillFailed, setFillFailed] = useState(false);
  const picture = useRef<HTMLDivElement>(null);
  const [sharpening, setSharpening] = useState(false);
  const startLine = useCallback((el: SVGPolylineElement | null): void => {
    line.current = el;
    el?.setAttribute('points', strokePoints(gesture.current?.stroke ?? []));
  }, []);
  const setPicture = (el: HTMLDivElement | null): void => {
    picture.current = el;
    zoom.contentRef.current = el;
  };
  const gesture = useRef<{ x: number; y: number; moved: boolean; rub: boolean; stroke: number[][] } | null>(null);
  const ticket = useRef(0);
  const telling = useSlow(busy !== null);
  const warning = reply ? coverageWarning(reply.coverage) : null;
  // the picture the next object is chosen on: the photo, or the result of the removals kept so far
  const base = chainResult(hist.now);
  const shownUrl = erasePicture(base ? fileUrl(base.after) : null, { ...opened, after: opened.after ? fileUrl(opened.after) : undefined }, url);
  // «100 %» is one pixel of the photo, not of the reduced picture underneath
  const zoom = useZoomPan({ aspect, naturalWidth: full?.width ?? natural, enabled: !pair, resetKey: source });
  const plain = active.length === 0 && kept.length === 0;
  const closer = useZoomedIn(zoom.store);
  const removed = useFullPatches('erase.preview', { source, removals: [...ops, ...kept] }, plain ? null : removalsKey([...ops, ...kept]), closer && !pair && shownUrl !== null);
  const sharpPath = plain || removed.patches ? source : null;
  const sharpPatches = plain ? NO_PATCHES : (removed.patches ?? NO_PATCHES);
  // the result can be looked at closely too (R1-24)
  const resultZoom = useZoomPan({ aspect, naturalWidth: full?.width ?? natural, enabled: !!pair, resetKey: pair?.after ?? '' });
  const resultCloser = useZoomedIn(resultZoom.store);
  const tried = [...ops, ...kept, ...(hist.now.op ? [hist.now.op] : [])];
  const result = useFullPatches('erase.preview', { source, removals: tried }, pair && hist.now.op ? removalsKey(tried) : null, resultCloser);

  // how long the result of the photo's removals has been loading (a high quality one no longer in the cache is made again: minutes)
  const [loadingFor, setLoadingFor] = useState(0);
  useEffect(() => {
    if (opened.status !== 'loading') {
      return;
    }
    const start = Date.now();
    const timer = setInterval(() => setLoadingFor((Date.now() - start) / 1000), 1000);
    return () => clearInterval(timer);
  }, [opened.status]);
  useEffect(() => {
    if (active.length === 0) {
      return;
    }
    let alive = true;
    rpc<{ before: string; after: string }>('erase.preview', { source, removals: ops })
      .promise.then((r) => alive && setOpened({ status: 'ready', after: r.after }))
      .catch((e: unknown) => {
        if (alive) {
          // the original is shown, and the person is told why
          setOpened({ status: 'failed' });
          setError(friendlyError(e));
        }
      });
    return () => {
      alive = false;
    };
  }, [source]); // eslint-disable-line react-hooks/exhaustive-deps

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

  /** Asks the server for the mask of a selection, made on the picture the person sees (the photo without the removals kept). */
  const ask = useCallback(
    async (next: Selection, chained: EraseOp[]): Promise<void> => {
      const mine = ++ticket.current;
      setVariants([]);
      setError(null);
      if (isEmptySelection(next)) {
        setBusy(null);
        return;
      }
      setBusy('select');
      try {
        // always on the picture the person sees: the photo without its removals and the ones kept in this dialog
        const removals = ops.length > 0 || chained.length > 0 ? [...ops, ...chained] : undefined;
        const r = await rpc<SelectReply>('erase.select', { source, points: next.points, box: next.box, strokes: next.strokes, people: next.people ?? [], removals }).promise;
        if (mine === ticket.current) {
          setHist((h) => patchNow(h, { reply: r }));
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
    [source, ops],
  );
  const change = (next: Selection): void => {
    // whole people need a wider margin (hair, shoes, the soft edge): unless the margin was set by hand
    if ((next.people ?? []).length > 0 && !touchedGrow.current) {
      setGrow((g) => Math.max(g, PEOPLE_GROW));
    }
    setHist((h) => withSelection(h, next));
    void ask(next, kept);
  };
  /** Undo and redo go back to a step as it was; a selection whose answer never came is asked again. */
  const travel = (h: History): void => {
    ticket.current += 1;
    setBusy(null);
    setVariants([]);
    setError(null);
    setHist(h);
    if (!h.now.reply && !isEmptySelection(h.now.sel)) {
      void ask(h.now.sel, chainOps(h.now));
    }
  };
  const undoStep = (): void => travel(undo(hist));
  const redoStep = (): void => travel(redo(hist));

  const at = (e: React.PointerEvent): { x: number; y: number } => {
    const box = picture.current?.getBoundingClientRect();
    return box ? { x: clamp01((e.clientX - box.left) / box.width), y: clamp01((e.clientY - box.top) / box.height) } : { x: 0, y: 0 };
  };
  const onDown = (e: React.PointerEvent): void => {
    // nothing is chosen on a picture that is not there yet (the result of the photo's removals can take minutes in high quality: R2-10)
    if (busy === 'fill' || e.button === 1 || !shownUrl) {
      return;
    }
    e.currentTarget.setPointerCapture(e.pointerId);
    const p = at(e);
    const rub = mode === 'rub' || (mode === 'pick' && (e.button === 2 || e.altKey));
    gesture.current = { x: e.clientX, y: e.clientY, moved: false, rub, stroke: [[p.x, p.y]] };
    if (mode !== 'pick' && mode !== 'people') {
      setPainting(true);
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
      line.current?.setAttribute('points', strokePoints(g.stroke));
    }
  };
  const onUp = (e: React.PointerEvent): void => {
    const g = gesture.current;
    gesture.current = null;
    setPainting(false);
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
      // a box marked by hand has no outline: a click on it takes it out too (R1-23)
      const target = person ?? (g.moved ? null : handPersonAt(sel.people ?? [], people, p.x, p.y));
      if (target) {
        change({ ...sel, people: togglePerson(sel.people ?? [], target) });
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
    const mine = ++ticket.current;
    setBusy('fill');
    setError(null);
    setFillFailed(false);
    setFraction(0);
    try {
      let next: RestorePair | null = null;
      // the removal as it makes this result: kept with it, so «Aplicar» saves what was seen (R1-10)
      let made: EraseOp | null = null;
      if (quality === 'high' && info?.high) {
        const op = buildOp(sel, reply, grow, 'high', 0);
        const call = rpc<{ before: string; variants: Variant[] }>('erase.variants', { source, removals: [...ops, ...kept, op], opId: op.id, count: 3 }, (p) => setFraction(p.done / Math.max(1, p.total)));
        running.current = call;
        const r = await call.promise;
        const first = r.variants[0];
        if (first) {
          setVariants(r.variants);
          setSeed(first.seed);
          next = { before: r.before, after: first.after, faces: 0, seconds: r.variants.reduce((s, v) => s + v.seconds, 0) };
          made = { ...op, seed: first.seed };
        }
      } else {
        const op = buildOp(sel, reply, grow);
        const r = await rpc<{ before: string; after: string; seconds: number }>('erase.preview', { source, removals: [...ops, ...kept, op] }).promise;
        next = { before: r.before, after: r.after, faces: 0, seconds: r.seconds };
        made = op;
      }
      if (next && mine === ticket.current) {
        const shown = next;
        const op = made;
        setHist((h) => patchNow(h, { pair: shown, op }));
      }
    } catch (e) {
      if (!isCancelled(e) && mine === ticket.current) {
        setError(friendlyError(e));
        setFillFailed(true);
      }
    } finally {
      running.current = null;
      if (mine === ticket.current) {
        setBusy(null);
      }
    }
  };
  const pickVariant = (v: Variant): void => {
    setSeed(v.seed);
    setHist((h) => (h.now.pair ? patchNow(h, { pair: { ...h.now.pair, after: v.after }, op: h.now.op ? { ...h.now.op, seed: v.seed } : h.now.op }) : h));
  };
  const keepGoing = (): void => {
    if (!hist.now.op || !pair) {
      return;
    }
    ticket.current += 1;
    setVariants([]);
    setError(null);
    setFillFailed(false);
    touchedQuality.current = false;
    setHist((h) => keepRemoving(h, EMPTY));
  };

  const hasSelection = (reply?.coverage ?? 0) > 0;
  const hasSelectionNow = hasSelection;
  const canApply = !!pair || kept.length > 0;
  const toApply = opsToApply(hist.now);
  // a selection on screen that was not removed: «Aplicar» leaves it out and says so (R1-9)
  const pending = canApply && pendingSelection(hist.now, hasSelection);
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={t('tools.erase.eraseObjects')} description={t('tools.erase.description')} className="w-[min(1280px,calc(100vw-48px))] p-6" data-testid="erase-editor">
        <div className="flex flex-col gap-3">
          <p className="text-sm text-muted-foreground" data-testid="erase-hint">
            {mode === 'pick' ? t('tools.erase.hintPick') : mode === 'people' ? t('tools.erase.hintPeople') : mode === 'brush' ? t('tools.erase.hintBrush') : t('tools.erase.hintRub')} {pair ? null : t('tools.erase.hintPan')}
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
            <div className="mx-auto w-full space-y-1.5" style={{ maxWidth: `calc(min(62vh, 680px) * ${Math.min(2.2, Math.max(0.5, aspect))})` }}>
              <div ref={resultZoom.viewportRef} className={'group/zoom relative overflow-hidden rounded-xl data-[pan=grabbing]:cursor-grabbing data-[pan=space]:cursor-grab'} data-testid="erase-result-viewport">
                <div ref={resultZoom.contentRef} data-zoom-box="" style={{ transformOrigin: 'center' }}>
                  <BeforeAfter before={pair.before} after={pair.after} afterLabel={t('tools.erase.withoutObject')} beforeLayer={<TiledPicture path={source} zoom={resultZoom.store} />} afterLayer={<TiledPicture path={result.patches ? source : null} patches={result.patches ?? NO_PATCHES} zoom={resultZoom.store} nudge={resultZoom.nudge} onWaiting={setSharpening} />} />
                </div>
                <SharpeningNote active={sharpening || result.waiting} className="absolute bottom-3 left-3" />
                <ZoomBar zoom={resultZoom} className="absolute bottom-3 right-3" />
              </div>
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
            <div ref={zoom.viewportRef} className={'group/zoom relative h-[min(64vh,720px)] overflow-hidden rounded-xl bg-black ring-1 ring-border data-[pan=grabbing]:cursor-grabbing data-[pan=space]:cursor-grab'} data-testid="erase-viewport">
              <div
                ref={setPicture}
                className={cn('touch-none select-none group-data-[pan=grabbing]/zoom:cursor-grabbing group-data-[pan=space]/zoom:cursor-grab', mode === 'people' && hover >= 0 ? 'cursor-pointer' : 'cursor-crosshair')}
                style={zoom.boxStyle}
                onPointerDown={onDown}
                onPointerMove={onMove}
                onPointerUp={onUp}
                onPointerCancel={() => (gesture.current = null)}
                onPointerLeave={() => setHover(-1)}
                onContextMenu={(e) => e.preventDefault()}
                data-testid="erase-stage"
              >
                {/* the size of the picture tells that it has arrived */}
                {shownUrl && natural > 0 ? null : <PictureWait testId="erase-loading" text={opened.status === 'loading' ? t('tools.erase.loadingResult', { seconds: secondsText(loadingFor) }) : t('tools.erase.loading')} />}
                {shownUrl ? (
                  <img
                    src={shownUrl}
                    alt={t('tools.erase.photoAlt')}
                    draggable={false}
                    className="size-full"
                    onLoad={(e) => {
                      setPictureAspect(e.currentTarget.naturalWidth / Math.max(1, e.currentTarget.naturalHeight));
                      setNatural(e.currentTarget.naturalWidth);
                    }}
                  />
                ) : null}
                {/* the pixels of the photo itself, over the reduced picture (not while that picture has objects removed whose full pixels are not here) */}
                <TiledPicture path={sharpPath} patches={sharpPatches} zoom={zoom.store} nudge={zoom.nudge} onWaiting={setSharpening} />
                {reply ? <img src={reply.overlay} alt="" draggable={false} className="pointer-events-none absolute inset-0 size-full" style={{ imageRendering: 'auto' }} data-testid="erase-overlay" /> : null}
                {mode === 'people' && (people.length > 0 || (sel.people ?? []).length > 0) ? <PeopleLayer people={people} chosen={sel.people ?? []} hover={hover} /> : null}
                {sel.points.map((p, i) => (
                  <span key={i} className={`pointer-events-none absolute size-3 -translate-x-1/2 -translate-y-1/2 rounded-full ring-2 ring-white ${p.add === false ? 'bg-destructive' : 'bg-accent'}`} style={{ left: `${p.x * 100}%`, top: `${p.y * 100}%`, scale: 'calc(1 / var(--zoom, 1))' }} />
                ))}
                {drawing ? <span className="pointer-events-none absolute border-2 border-dashed border-white" style={{ left: `${Math.min(drawing.x0, drawing.x) * 100}%`, top: `${Math.min(drawing.y0, drawing.y) * 100}%`, width: `${Math.abs(drawing.x - drawing.x0) * 100}%`, height: `${Math.abs(drawing.y - drawing.y0) * 100}%` }} /> : null}
                {painting ? (
                  <svg className="pointer-events-none absolute inset-0 size-full" viewBox="0 0 1 1" preserveAspectRatio="none">
                    <polyline ref={startLine} fill="none" stroke={mode === 'brush' ? 'rgba(255,45,85,0.6)' : 'rgba(255,255,255,0.6)'} strokeWidth={radius * 2} strokeLinecap="round" strokeLinejoin="round" />
                  </svg>
                ) : null}
              </div>
              {telling && busy ? (
                <span role="status" className="absolute left-3 top-3 flex items-center gap-2 rounded-full bg-black/70 px-3 py-1 text-xs text-white" data-testid="erase-progress">
                  <Spinner className="size-3.5" /> {busy === 'fill' ? (quality === 'high' ? t('tools.erase.removingHigh', { percent: percentText(fraction) }) : t('tools.erase.removing')) : t('tools.erase.finding')} {secondsText(elapsed)}
                </span>
              ) : null}
              {mode === 'people' && found.status === 'finding' && !busy && shownUrl ? (
                <span role="status" className="absolute left-3 top-3 flex items-center gap-2 rounded-full bg-black/70 px-3 py-1 text-xs text-white" data-testid="erase-people-finding">
                  <Spinner className="size-3.5" /> {t('tools.erase.findingPeople')}
                </span>
              ) : null}
              <SharpeningNote active={(sharpening || removed.waiting) && !busy} className="absolute bottom-3 left-3" />
              <ZoomBar zoom={zoom} className="absolute bottom-3 right-3" />
            </div>
          )}

          {kept.length > 0 ? (
            <p className="text-xs text-muted-foreground" data-testid="erase-chained">
              {t('tools.erase.chained', { count: kept.length })}
            </p>
          ) : null}
          {pending ? (
            <p className="text-xs text-muted-foreground" data-testid="erase-pending">
              {t('tools.erase.pendingNotApplied')}
            </p>
          ) : null}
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
                  <Slider aria-label={t('tools.erase.brushSize')} min={0.0005} max={0.05} step={0.0005} value={[radius]} onValueChange={([v]) => v !== undefined && setRadius(v)} />
                </div>
              ) : null}
              <div className="ml-auto grid w-64 grid-cols-[4rem_1fr_2rem] items-center gap-2">
                <span className="text-sm text-muted-foreground">{t('tools.erase.margin')}</span>
                <Slider
                  aria-label={t('tools.erase.marginLabel')}
                  min={0}
                  max={24}
                  step={1}
                  value={[grow]}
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
            <Button variant="secondary" className="h-9 px-3" onClick={undoStep} disabled={hist.past.length === 0 || busy === 'fill'} data-testid="erase-undo">
              <Undo2 /> {t('common.undo')}
            </Button>
            <Button variant="secondary" className="h-9 px-3" onClick={redoStep} disabled={hist.future.length === 0 || busy === 'fill'} data-testid="erase-redo">
              <Redo2 /> {t('common.redo')}
            </Button>
            <Button variant="ghost" className="h-9 px-3" onClick={() => change(EMPTY)} disabled={!!pair || (!hasSelection && sel.strokes.length === 0 && (sel.people ?? []).length === 0)}>
              {t('tools.erase.startAgain')}
            </Button>
            {pair ? (
              <Button variant="ghost" className="h-9 px-3" onClick={() => setHist((h) => record(h, { ...h.now, pair: null, op: null }))} data-testid="erase-back">
                <MousePointerClick /> {t('tools.erase.backToSelection')}
              </Button>
            ) : null}
            {pair ? (
              <Tip label={t('tools.erase.keepRemovingTip')}>
                <Button variant="secondary" className="h-9 px-3" onClick={keepGoing} disabled={busy !== null} data-testid="erase-keep">
                  <ListPlus /> {t('tools.erase.keepRemoving')}
                </Button>
              </Tip>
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
                {busy === 'fill' ? <Spinner /> : <Paintbrush />} {t('tools.erase.remove')}
              </Button>
            ) : null}
            {canApply ? (
              <Button
                className="h-9"
                variant={pair ? 'primary' : 'secondary'}
                disabled={busy === 'fill'}
                onClick={() => {
                  onDone(toApply);
                  onClose();
                }}
                data-testid="erase-apply"
              >
                {toApply.length > 1 ? t('tools.erase.applyCount', { count: toApply.length }) : t('tools.erase.apply')}
              </Button>
            ) : null}
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}
