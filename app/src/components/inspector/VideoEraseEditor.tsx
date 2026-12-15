import { Eraser, MousePointerClick, Trash2, Undo2 } from 'lucide-react';
import type { ErasePoint } from 'muninn-renderer';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { ExtrasLink } from '@/components/audio/ExtrasLink';
import { Button } from '@/components/ui/button';
import { Spinner } from '@/components/ui/spinner';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Slider } from '@/components/ui/slider';
import { friendlyError } from '@/lib/errors';
import { f, useT } from '@/lib/i18n';
import { isCancelled, rpc, type CallHandle } from '@/lib/rpc';
import type { Clip, VideoEraseKey, VideoEraseOp } from '@/lib/types';
import { activeErases, clipWindow, erasesOf, etaText, keyNear, MAX_SECONDS, needsRun, newVideoEraseId, refitToClip, removalLabel, trackWarning, withKey, type EraseState } from '@/lib/videoErase';
import { ModelOffer } from '@/components/ModelOffer';
import { useLasting } from '@/lib/lasting';
import { PictureWait } from '@/components/inspector/PictureWait';
import { useModelsRevision } from '@/lib/modelFeatures';

const DRAG_PIXELS = 8;
/** Same as VideoEraseSettings.DefaultGrow on the server. */
const DEFAULT_GROW = 18;
/** Height of the picture area; the picture is as tall as this and as wide as its shape needs (never wider than the dialog), so every pixel of it can be clicked. */
const STAGE_HEIGHT = 'min(34vh, 380px)';
const clamp01 = (v: number): number => Math.min(1, Math.max(0, v));
const clock = (s: number): string => `${Math.floor(s / 60)}:${(Math.floor(s) % 60).toString().padStart(2, '0')}${f.number(0.5, 1).charAt(1)}${Math.floor((s % 1) * 10)}`;

export interface VideoEraseInfo {
  pack: boolean;
  select: boolean;
  device: string | null;
  licence: string;
  maxSeconds?: number;
}

interface Selection {
  points: ErasePoint[];
  box: { x: number; y: number; w: number; h: number } | null;
}

interface SelectReply {
  width: number;
  height: number;
  mask: string;
  coverage: number;
  overlay: string;
  frame: string;
}

interface TrackReply {
  frames: number;
  coverage: { mean: number; peak: number; largeShare: number };
  warning: string | null;
  samples: { t: number; overlay: string; frame: string; flagged?: boolean }[];
  /** Frames where the identity check stopped following the object (it looked like somebody else). */
  flaggedFrames?: number;
  flaggedFrom?: number | null;
  seconds: number;
}

interface Job {
  stage: string;
  fraction: number;
  eta: number | null;
}

const EMPTY: Selection = { points: [], box: null };

