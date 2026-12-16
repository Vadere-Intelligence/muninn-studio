import { Bandage, Minus, Plus, Redo2, Trash2, Undo2 } from 'lucide-react';
import type { PortraitRetouch, SpotOp } from 'muninn-renderer';
import * as React from 'react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Spinner } from '@/components/ui/spinner';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { Switch } from '@/components/ui/switch';
import { Tip } from '@/components/ui/tooltip';
import { SharpeningNote } from '@/components/photo/SharpeningNote';
import { aspectOf, TiledPicture, usePhotoInfo, useZoomStoreOf } from '@/components/photo/TiledPicture';
import { friendlyError } from '@/lib/errors';
import { meanwhile, useFullPatches } from '@/lib/fullPatches';
import { useT } from '@/lib/i18n';
import { thumbnail } from '@/lib/media';
import { alignedSource, addSpot, DEFAULT_FEATHER, DEFAULT_RADIUS, effectiveAmounts, isFaceSelected, makeSpot, MAX_RADIUS, MIN_RADIUS, offsetBetween, portraitPatch, toggleFaceChoice, type Point, type SpotKind } from '@/lib/retouch';
import { fileUrl, isCancelled, rpc, type CallHandle } from '@/lib/rpc';
import { cn } from '@/lib/utils';
import { ModelOffer } from '@/components/ModelOffer';
import { useSlow } from '@/lib/slow';
import { oneToOneScale, zoomPercent } from '@/lib/zoomPan';
import type { PhotoPatch } from '@/player/PictureTiles';
import { WorkingNote } from '@/components/WorkingNote';
import { PictureWait } from '@/components/inspector/PictureWait';
import { useModelsRevision } from '@/lib/modelFeatures';

export interface RetouchInfo {
  spots: boolean;
  portrait: boolean;
  lama: boolean;
}

interface FacesReply {
  available: boolean;
  faces: { index: number; x: number; y: number; w: number; h: number }[];
}

interface PreviewReply {
  before: string;
  after: string;
  seconds: number;
}

function Row({ label, shown, children }: { label: string; shown: string; children: React.ReactNode }): React.JSX.Element {
  return (
    <div className="grid grid-cols-[5.5rem_1fr_2.75rem] items-center gap-2">
      <span className="truncate text-sm text-muted-foreground">{label}</span>
      {children}
      <span className="text-right text-xs tabular">{shown}</span>
    </div>
  );
}

/**
 * «Retoque»: portrait retouching (a switch with an amount and, tucked away, a slider for each tool and the choice of faces) and the healing and
 * clone brush, which opens in its own big window.
 */
