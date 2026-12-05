import { Eraser, Loader2, MousePointerClick, Trash2, Undo2 } from 'lucide-react';
import type { ErasePoint } from 'muninn-renderer';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Slider } from '@/components/ui/slider';
import { friendlyError } from '@/lib/errors';
import { isCancelled, rpc, type CallHandle } from '@/lib/rpc';
import type { Clip, VideoEraseKey, VideoEraseOp } from '@/lib/types';
import { activeErases, clipWindow, coversClip, erasesOf, etaText, keyNear, LICENCE_NOTE, newVideoEraseId, removalLabel, trackWarning, withKey } from '@/lib/videoErase';

const DRAG_PIXELS = 8;
/** Same as VideoEraseSettings.DefaultGrow on the server. */
const DEFAULT_GROW = 18;
/** Height of the picture area; the picture is as tall as this and as wide as its shape needs (never wider than the dialog), so every pixel of it can be clicked. */
const STAGE_HEIGHT = 'min(34vh, 380px)';
const clamp01 = (v: number): number => Math.min(1, Math.max(0, v));
const clock = (s: number): string => `${Math.floor(s / 60)}:${(Math.floor(s) % 60).toString().padStart(2, '0')},${Math.floor((s % 1) * 10)}`;

export interface VideoEraseInfo {
  pack: boolean;
  select: boolean;
  device: string | null;
  licence: string;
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
  const ops = erasesOf(clip);
  const [open, setOpen] = useState(false);
  const [info, setInfo] = useState<VideoEraseInfo | null>(null);
  const [job, setJob] = useState<Job | null>(null);
  const [error, setError] = useState<string | null>(null);
  const running = useRef<CallHandle<unknown> | null>(null);
  useEffect(() => {
    let alive = true;
    void rpc<VideoEraseInfo>('videoErase.info', {}).promise.then((i) => alive && setInfo(i)).catch(() => alive && setInfo({ pack: false, select: false, device: null, licence: LICENCE_NOTE }));
    return () => {
      alive = false;
    };
  }, []);