/** "Borrar objetos del vídeo" of the inspector: the list of removals of the clip, with switches, and the editor that makes a new one. */
export function VideoEraseTool({ clip, onChange }: { clip: Clip; onChange: (ops: VideoEraseOp[] | null) => void }): React.JSX.Element {
  const { t } = useT();
  const ops = erasesOf(clip);
  const [open, setOpen] = useState(false);
  const [info, setInfo] = useState<VideoEraseInfo | null>(null);
  const [job, setJob] = useState<Job | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [state, setState] = useState<EraseState>('none');
  const running = useRef<CallHandle<unknown> | null>(null);
  const applied = useRef(false);
  // Does the cache still hold the result of this clip's removals? Asked again whenever the clip, its removals or a run change.
  const statusKey = JSON.stringify([clip.source, clip.in, clip.duration, clip.speed, clip.video?.speed, clip.video?.freeze, ops.map((o) => [o.id, o.enabled, o.start, o.end]), job === null]);
  useEffect(() => {
    if (ops.length === 0 || job !== null) {
      setState('none');
      return;
    }
    let alive = true;
    void rpc<{ state: EraseState }>('videoErase.status', { clip }).promise.then((r) => alive && setState(r.state)).catch(() => alive && setState('none'));
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [statusKey]);
  const models = useModelsRevision();
  useEffect(() => {
    let alive = true;
    void rpc<VideoEraseInfo>('videoErase.info', {}).promise.then((i) => alive && setInfo(i)).catch(() => alive && setInfo({ pack: false, select: false, device: null, licence: t('tools.videoErase.licenceNote') }));
    return () => {
      alive = false;
    };
  }, [models]);

  /** Fills the new set of removals (instant when it was done before) and only then puts it in the film, so the preview already finds the file. */
  const apply = async (next: VideoEraseOp[]): Promise<void> => {
    setError(null);
    setNotice(null);
    // A new set replaces the one still running (its result would be for the old key).
    running.current?.cancel();
    if (activeErases(next).length > 0) {
      setJob({ stage: t('tools.videoErase.preparing'), fraction: 0, eta: null });
      try {
        const call = rpc<{ warning?: string | null }>('videoErase.run', { source: clip.source, removals: next }, (p) => setJob({ stage: p.stage, fraction: p.done / Math.max(1, p.total), eta: p.eta ?? null }));
        running.current = call;
        const reply = await call.promise;
        setNotice(reply.warning ?? null);
      } catch (e) {
        if (!isCancelled(e)) {
          setError(friendlyError(e));
        }
        return;
      } finally {
        running.current = null;
        setJob(null);
      }
    }
    onChange(next.length > 0 ? next : null);
  };
  const looking = useLasting(info === null);
  const problem = needsRun(state, ops, clip);

  return (
    <div className="space-y-3" data-testid="video-erase-panel">
      <p className="rounded-lg bg-raised p-2.5 text-xs text-muted-foreground" data-testid="video-erase-licence">
        <strong className="font-medium text-foreground">{t('tools.videoErase.licenceNote')}.</strong> {t('tools.videoErase.licenceBody')}
      </p>
      {info && !info.pack ? <p className="rounded-lg bg-raised p-2.5 text-xs text-muted-foreground" data-testid="video-erase-nopack">{t('tools.videoErase.noPack')} <ExtrasLink extra="video-erase" /></p> : null}
      {info?.pack && info.device === 'cpu' ? <p className="rounded-lg bg-raised p-2.5 text-xs text-muted-foreground">{t('tools.videoErase.noGpu')}</p> : null}
      {info && !info.select ? <ModelOffer pack="erase-select" className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
      {ops.length > 0 ? (
        <ul className="space-y-1.5" data-testid="video-erase-list">
          {ops.map((o, i) => (
            <li key={o.id} className="flex items-center gap-2 rounded-lg bg-raised px-2.5 py-1.5 text-sm">
              <label className="flex flex-1 items-center gap-2">
                <input type="checkbox" checked={o.enabled !== false} disabled={job !== null} onChange={(e) => void apply(ops.map((x) => (x.id === o.id ? { ...x, enabled: e.target.checked ? null : false } : x)))} />
                <span>{removalLabel(o, i)}</span>
              </label>
              <Button variant="ghost" size="icon" className="size-7" aria-label={t('tools.videoErase.removeErase', { n: i + 1 })} disabled={job !== null} onClick={() => void apply(ops.filter((x) => x.id !== o.id))}>
                <Trash2 />
              </Button>
            </li>
          ))}
        </ul>
      ) : null}
      {problem ? (
        <div className="space-y-2 rounded-lg bg-destructive/10 p-2.5 text-xs text-destructive" role="alert" data-testid="video-erase-stale">
          <p>{problem === 'stale' ? t('tools.videoErase.stale') : t('tools.videoErase.missing')}</p>
          <Button variant="secondary" className="h-8 w-full" disabled={job !== null} onClick={() => void apply(refitToClip(ops, clip))} data-testid="video-erase-rerun">
            {t('tools.videoErase.runAgain')}
          </Button>
        </div>
      ) : null}
      {notice ? <p className="rounded-lg bg-destructive/10 p-2.5 text-xs text-destructive" role="status" data-testid="video-erase-notice">{notice}</p> : null}
      {job ? (
        <div className="space-y-1.5" data-testid="video-erase-job">
          <div className="h-2 overflow-hidden rounded-full bg-raised">
            <div className="h-full bg-accent transition-all" style={{ width: `${Math.round(job.fraction * 100)}%` }} />
          </div>
          <p className="text-xs text-muted-foreground">
            {t('tools.videoErase.progress', { stage: job.stage, percent: f.percent(job.fraction, 0), eta: job.eta ? t('tools.videoErase.eta', { time: etaText(job.eta) }) : '' })}
          </p>
          <Button variant="secondary" className="h-8 w-full" onClick={() => running.current?.cancel()} data-testid="video-erase-cancel">
            {t('tools.videoErase.stop')}
          </Button>
        </div>
      ) : null}
      {error ? <p className="text-sm text-destructive">{error}</p> : null}
      <Button variant="secondary" className="h-9 w-full" disabled={!info?.select || job !== null} onClick={() => setOpen(true)} data-testid="video-erase-open">
        {looking ? <Spinner /> : <Eraser />} {ops.length > 0 ? t('tools.videoErase.eraseAnother') : t('tools.videoErase.eraseObjects')}
      </Button>
      {open ? (
        <VideoEraseDialog
          clip={clip}
          maxSeconds={info?.maxSeconds ?? MAX_SECONDS}
          onClose={() => {
            setOpen(false);
            if (!applied.current) {
              // Followed but never filled: its temporary frames are of no use.
              void rpc('videoErase.cleanup', {}).promise.catch(() => undefined);
            }
            applied.current = false;
          }}
          onDone={(op) => {
            applied.current = true;
            void apply([...ops, op]);
          }}
        />
      ) : null}
    </div>
  );
}

function VideoEraseDialog({ clip, maxSeconds, onClose, onDone }: { clip: Clip; maxSeconds: number; onClose: () => void; onDone: (op: VideoEraseOp) => void }): React.JSX.Element {
  const { t } = useT();
  const span = clipWindow(clip);
  const [time, setTime] = useState(span.start + Math.min(0.5, (span.end - span.start) / 4));
  const [frame, setFrame] = useState<string | null>(null);
  const [overlay, setOverlay] = useState<string | null>(null);
  const [aspect, setAspect] = useState(16 / 9);
  const [sel, setSel] = useState<Selection>(EMPTY);
  const [past, setPast] = useState<Selection[]>([]);
  const [reply, setReply] = useState<SelectReply | null>(null);
  const [keys, setKeys] = useState<VideoEraseKey[]>([]);
  const [track, setTrack] = useState<TrackReply | null>(null);
  const [confirmFlagged, setConfirmFlagged] = useState(false);
  const [busy, setBusy] = useState<'frame' | 'select' | 'track' | null>(null);
  const [job, setJob] = useState<Job | null>(null);
  const [error, setError] = useState<string | null>(null);
  const telling = useLasting(busy === 'frame' || busy === 'select');
  const [grow] = useState(DEFAULT_GROW);
  const picture = useRef<HTMLDivElement>(null);
  const gesture = useRef<{ x: number; y: number; x0: number; y0: number; moved: boolean; rub: boolean } | null>(null);
  const [drawing, setDrawing] = useState<{ x0: number; y0: number; x: number; y: number } | null>(null);
  const ticket = useRef(0);
  const call = useRef<CallHandle<unknown> | null>(null);
  const source = clip.source;
  // The whole clip window is filled (one removal covers at most `maxSeconds`): a narrower stretch would leave the object showing in the rest.
  const tooLong = span.end - span.start > maxSeconds + 0.3;
  useEffect(() => () => call.current?.cancel(), []);

  const load = async (t: number, next: Selection): Promise<void> => {
    const mine = ++ticket.current;
    setError(null);
    setBusy(next.points.length > 0 || next.box ? 'select' : 'frame');
    try {
      const r = await rpc<SelectReply>('videoErase.select', { source, time: t, points: next.points, box: next.box }).promise;
      if (mine === ticket.current) {
        setFrame(r.frame);
        setReply(r.coverage > 0 ? r : null);
        setOverlay(r.coverage > 0 ? r.overlay : null);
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
  };
  useEffect(() => {
    // Changing the moment shows that frame (a short pause so dragging the slider does not ask for every step).
    const timer = setTimeout(() => {
      setSel(EMPTY);
      setPast([]);
      void load(time, EMPTY);
    }, 220);
    return () => clearTimeout(timer);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [time]);

  const change = (next: Selection): void => {
    setPast((p) => [...p, sel]);
    setSel(next);
    void load(time, next);
  };
  const undo = (): void => {
    const last = past[past.length - 1];
    if (last) {
      setPast((p) => p.slice(0, -1));
      setSel(last);
      void load(time, last);
    }
  };
  const at = (e: React.PointerEvent): { x: number; y: number } => {
    const box = picture.current?.getBoundingClientRect();
    return box ? { x: clamp01((e.clientX - box.left) / box.width), y: clamp01((e.clientY - box.top) / box.height) } : { x: 0, y: 0 };
  };
  const onDown = (e: React.PointerEvent): void => {
    if (job) {
      return;
    }
    e.currentTarget.setPointerCapture(e.pointerId);
    const p = at(e);
    gesture.current = { x: e.clientX, y: e.clientY, x0: p.x, y0: p.y, moved: false, rub: e.button === 2 || e.altKey };
  };
  const onMove = (e: React.PointerEvent): void => {
    const g = gesture.current;
    if (!g) {
      return;
    }
    if (Math.hypot(e.clientX - g.x, e.clientY - g.y) > DRAG_PIXELS) {
      g.moved = true;
    }
    if (g.moved && !g.rub) {
      const p = at(e);
      setDrawing({ x0: g.x0, y0: g.y0, x: p.x, y: p.y });
    }
  };
  const onUp = (e: React.PointerEvent): void => {
    const g = gesture.current;
    gesture.current = null;
    setDrawing(null);
    if (!g) {
      return;
    }
    const p = at(e);
    if (g.moved && !g.rub) {
      change({ ...sel, box: { x: Math.min(g.x0, p.x), y: Math.min(g.y0, p.y), w: Math.abs(p.x - g.x0), h: Math.abs(p.y - g.y0) } });
    } else {
      change({ ...sel, points: [...sel.points, { x: p.x, y: p.y, add: !g.rub }] });
    }
  };

  const mark = (): void => {
    if (!reply) {
      return;
    }
    setKeys((k) => withKey(k, { t: time, maskWidth: reply.width, maskHeight: reply.height, mask: reply.mask }));
    setTrack(null);
    setSel(EMPTY);
    setPast([]);
  };
  const draft = (): VideoEraseOp => ({ id: newVideoEraseId(), start: span.start, end: span.end, keys, grow: grow === DEFAULT_GROW ? null : grow });
  const follow = async (): Promise<void> => {
    setBusy('track');
    setError(null);
    setJob({ stage: t('tools.videoErase.preparing'), fraction: 0, eta: null });
    try {
      const c = rpc<TrackReply>('videoErase.propagate', { source, op: draft(), samples: 6 }, (p) => setJob({ stage: p.stage, fraction: p.done / Math.max(1, p.total), eta: p.eta ?? null }));
      call.current = c;
      setConfirmFlagged(false);
      setTrack(await c.promise);
    } catch (e) {
      if (!isCancelled(e)) {
        setError(friendlyError(e));
      }
    } finally {
      call.current = null;
      setJob(null);
      setBusy(null);
    }
  };
  const showSample = (s: { t: number; overlay: string; frame: string; flagged?: boolean }): void => {
    ticket.current++;
    setTime(s.t);
    setFrame(s.frame);
    setOverlay(s.overlay);
    setReply(null);
  };
  const warning = track ? (track.warning ?? trackWarning(track.coverage.largeShare)) : null;
  const marked = keyNear(keys, time) !== null;

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={t('tools.videoErase.eraseObjects')} description={t('tools.videoErase.dialogDescription')} className="max-h-[calc(100vh-24px)] w-[min(980px,calc(100vw-48px))] overflow-y-auto p-6" data-testid="video-erase-editor">
        <div className="flex flex-col gap-3">
          <p className="text-sm text-muted-foreground" data-testid="video-erase-hint">
            {t('tools.videoErase.hint')}
          </p>
          <div style={{ height: STAGE_HEIGHT }} className="relative grid place-items-center overflow-hidden rounded-xl bg-black ring-1 ring-border">
            <div
              ref={picture}
              className="relative touch-none select-none"
              style={{ aspectRatio: String(aspect), width: `min(100%, calc(${STAGE_HEIGHT} * ${aspect}))`, cursor: 'crosshair' }}
              onPointerDown={onDown}
              onPointerMove={onMove}
              onPointerUp={onUp}
              onPointerCancel={() => (gesture.current = null)}
              onContextMenu={(e) => e.preventDefault()}
              data-testid="video-erase-stage"
            >
              {frame ? <img src={frame} alt={t('tools.videoErase.frameAlt')} draggable={false} className="size-full" onLoad={(e) => setAspect(e.currentTarget.naturalWidth / Math.max(1, e.currentTarget.naturalHeight))} /> : <PictureWait text={t('tools.videoErase.loadingFrame')} />}
              {overlay ? <img src={overlay} alt="" draggable={false} className="pointer-events-none absolute inset-0 size-full" data-testid="video-erase-overlay" /> : null}
              {sel.points.map((p, i) => (
                <span key={i} className={`pointer-events-none absolute size-3 -translate-x-1/2 -translate-y-1/2 rounded-full ring-2 ring-white ${p.add === false ? 'bg-destructive' : 'bg-accent'}`} style={{ left: `${p.x * 100}%`, top: `${p.y * 100}%` }} />
              ))}
              {drawing ? <span className="pointer-events-none absolute border-2 border-dashed border-white" style={{ left: `${Math.min(drawing.x0, drawing.x) * 100}%`, top: `${Math.min(drawing.y0, drawing.y) * 100}%`, width: `${Math.abs(drawing.x - drawing.x0) * 100}%`, height: `${Math.abs(drawing.y - drawing.y0) * 100}%` }} /> : null}
            </div>
            {telling && frame ? (
              <span role="status" className="absolute left-3 top-3 flex items-center gap-2 rounded-full bg-black/70 px-3 py-1 text-xs text-white">
                <Spinner className="size-3.5" /> {busy === 'select' ? t('tools.videoErase.finding') : t('tools.videoErase.loadingFrame')}
              </span>
            ) : null}
          </div>

          <div className="grid grid-cols-[5.5rem_1fr_3.5rem] items-center gap-2">
            <span className="text-sm text-muted-foreground">{t('tools.videoErase.moment')}</span>
            <Slider aria-label={t('tools.videoErase.momentLabel')} min={span.start} max={Math.max(span.start + 0.1, span.end - 0.04)} step={0.04} value={[time]} onValueChange={([v]) => v !== undefined && setTime(v)} disabled={job !== null} />
            <span className="text-right text-xs tabular">{clock(time)}</span>
          </div>
          <p className={`text-xs ${tooLong ? 'text-destructive' : 'text-muted-foreground'}`} data-testid="video-erase-limit">
            {tooLong ? t('tools.videoErase.tooLong', { seconds: Math.round(span.end - span.start), max: maxSeconds }) : t('tools.videoErase.limit', { max: maxSeconds })}
          </p>

          {keys.length > 0 ? (
            <p className="text-xs text-muted-foreground" data-testid="video-erase-keys">
              {t('tools.videoErase.marked', { list: keys.map((k) => clock(k.t)).join(' · ') })}
            </p>
          ) : null}

          {track ? (
            <div className="space-y-1.5" data-testid="video-erase-track">
              <p className="text-xs text-muted-foreground">{t('tools.videoErase.tracked', { seconds: Math.round(track.seconds) })}</p>
              <div className="flex gap-1.5 overflow-x-auto">
                {track.samples.map((s) => (
                  <button key={s.t} type="button" className={`relative h-16 shrink-0 overflow-hidden rounded-md ${s.flagged ? 'ring-2 ring-destructive' : 'ring-1 ring-border'}`} onClick={() => showSample(s)} aria-label={s.flagged ? t('tools.videoErase.goToFlagged', { time: clock(s.t) }) : t('tools.videoErase.goTo', { time: clock(s.t) })} data-flagged={s.flagged ? 'true' : undefined}>
                    <img src={s.frame} alt="" draggable={false} className="h-full w-auto" />
                    <img src={s.overlay} alt="" draggable={false} className="absolute inset-0 size-full" />
                    {s.flagged ? <span className="absolute inset-x-0 bottom-0 bg-destructive px-1 text-[10px] leading-4 text-white">{t('tools.videoErase.check')}</span> : null}
                  </button>
                ))}
              </div>
            </div>
          ) : null}
          {track && confirmFlagged ? (
            <p className="rounded-lg bg-destructive/10 p-2.5 text-sm font-medium text-destructive" role="alert" data-testid="video-erase-flagged-confirm">
              {t('tools.videoErase.flaggedConfirm', { count: track.flaggedFrames ?? 0 })}
            </p>
          ) : null}
          {track && (track.flaggedFrames ?? 0) > 0 ? (
            <p className="rounded-lg bg-destructive/10 p-2.5 text-sm text-destructive" role="alert" data-testid="video-erase-flagged">
              {t('tools.videoErase.flagged', { time: clock(track.flaggedFrom ?? 0), count: track.flaggedFrames ?? 0 })}
            </p>
          ) : null}
          {warning ? (
            <p className="rounded-lg bg-destructive/10 p-2.5 text-sm text-destructive" role="alert" data-testid="video-erase-warning">
              {warning}
            </p>
          ) : null}
          {job ? (
            <div className="space-y-1" data-testid="video-erase-progress">
              <div className="h-2 overflow-hidden rounded-full bg-raised">
                <div className="h-full bg-accent transition-all" style={{ width: `${Math.round(job.fraction * 100)}%` }} />
              </div>
              <p className="text-xs text-muted-foreground">
                {t('tools.videoErase.progress', { stage: job.stage, percent: f.percent(job.fraction, 0), eta: job.eta ? t('tools.videoErase.eta', { time: etaText(job.eta) }) : '' })}
              </p>
            </div>
          ) : null}
          {error ? <p className="text-sm text-destructive">{error}</p> : null}

          <div className="flex flex-wrap items-center gap-2">
            <Button variant="secondary" className="h-9 px-3" onClick={undo} disabled={past.length === 0 || job !== null}>
              <Undo2 /> {t('common.undo')}
            </Button>
            <Button variant="secondary" className="h-9 px-3" onClick={mark} disabled={!reply || job !== null} data-testid="video-erase-mark">
              <MousePointerClick /> {marked ? t('tools.videoErase.changeMark') : t('tools.videoErase.markFrame')}
            </Button>
            {keys.length > 0 ? (
              <Button variant="ghost" className="h-9 px-3" onClick={() => (setKeys([]), setTrack(null))} disabled={job !== null}>
                {t('tools.videoErase.clearMarks')}
              </Button>
            ) : null}
            <span className="ml-auto text-xs text-muted-foreground">{t('tools.videoErase.licenceNote')}</span>
            {job ? (
              <Button variant="secondary" className="h-9" onClick={() => call.current?.cancel()} data-testid="video-erase-dialog-cancel">
                {t('tools.videoErase.stop')}
              </Button>
            ) : (
              <Button variant="secondary" className="h-9" onClick={onClose}>
                {t('common.cancel')}
              </Button>
            )}
            {!track ? (
              <Button className="h-9" onClick={() => void follow()} disabled={keys.length === 0 || busy !== null || tooLong} data-testid="video-erase-follow">
                {busy === 'track' ? <Spinner /> : null} {t('tools.videoErase.follow')}
              </Button>
            ) : (
              <>
                <Button variant="secondary" className="h-9" onClick={() => void follow()} disabled={busy !== null}>
                  {t('tools.videoErase.followAgain')}
                </Button>
                <Button
                  className="h-9"
                  onClick={() => {
                    if ((track.flaggedFrames ?? 0) > 0 && !confirmFlagged) {
                      setConfirmFlagged(true);
                      return;
                    }
                    onDone(draft());
                    onClose();
                  }}
                  disabled={busy !== null}
                  data-testid="video-erase-apply"
                >
                  {confirmFlagged ? t('tools.videoErase.eraseAnyway') : t('tools.videoErase.eraseFromVideo')}
                </Button>
              </>
            )}
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}