export function RetouchPanel({
  source,
  aspect,
  spots,
  portrait,
  erase,
  onSpots,
  onPortrait,
  output,
}: {
  source: string;
  /** Width over height of the photo, so its place is kept while it loads. */
  aspect?: number;
  /** The film's picture size: the before / after is made at the size the export uses for it. */
  output?: { width: number; height: number };
  spots: SpotOp[];
  portrait: PortraitRetouch | null;
  erase: unknown[];
  onSpots: (spots: SpotOp[] | null) => void;
  onPortrait: (portrait: PortraitRetouch | null) => void;
}): React.JSX.Element {
  const { t, f } = useT();
  const [info, setInfo] = useState<RetouchInfo | null>(null);
  const [faces, setFaces] = useState<FacesReply | null>(null);
  const [facesFailed, setFacesFailed] = useState(false);
  const [open, setOpen] = useState(false);
  const [live, setLive] = useState<PortraitRetouch | null>(portrait);
  const [more, setMore] = useState(false);
  useEffect(() => setLive(portrait), [portrait]);
  const models = useModelsRevision();
  useEffect(() => {
    let alive = true;
    void rpc<RetouchInfo>('retouch.info', {}).promise.then((i) => alive && setInfo(i)).catch(() => alive && setInfo({ spots: false, portrait: false, lama: false }));
    return () => {
      alive = false;
    };
  }, [models]);
  const portraitOn = portrait?.enabled === true;
  useEffect(() => {
    if (!portraitOn || !info?.portrait) {
      return;
    }
    let alive = true;
    setFacesFailed(false);
    void rpc<FacesReply>('retouch.faces', { source }).promise.then((r) => alive && setFaces(r)).catch(() => alive && setFacesFailed(true));
    return () => {
      alive = false;
    };
  }, [portraitOn, info?.portrait, source]);

  const findingFaces = useSlow(portraitOn && info?.portrait === true && faces === null && !facesFailed);
  const shownPortrait = live ?? portrait;
  const master = shownPortrait?.amount ?? 0.6;
  const share = (k: 'skin' | 'eyes' | 'teeth'): number => shownPortrait?.[k] ?? 1;
  const setLiveField = (patch: Partial<PortraitRetouch>): void => setLive(portraitPatch(shownPortrait ?? { enabled: true }, patch));
  const commitField = (patch: Partial<PortraitRetouch>): void => onPortrait(portraitPatch(portrait ?? { enabled: true }, patch));
  const amounts = effectiveAmounts(shownPortrait);
  const pct = (v: number): string => f.percent(Math.round(v * 100) / 100, 0);

  return (
    <div className="space-y-4" data-testid="retouch-panel">
      <div className="space-y-3" data-testid="portrait-panel">
        <label className="flex items-center justify-between gap-3">
          <span className="min-w-0">
            <span className="block text-sm font-medium leading-tight">{t('tools.retouch.portrait')}</span>
            <span className="block text-xs text-muted-foreground">{t('tools.retouch.portraitHint')}</span>
          </span>
          {/* off until it is known that the model is there: for a moment it could be turned on without it */}
          <Switch checked={portraitOn} disabled={info?.portrait !== true} onCheckedChange={(on) => onPortrait(portraitPatch(portrait ?? null, { enabled: on }))} aria-label={t('tools.retouch.portrait')} data-testid="portrait-switch" />
        </label>
        {info?.portrait === false ? <ModelOffer pack="faces" className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
        {portraitOn ? (
          <>
            <Row label={t('tools.retouch.amount')} shown={pct(master)}>
              <Slider aria-label={t('tools.retouch.amount')} min={0} max={1} step={0.02} value={[master]} onValueChange={([v]) => v !== undefined && setLiveField({ amount: v })} onValueCommit={([v]) => v !== undefined && commitField({ amount: v })} />
            </Row>
            {findingFaces ? <WorkingNote text={t('tools.faceBlur.searching')} /> : null}
            {faces && faces.faces.length === 0 ? <p className="text-xs text-muted-foreground">{t('tools.retouch.noFaces')}</p> : null}
            <button type="button" className="text-xs font-medium text-accent-text hover:underline" aria-expanded={more} onClick={() => setMore((m) => !m)} data-testid="portrait-more">
              {more ? t('tools.retouch.lessOptions') : t('tools.retouch.moreOptions')}
            </button>
            {more ? (
              <div className="space-y-3" data-testid="portrait-advanced">
                {(['skin', 'eyes', 'teeth'] as const).map((k) => (
                  <Row key={k} label={t(`tools.retouch.${k}`)} shown={pct(amounts[k])}>
                    <Slider aria-label={t(`tools.retouch.${k}`)} min={0} max={1} step={0.02} value={[share(k)]} onValueChange={([v]) => v !== undefined && setLiveField({ [k]: v })} onValueCommit={([v]) => v !== undefined && commitField({ [k]: v })} />
                  </Row>
                ))}
                {faces && faces.faces.length > 1 ? (
                  <div className="space-y-1.5" data-testid="portrait-faces">
                    <p className="text-xs text-muted-foreground">{t('tools.retouch.facesHint')}</p>
                    <div className="flex flex-wrap gap-1.5">
                      {faces.faces.map((face) => {
                        const on = isFaceSelected(portrait, face);
                        return (
                          <button
                            key={face.index}
                            type="button"
                            aria-pressed={on}
                            onClick={() => onPortrait(portraitPatch(portrait ?? { enabled: true }, toggleFaceChoice(portrait, faces.faces, face)))}
                            className={cn('h-8 rounded-full px-3 text-xs font-medium transition-colors', on ? 'bg-accent text-accent-foreground' : 'bg-raised text-muted-foreground hover:text-foreground')}
                          >
                            {t('tools.retouch.face', { n: face.index + 1 })}
                          </button>
                        );
                      })}
                    </div>
                  </div>
                ) : null}
              </div>
            ) : null}
          </>
        ) : null}
      </div>

      <div className="space-y-2.5 border-t border-border pt-3" data-testid="spot-panel">
        <div>
          <p className="text-sm font-medium leading-tight">{t('tools.retouch.spots')}</p>
          <p className="text-xs text-muted-foreground">{t('tools.retouch.spotsHint')}</p>
        </div>
        <p className="text-xs tabular text-muted-foreground" data-testid="spot-count">
          {spots.length === 0 ? t('tools.retouch.noStrokes') : t('tools.retouch.strokes', { count: spots.length })}
        </p>
        <div className="flex flex-wrap gap-2">
          <Button variant="secondary" className="h-9" onClick={() => setOpen(true)} data-testid="spot-open">
            <Bandage /> {spots.length > 0 ? t('tools.retouch.openAgain') : t('tools.retouch.open')}
          </Button>
          {spots.length > 0 ? (
            <Button variant="ghost" className="h-9" onClick={() => onSpots(null)}>
              <Trash2 /> {t('tools.retouch.clearAll')}
            </Button>
          ) : null}
        </div>
      </div>
      {open ? <SpotDialog source={source} photoAspect={aspect} output={output} initial={spots} portrait={portrait} erase={erase} onClose={() => setOpen(false)} onDone={(next) => onSpots(next.length > 0 ? next : null)} /> : null}
    </div>
  );
}

const MIN_ZOOM = 1;
const MAX_ZOOM = 16;
const NO_PATCHES: PhotoPatch[] = [];
const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));