  /** Fills the new set of removals (instant when it was done before) and only then puts it in the film, so the preview already finds the file. */
  const apply = async (next: VideoEraseOp[]): Promise<void> => {
    setError(null);
    if (activeErases(next).length > 0) {
      setJob({ stage: 'Preparando', fraction: 0, eta: null });
      try {
        const call = rpc<unknown>('videoErase.run', { source: clip.source, removals: next }, (p) => setJob({ stage: p.stage, fraction: p.done / Math.max(1, p.total), eta: p.eta ?? null }));
        running.current = call;
        await call.promise;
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
  const stale = ops.length > 0 && !coversClip(ops, clip);

  return (
    <div className="space-y-3" data-testid="video-erase-panel">
      {info?.pack ? (
        <p className="rounded-lg bg-raised p-2.5 text-xs text-muted-foreground" data-testid="video-erase-licence">
          <strong className="font-medium text-foreground">{LICENCE_NOTE}.</strong> Lo que ningún otro fotograma deja ver lo rellena ProPainter, un paquete opcional que se instala aparte y solo puede usarse sin ánimo de lucro.
        </p>
      ) : (
        <p className="rounded-lg bg-raised p-2.5 text-xs text-muted-foreground" data-testid="video-erase-nopack">
          El fondo se recompone con otros fotogramas del vídeo. Funciona mejor con la cámara quieta; para huecos que ningún fotograma deja ver puedes instalar el paquete opcional de tools/video-erase/setup.sh (uso no comercial).
        </p>
      )}
      {info?.pack && info.device === 'cpu' ? <p className="rounded-lg bg-raised p-2.5 text-xs text-muted-foreground">No se ha encontrado una tarjeta gráfica compatible: funcionará, pero muy despacio.</p> : null}
      {info && !info.select ? <p className="rounded-lg bg-destructive/10 p-2.5 text-xs text-destructive">Falta el modelo SAM 2, que sigue al objeto por el vídeo.</p> : null}
      {ops.length > 0 ? (
        <ul className="space-y-1.5" data-testid="video-erase-list">
          {ops.map((o, i) => (
            <li key={o.id} className="flex items-center gap-2 rounded-lg bg-raised px-2.5 py-1.5 text-sm">
              <label className="flex flex-1 items-center gap-2">
                <input type="checkbox" checked={o.enabled !== false} disabled={job !== null} onChange={(e) => void apply(ops.map((x) => (x.id === o.id ? { ...x, enabled: e.target.checked ? null : false } : x)))} />
                <span>{removalLabel(o, i)}</span>
              </label>
              <Button variant="ghost" size="icon" className="size-7" aria-label={`Quitar el borrado ${i + 1}`} disabled={job !== null} onClick={() => void apply(ops.filter((x) => x.id !== o.id))}>
                <Trash2 />
              </Button>
            </li>
          ))}
        </ul>
      ) : null}
      {stale ? <p className="rounded-lg bg-destructive/10 p-2.5 text-xs text-destructive">Has cambiado el tramo de la escena y el borrado ya no la cubre entera. Borra el objeto otra vez para el tramo nuevo.</p> : null}
      {job ? (
        <div className="space-y-1.5" data-testid="video-erase-job">
          <div className="h-2 overflow-hidden rounded-full bg-raised">
            <div className="h-full bg-accent transition-all" style={{ width: `${Math.round(job.fraction * 100)}%` }} />
          </div>
          <p className="text-xs text-muted-foreground">
            {job.stage} · {Math.round(job.fraction * 100)} %{job.eta ? ` · faltan ${etaText(job.eta)}` : ''}
          </p>
          <Button variant="secondary" className="h-8 w-full" onClick={() => running.current?.cancel()} data-testid="video-erase-cancel">
            Parar
          </Button>
        </div>
      ) : null}
      {error ? <p className="text-sm text-destructive">{error}</p> : null}
      <Button variant="secondary" className="h-9 w-full" disabled={!info?.select || job !== null} onClick={() => setOpen(true)} data-testid="video-erase-open">
        <Eraser /> {ops.length > 0 ? 'Borrar otro objeto' : 'Borrar objetos del vídeo'}
      </Button>
      {open ? <VideoEraseDialog clip={clip} pack={info?.pack === true} onClose={() => setOpen(false)} onDone={(op) => void apply([...ops, op])} /> : null}
    </div>
  );
}

function VideoEraseDialog({ clip, pack, onClose, onDone }: { clip: Clip; pack: boolean; ops?: VideoEraseOp[]; onClose: () => void; onDone: (op: VideoEraseOp) => void }): React.JSX.Element {
  const span = clipWindow(clip);
  const [time, setTime] = useState(span.start + Math.min(0.5, (span.end - span.start) / 4));
  const [range, setRange] = useState<[number, number]>([span.start, span.end]);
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
  const [grow] = useState(DEFAULT_GROW);
  const picture = useRef<HTMLDivElement>(null);
  const gesture = useRef<{ x: number; y: number; x0: number; y0: number; moved: boolean; rub: boolean } | null>(null);
  const [drawing, setDrawing] = useState<{ x0: number; y0: number; x: number; y: number } | null>(null);
  const ticket = useRef(0);
  const call = useRef<CallHandle<unknown> | null>(null);
  const source = clip.source;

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
  const draft = (): VideoEraseOp => ({ id: newVideoEraseId(), start: range[0], end: range[1], keys, grow: grow === DEFAULT_GROW ? null : grow });
  const follow = async (): Promise<void> => {
    setBusy('track');
    setError(null);
    setJob({ stage: 'Preparando', fraction: 0, eta: null });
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
      <DialogContent title="Borrar objetos del vídeo" description="Marca lo que sobra en un fotograma; Muninn lo sigue y rellena el hueco con lo que hay detrás." className="max-h-[calc(100vh-24px)] w-[min(980px,calc(100vw-48px))] overflow-y-auto p-6" data-testid="video-erase-editor">
        <div className="flex flex-col gap-3">
          <p className="text-sm text-muted-foreground" data-testid="video-erase-hint">
            Elige el momento, haz clic en lo que quieras quitar (con Alt o clic derecho quitas algo de la selección; arrastra para dibujar un recuadro) y pulsa «Marcar este fotograma». Si el seguimiento se equivoca, marca también otro fotograma.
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
              {frame ? <img src={frame} alt="Fotograma del vídeo" draggable={false} className="size-full" onLoad={(e) => setAspect(e.currentTarget.naturalWidth / Math.max(1, e.currentTarget.naturalHeight))} /> : <p className="absolute inset-0 grid place-items-center text-sm text-muted-foreground">Cargando el fotograma…</p>}
              {overlay ? <img src={overlay} alt="" draggable={false} className="pointer-events-none absolute inset-0 size-full" data-testid="video-erase-overlay" /> : null}
              {sel.points.map((p, i) => (
                <span key={i} className={`pointer-events-none absolute size-3 -translate-x-1/2 -translate-y-1/2 rounded-full ring-2 ring-white ${p.add === false ? 'bg-destructive' : 'bg-accent'}`} style={{ left: `${p.x * 100}%`, top: `${p.y * 100}%` }} />
              ))}
              {drawing ? <span className="pointer-events-none absolute border-2 border-dashed border-white" style={{ left: `${Math.min(drawing.x0, drawing.x) * 100}%`, top: `${Math.min(drawing.y0, drawing.y) * 100}%`, width: `${Math.abs(drawing.x - drawing.x0) * 100}%`, height: `${Math.abs(drawing.y - drawing.y0) * 100}%` }} /> : null}
            </div>
            {busy && busy !== 'track' ? (
              <span className="absolute left-3 top-3 flex items-center gap-2 rounded-full bg-black/70 px-3 py-1 text-xs text-white">
                <Loader2 className="size-3.5 animate-spin" /> {busy === 'select' ? 'Buscando el objeto…' : 'Cargando el fotograma…'}
              </span>
            ) : null}
          </div>

          <div className="grid grid-cols-[5.5rem_1fr_3.5rem] items-center gap-2">
            <span className="text-sm text-muted-foreground">Momento</span>
            <Slider aria-label="Momento del vídeo" min={span.start} max={Math.max(span.start + 0.1, span.end - 0.04)} step={0.04} value={[time]} onValueChange={([v]) => v !== undefined && setTime(v)} disabled={job !== null} />
            <span className="text-right text-xs tabular">{clock(time)}</span>
            <span className="text-sm text-muted-foreground">Tramo</span>
            <Slider aria-label="Tramo que se rellena" min={span.start} max={span.end} step={0.04} minStepsBetweenThumbs={5} value={range} onValueChange={(v) => v.length === 2 && setRange([v[0] ?? span.start, v[1] ?? span.end])} disabled={job !== null} />
            <span className="text-right text-xs tabular">{clock(range[1] - range[0])}</span>
          </div>

          {keys.length > 0 ? (
            <p className="text-xs text-muted-foreground" data-testid="video-erase-keys">
              Fotogramas marcados: {keys.map((k) => clock(k.t)).join(' · ')}
            </p>
          ) : null}

          {track ? (
            <div className="space-y-1.5" data-testid="video-erase-track">
              <p className="text-xs text-muted-foreground">Así sigue Muninn al objeto (hecho en {Math.round(track.seconds)} s). Pulsa un fotograma para ir a él y corregirlo si hace falta.</p>
              <div className="flex gap-1.5 overflow-x-auto">
                {track.samples.map((s) => (
                  <button key={s.t} type="button" className={`relative h-16 shrink-0 overflow-hidden rounded-md ${s.flagged ? 'ring-2 ring-destructive' : 'ring-1 ring-border'}`} onClick={() => showSample(s)} aria-label={s.flagged ? `Ir al momento ${clock(s.t)}, donde puede haber cambiado de persona` : `Ir al momento ${clock(s.t)}`} data-flagged={s.flagged ? 'true' : undefined}>
                    <img src={s.frame} alt="" draggable={false} className="h-full w-auto" />
                    <img src={s.overlay} alt="" draggable={false} className="absolute inset-0 size-full" />
                    {s.flagged ? <span className="absolute inset-x-0 bottom-0 bg-destructive px-1 text-[10px] leading-4 text-white">Revísalo</span> : null}
                  </button>
                ))}
              </div>
            </div>
          ) : null}
          {track && confirmFlagged ? (
            <p className="rounded-lg bg-destructive/10 p-2.5 text-sm font-medium text-destructive" role="alert" data-testid="video-erase-flagged-confirm">
              Quedan {track.flaggedFrames} fotogramas sin resolver: en ellos se borrará la última posición conocida del objeto y puede no quedar bien. Si aun así quieres borrar, pulsa «Borrar igualmente».
            </p>
          ) : null}
          {track && (track.flaggedFrames ?? 0) > 0 ? (
            <p className="rounded-lg bg-destructive/10 p-2.5 text-sm text-destructive" role="alert" data-testid="video-erase-flagged">
              Aquí puede haber cambiado de persona: revísalo. Desde {clock(track.flaggedFrom ?? 0)} Muninn ha dejado de seguir al objeto para no borrar a otra persona (son {track.flaggedFrames} fotogramas) y en ellos borra la última posición conocida. Pulsa el fotograma marcado en rojo y márcalo de nuevo, o sigue sin más si el objeto ya no sale.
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
                {job.stage} · {Math.round(job.fraction * 100)} %{job.eta ? ` · faltan ${etaText(job.eta)}` : ''}
              </p>
            </div>
          ) : null}
          {error ? <p className="text-sm text-destructive">{error}</p> : null}

          <div className="flex flex-wrap items-center gap-2">
            <Button variant="secondary" className="h-9 px-3" onClick={undo} disabled={past.length === 0 || job !== null}>
              <Undo2 /> Deshacer
            </Button>
            <Button variant="secondary" className="h-9 px-3" onClick={mark} disabled={!reply || job !== null} data-testid="video-erase-mark">
              <MousePointerClick /> {marked ? 'Cambiar la marca de este fotograma' : 'Marcar este fotograma'}
            </Button>
            {keys.length > 0 ? (
              <Button variant="ghost" className="h-9 px-3" onClick={() => (setKeys([]), setTrack(null))} disabled={job !== null}>
                Quitar las marcas
              </Button>
            ) : null}
            {pack ? <span className="ml-auto text-xs text-muted-foreground">{LICENCE_NOTE}</span> : <span className="ml-auto" />}
            {job ? (
              <Button variant="secondary" className="h-9" onClick={() => call.current?.cancel()} data-testid="video-erase-dialog-cancel">
                Parar
              </Button>
            ) : (
              <Button variant="secondary" className="h-9" onClick={onClose}>
                Cancelar
              </Button>
            )}
            {!track ? (
              <Button className="h-9" onClick={() => void follow()} disabled={keys.length === 0 || busy !== null} data-testid="video-erase-follow">
                {busy === 'track' ? <Loader2 className="animate-spin" /> : null} Seguir el objeto
              </Button>
            ) : (
              <>
                <Button variant="secondary" className="h-9" onClick={() => void follow()} disabled={busy !== null}>
                  Volver a seguirlo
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
                  {confirmFlagged ? 'Borrar igualmente' : 'Borrar del vídeo'}
                </Button>
              </>
            )}
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}