function SpotDialog({ source, photoAspect = 1.5, output, initial, portrait, erase, onClose, onDone }: { source: string; photoAspect?: number; output?: { width: number; height: number }; initial: SpotOp[]; portrait: PortraitRetouch | null; erase: unknown[]; onClose: () => void; onDone: (spots: SpotOp[]) => void }): React.JSX.Element {
  const { t, f } = useT();
  const [spots, setSpots] = useState<SpotOp[]>(initial);
  const [past, setPast] = useState<SpotOp[][]>([]);
  const [future, setFuture] = useState<SpotOp[][]>([]);
  const [tool, setTool] = useState<SpotKind | 'move'>('heal');
  const [radius, setRadius] = useState(DEFAULT_RADIUS);
  const [feather, setFeather] = useState(DEFAULT_FEATHER);
  const [opacity, setOpacity] = useState(1);
  const [src, setSrc] = useState<Point | null>(null);
  const [offset, setOffset] = useState<Point | null>(null);
  const [url, setUrl] = useState<string | null>(null);
  const [afterUrl, setAfterUrl] = useState<string | null>(null);
  const full = usePhotoInfo(source);
  const [pictureAspect, setPictureAspect] = useState(photoAspect);
  const aspect = aspectOf(full, pictureAspect);
  const [loaded, setLoaded] = useState(false);
  const [original, setOriginal] = useState(false);
  const [busy, setBusy] = useState(false);
  const telling = useSlow(busy);
  const [sharpening, setSharpening] = useState(false);
  /** The strokes that `afterUrl` shows. */
  const [drawn, setDrawn] = useState<{ spots: SpotOp[]; after: string } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [zoom, setZoom] = useState(1);
  const [pan, setPan] = useState({ x: 0, y: 0 });
  const [box, setBox] = useState({ w: 0, h: 0 });
  const [hover, setHover] = useState<Point | null>(null);
  const [draft, setDraft] = useState<Point[] | null>(null);
  const [spaceDown, setSpaceDown] = useState(false);
  const [hint, setHint] = useState<string | null>(null);
  const stage = useRef<HTMLDivElement>(null);
  const picture = useRef<HTMLDivElement>(null);
  const gesture = useRef<{ kind: 'paint' | 'pan'; x: number; y: number; px: number; py: number; points: Point[] } | null>(null);
  const running = useRef<CallHandle<unknown> | null>(null);

  useEffect(() => {
    let alive = true;
    void thumbnail(source, 2400).then((p) => alive && setUrl(fileUrl(p)));
    return () => {
      alive = false;
    };
  }, [source]);
  useEffect(() => {
    const el = stage.current;
    if (!el) {
      return;
    }
    const measure = (): void => setBox({ w: el.clientWidth, h: el.clientHeight });
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(el);
    return () => observer.disconnect();
  }, [url]);
  useEffect(() => {
    const down = (e: KeyboardEvent): void => {
      if (e.code === 'Space' && !(e.target instanceof HTMLInputElement)) {
        e.preventDefault();
        setSpaceDown(true);
      }
    };
    const up = (e: KeyboardEvent): void => {
      if (e.code === 'Space') {
        setSpaceDown(false);
      }
    };
    window.addEventListener('keydown', down);
    window.addEventListener('keyup', up);
    return () => {
      window.removeEventListener('keydown', down);
      window.removeEventListener('keyup', up);
    };
  }, []);

  // The preview: the very same photo, steps and caches the export uses, redrawn a moment after the last change.
  useEffect(() => {
    if (spots.length === 0 && !portrait?.enabled) {
      setAfterUrl(null);
      setDrawn(null);
      setBusy(false);
      return;
    }
    let alive = true;
    const timer = setTimeout(() => {
      running.current?.cancel();
      setBusy(true);
      setError(null);
      const call = rpc<PreviewReply>('retouch.preview', { source, spots, portrait, erase, output });
      running.current = call;
      void call.promise
        .then((r) => {
          if (alive) {
            setAfterUrl(fileUrl(r.after));
            setDrawn({ spots, after: r.after });
          }
        })
        .catch((e: unknown) => {
          if (alive && !isCancelled(e)) {
            setError(friendlyError(e));
          }
        })
        .finally(() => {
          if (alive) {
            setBusy(false);
          }
        });
    }, 250);
    return () => {
      alive = false;
      clearTimeout(timer);
    };
  }, [spots, portrait, erase, source, output?.width, output?.height]);
  useEffect(
    () => () => {
      running.current?.cancel();
    },
    [],
  );

  const fitW = Math.min(box.w, box.h * aspect);
  const fitH = fitW / aspect;
  const dpr = window.devicePixelRatio || 1;
  // «100 %»: one pixel of the photo on one of the screen; a few times more to place a point
  const actual = full ? oneToOneScale(full.width, fitW, dpr) : 1;
  const maxZoom = Math.max(MAX_ZOOM, actual * 4);
  const store = useZoomStoreOf({ view: { scale: zoom, x: pan.x, y: pan.y }, viewport: box, fitted: { w: fitW, h: fitH } });
  const nudge = useCallback((dx: number, dy: number) => setPan((p) => ({ x: p.x + dx, y: p.y + dy })), []);
  // the pixels of the photo with the strokes on them: the last ones that came and, while the next are made, the reduced result where a stroke changed
  const result = useFullPatches('retouch.preview', { source, spots: drawn?.spots ?? [], portrait, erase, output }, drawn ? drawn.after : null, zoom > 1.01);
  const lastFull = useRef<{ patches: readonly PhotoPatch[]; spots: SpotOp[] }>({ patches: NO_PATCHES, spots: [] });
  const touched = portrait?.enabled || erase.length > 0;
  if (drawn && result.patches) {
    lastFull.current = { patches: result.patches, spots: drawn.spots };
  } else if (!drawn) {
    lastFull.current = { patches: NO_PATCHES, spots: [] };
  }
  const patches = useMemo(() => (!drawn ? NO_PATCHES : (result.patches ?? (touched && lastFull.current.patches.length === 0 ? null : meanwhile(lastFull.current, drawn.spots, drawn.after, aspect)))), [drawn, result.patches, touched, aspect]);
  const brush = { kind: (tool === 'move' ? 'heal' : tool) as SpotKind, radius, feather, opacity };

  const change = useCallback(
    (next: SpotOp[]) => {
      setPast((p) => [...p, spots]);
      setFuture([]);
      setSpots(next);
    },
    [spots],
  );
  const undo = (): void => {
    const last = past[past.length - 1];
    if (last) {
      setFuture((x) => [spots, ...x]);
      setPast((p) => p.slice(0, -1));
      setSpots(last);
    }
  };
  const redo = (): void => {
    const next = future[0];
    if (next) {
      setPast((p) => [...p, spots]);
      setFuture((x) => x.slice(1));
      setSpots(next);
    }
  };
  useEffect(() => {
    const key = (e: KeyboardEvent): void => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'z' && !(e.target instanceof HTMLInputElement)) {
        e.preventDefault();
        if (e.shiftKey) {
          redo();
        } else {
          undo();
        }
      }
    };
    window.addEventListener('keydown', key);
    return () => window.removeEventListener('keydown', key);
  });

  const limit = useCallback((z: number, p: { x: number; y: number }): { x: number; y: number } => {
    const b = stage.current?.getBoundingClientRect();
    if (!b) {
      return p;
    }
    const slackX = (b.width * (z - 1)) / 2;
    const slackY = (b.height * (z - 1)) / 2;
    return { x: clamp(p.x, -slackX, slackX), y: clamp(p.y, -slackY, slackY) };
  }, []);
  const zoomTo = (z: number, at?: { x: number; y: number }): void => {
    const next = clamp(z, MIN_ZOOM, maxZoom);
    const b = stage.current?.getBoundingClientRect();
    let target = pan;
    if (b && at) {
      const cx = at.x - (b.left + b.width / 2);
      const cy = at.y - (b.top + b.height / 2);
      const k = next / zoom;
      target = { x: cx - (cx - pan.x) * k, y: cy - (cy - pan.y) * k };
    }
    setZoom(next);
    setPan(next === 1 ? { x: 0, y: 0 } : limit(next, target));
  };
  useEffect(() => {
    const el = stage.current;
    if (!el) {
      return;
    }
    const wheel = (e: WheelEvent): void => {
      e.preventDefault();
      zoomTo(zoom * Math.exp(-e.deltaY * 0.0018), { x: e.clientX, y: e.clientY });
    };
    el.addEventListener('wheel', wheel, { passive: false });
    return () => el.removeEventListener('wheel', wheel);
  });

  const toPicture = (e: { clientX: number; clientY: number }): Point | null => {
    const b = picture.current?.getBoundingClientRect();
    if (!b || b.width === 0) {
      return null;
    }
    return { x: (e.clientX - b.left) / b.width, y: (e.clientY - b.top) / b.height };
  };
  const inside = (p: Point): boolean => p.x >= 0 && p.y >= 0 && p.x <= 1 && p.y <= 1;

  const onDown = (e: React.PointerEvent): void => {
    e.currentTarget.setPointerCapture(e.pointerId);
    const p = toPicture(e);
    const panning = tool === 'move' || spaceDown || e.button === 1;
    if (panning) {
      gesture.current = { kind: 'pan', x: e.clientX, y: e.clientY, px: pan.x, py: pan.y, points: [] };
      return;
    }
    if (!p || !inside(p)) {
      return;
    }
    if (e.altKey) {
      // Alt-click chooses where the copy comes from.
      setSrc(p);
      setOffset(null);
      setHint(t('tools.retouch.sourceSet'));
      return;
    }
    if (tool === 'clone' && !src) {
      setHint(t('tools.retouch.needSource'));
      return;
    }
    setHint(null);
    gesture.current = { kind: 'paint', x: e.clientX, y: e.clientY, px: 0, py: 0, points: [p] };
    setDraft([p]);
  };
  const onMove = (e: React.PointerEvent): void => {
    const p = toPicture(e);
    setHover(p && inside(p) ? p : null);
    const g = gesture.current;
    if (!g) {
      return;
    }
    if (g.kind === 'pan') {
      if (zoom > 1) {
        setPan(limit(zoom, { x: g.px + e.clientX - g.x, y: g.py + e.clientY - g.y }));
      }
      return;
    }
    if (p) {
      g.points.push({ x: clamp(p.x, 0, 1), y: clamp(p.y, 0, 1) });
      setDraft([...g.points]);
    }
  };
  const onUp = (): void => {
    const g = gesture.current;
    gesture.current = null;
    setDraft(null);
    if (!g || g.kind !== 'paint' || g.points.length === 0) {
      return;
    }
    const first = g.points[0]!;
    let from: Point | null = null;
    if (tool === 'clone') {
      from = offset ? alignedSource(first, offset) : src;
      if (!offset && src) {
        setOffset(offsetBetween(first, src));
      }
    } else if (src) {
      from = offset ? alignedSource(first, offset) : src;
      if (!offset) {
        setOffset(offsetBetween(first, src));
      }
    }
    const spot = makeSpot(brush, g.points, from, aspect);
    const next = spot ? addSpot(spots, spot) : null;
    if (next) {
      change(next);
    } else if (spot) {
      setHint(t('tools.retouch.tooMany'));
    }
  };

  const radiusPct = f.number(Math.round(radius * 1000) / 10, 1);
  const ring = hover && tool !== 'move' ? hover : null;
  const shown = original || !afterUrl ? url : afterUrl;
  const sourceDot = src && tool !== 'move' ? (offset && hover ? alignedSource(hover, offset) : src) : null;

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={t('tools.retouch.dialogTitle')} description={t('tools.retouch.dialogDescription')} className="w-[min(1000px,calc(100vw-48px))] p-6" data-testid="spot-editor">
        <div className="flex flex-col gap-3">
          <div className="flex flex-wrap items-center gap-3">
            <Segmented<SpotKind | 'move'>
              label={t('tools.retouch.tool')}
              value={tool}
              onChange={setTool}
              options={[
                { value: 'heal', label: t('tools.retouch.heal') },
                { value: 'clone', label: t('tools.retouch.clone') },
                { value: 'move', label: t('tools.retouch.move') },
              ]}
            />
            <p className="min-w-0 flex-1 text-xs text-muted-foreground" data-testid="spot-hint">
              {hint ?? (tool === 'clone' ? (src ? t('tools.retouch.cloneReady') : t('tools.retouch.cloneHint')) : tool === 'heal' ? t('tools.retouch.healHint') : t('tools.retouch.moveHint'))}
            </p>
          </div>

          <div
            ref={stage}
            className="relative h-[min(54vh,540px)] touch-none select-none overflow-hidden rounded-xl bg-black ring-1 ring-border"
            style={{ cursor: tool === 'move' || spaceDown ? (gesture.current ? 'grabbing' : 'grab') : 'none' }}
            onPointerDown={onDown}
            onPointerMove={onMove}
            onPointerUp={onUp}
            onPointerCancel={() => {
              gesture.current = null;
              setDraft(null);
            }}
            onPointerLeave={() => setHover(null)}
            data-testid="spot-stage"
          >
            <div className="absolute inset-0">
              <div ref={picture} className="absolute" style={{ left: Math.round((box.w - fitW) / 2), top: Math.round((box.h - fitH) / 2), width: fitW, height: fitH, transform: `translate(${pan.x}px, ${pan.y}px) scale(${zoom})`, transformOrigin: 'center' }}>
                {shown ? <img src={shown} alt={t('tools.redEye.photoAlt')} draggable={false} className="size-full" onLoad={(e) => (setLoaded(true), setPictureAspect(e.currentTarget.naturalWidth / Math.max(1, e.currentTarget.naturalHeight)))} data-testid="spot-image" /> : null}
                <TiledPicture path={original || patches ? source : null} patches={original ? NO_PATCHES : (patches ?? NO_PATCHES)} zoom={store} nudge={nudge} onWaiting={setSharpening} />
                {loaded ? null : <PictureWait text={t('tools.redEye.loading')} />}
                {ring ? (
                  <span
                    className="pointer-events-none absolute -translate-x-1/2 -translate-y-1/2 rounded-full"
                    style={{ left: `${ring.x * 100}%`, top: `${ring.y * 100}%`, width: `${(radius * 2 * 100) / (aspect >= 1 ? 1 : aspect)}%`, aspectRatio: '1', boxShadow: `0 0 0 ${1.2 / zoom}px #fff, 0 0 0 ${2.4 / zoom}px rgba(0,0,0,.55)` }}
                  />
                ) : null}
                {draft ? (
                  <svg className="pointer-events-none absolute inset-0 size-full" viewBox={`0 0 ${fitW} ${fitH}`}>
                    <polyline
                      points={draft.map((p) => `${p.x * fitW},${p.y * fitH}`).join(' ')}
                      fill="none"
                      stroke="var(--accent)"
                      strokeOpacity={0.45}
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      strokeWidth={radius * 2 * Math.max(fitW, fitH)}
                    />
                  </svg>
                ) : null}
                {sourceDot ? (
                  <span
                    className="pointer-events-none absolute grid size-5 -translate-x-1/2 -translate-y-1/2 place-items-center"
                    style={{ left: `${sourceDot.x * 100}%`, top: `${sourceDot.y * 100}%`, transform: `translate(-50%, -50%) scale(${1 / zoom})` }}
                    data-testid="spot-source"
                  >
                    <span className="absolute h-px w-5 bg-accent" />
                    <span className="absolute h-5 w-px bg-accent" />
                  </span>
                ) : null}
              </div>
            </div>
            {telling ? (
              <span role="status" className="pointer-events-none absolute right-3 top-3 flex items-center gap-1.5 rounded-full bg-black/60 px-2.5 py-1 text-xs text-white" data-testid="spot-busy">
                <Spinner className="size-3.5" /> {t('tools.retouch.processing')}
              </span>
            ) : null}
            <SharpeningNote active={!busy && (sharpening || result.waiting)} className="absolute bottom-3 left-3" />
            {original ? <span className="pointer-events-none absolute left-3 top-3 rounded-full bg-black/60 px-2.5 py-1 text-xs text-white">{t('tools.retouch.originalBadge')}</span> : null}
          </div>
          {error ? (
            <p className="rounded-lg bg-destructive/10 p-2.5 text-xs text-destructive" role="alert">
              {t('tools.retouch.failed', { message: error })}
            </p>
          ) : null}

          <div className="grid gap-x-6 gap-y-2 sm:grid-cols-3">
            <Row label={t('tools.retouch.size')} shown={radiusPct}>
              <Slider aria-label={t('tools.retouch.size')} min={MIN_RADIUS} max={MAX_RADIUS} step={0.0005} value={[radius]} onValueChange={([v]) => v !== undefined && setRadius(v)} />
            </Row>
            <Row label={t('tools.retouch.softness')} shown={f.percent(Math.round(feather * 100) / 100, 0)}>
              <Slider aria-label={t('tools.retouch.softness')} min={0} max={1} step={0.05} value={[feather]} onValueChange={([v]) => v !== undefined && setFeather(v)} />
            </Row>
            <Row label={t('tools.retouch.opacity')} shown={f.percent(Math.round(opacity * 100) / 100, 0)}>
              <Slider aria-label={t('tools.retouch.opacity')} min={0.05} max={1} step={0.05} value={[opacity]} onValueChange={([v]) => v !== undefined && setOpacity(v)} />
            </Row>
          </div>

          <div className="flex flex-wrap items-center gap-2">
            <Tip label={t('tools.redEye.zoomIn')}>
              <Button variant="secondary" size="icon" className="size-9" aria-label={t('tools.redEye.zoomIn')} onClick={() => zoomTo(zoom * 1.6)}>
                <Plus />
              </Button>
            </Tip>
            <Tip label={t('tools.redEye.zoomOut')}>
              <Button variant="secondary" size="icon" className="size-9" aria-label={t('tools.redEye.zoomOut')} onClick={() => zoomTo(zoom / 1.6)}>
                <Minus />
              </Button>
            </Tip>
            <Button variant="ghost" className="h-9 px-3" onClick={() => zoomTo(1)} disabled={zoom === 1}>
              {t('tools.redEye.fit')}
            </Button>
            <Button variant="ghost" className="h-9 px-3" onClick={() => zoomTo(actual)} data-testid="spot-actual">
              {t('tools.retouch.actualSize')}
            </Button>
            <span className="w-12 text-xs tabular text-muted-foreground">{zoomPercent(zoom, actual)} %</span>
            <Button
              variant="secondary"
              className="h-9 px-3"
              disabled={!afterUrl}
              onPointerDown={() => setOriginal(true)}
              onPointerUp={() => setOriginal(false)}
              onPointerLeave={() => setOriginal(false)}
              data-testid="spot-compare"
            >
              {t('tools.retouch.holdOriginal')}
            </Button>
          </div>

          <div className="flex flex-wrap items-center gap-2">
            <Button variant="secondary" className="h-9 px-3" onClick={undo} disabled={past.length === 0} data-testid="spot-undo">
              <Undo2 /> {t('common.undo')}
            </Button>
            <Button variant="secondary" className="h-9 px-3" onClick={redo} disabled={future.length === 0}>
              <Redo2 /> {t('common.redo')}
            </Button>
            <Button variant="ghost" className="h-9 px-3" onClick={() => change([])} disabled={spots.length === 0}>
              {t('tools.retouch.clearAll')}
            </Button>
            <span className="ml-auto text-sm text-muted-foreground tabular" data-testid="spot-total">
              {spots.length === 0 ? t('tools.retouch.noStrokes') : t('tools.retouch.strokes', { count: spots.length })}
            </span>
            <Button variant="secondary" className="h-9" onClick={onClose}>
              {t('common.cancel')}
            </Button>
            <Button
              className="h-9"
              onClick={() => {
                onDone(spots);
                onClose();
              }}
              data-testid="spot-done"
            >
              {t('common.done')}
            </Button>
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}
