import { Eye, EyeOff, Plus } from 'lucide-react';
import * as React from 'react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Spinner } from '@/components/ui/spinner';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Skeleton } from '@/components/ui/skeleton';
import { Slider } from '@/components/ui/slider';
import { facesAtSecond, pickFace, toggleRemoved, type ShownFace } from '@/lib/faceBlur';
import { seconds1 } from '@/lib/edit';
import { useT } from '@/lib/i18n';
import { thumbnail } from '@/lib/media';
import { errorMessage, fileUrl, isCancelled, rpc, type CallHandle } from '@/lib/rpc';
import { sourceSecond } from '@/lib/track';
import type { Clip, FaceBlurSpec, FaceTrackData, Project } from '@/lib/types';
import { cn } from '@/lib/utils';

interface Box {
  x: number;
  y: number;
  w: number;
  h: number;
}

export interface FaceBlurDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  project: Project;
  clip: Clip;
  spec: FaceBlurSpec;
  /** Seconds of the scene on the film. */
  visible: number;
  /** Where the playhead is inside the scene (seconds), to start at that moment. */
  startAt: number;
  onChange: (spec: FaceBlurSpec) => void;
}

const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));

/**
 * Correct what the finder did, on a still of the scene: click a box to stop hiding that face (a false alarm) or to hide it again; drag over a face it missed
 * to add it, and it is followed forwards and backwards from that moment.
 */
export function FaceBlurDialog({ open, onOpenChange, project, clip, spec, visible, startAt, onChange }: FaceBlurDialogProps): React.JSX.Element {
  const { t } = useT();
  const video = clip.kind === 'video';
  const [local, setLocal] = useState(0);
  const [frame, setFrame] = useState<string | null>(null);
  const [frameFailed, setFrameFailed] = useState(false);
  const [box, setBox] = useState<Box | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const area = useRef<HTMLDivElement>(null);
  const drawing = useRef<{ x: number; y: number } | null>(null);
  const moved = useRef(false);
  const call = useRef<CallHandle<unknown> | null>(null);

  useEffect(() => {
    if (open) {
      setLocal(video ? clamp(startAt, 0, Math.max(0, visible - 0.1)) : 0);
      setBox(null);
      setError(null);
      setBusy(false);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open]);

  const at = video ? sourceSecond(clip, local) : 0;
  useEffect(() => {
    if (!open) {
      return;
    }
    let alive = true;
    const timer = window.setTimeout(() => {
      void thumbnail(clip.source, 960, Math.round(at * 20) / 20)
        .then((p) => alive && setFrame(p))
        .catch(() => {
          if (alive) {
            setFrame(null);
            setFrameFailed(true);
          }
        });
    }, 120);
    return () => {
      alive = false;
      window.clearTimeout(timer);
    };
  }, [open, clip.source, at]);

  const shown: ShownFace[] = useMemo(() => facesAtSecond(spec, at), [spec, at]);

  const toFraction = (e: React.PointerEvent): { x: number; y: number } => {
    const r = area.current?.getBoundingClientRect();
    if (!r) {
      return { x: 0, y: 0 };
    }
    return { x: clamp((e.clientX - r.left) / r.width, 0, 1), y: clamp((e.clientY - r.top) / r.height, 0, 1) };
  };

  const down = (e: React.PointerEvent): void => {
    if (busy) {
      return;
    }
    (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
    drawing.current = toFraction(e);
    moved.current = false;
    setBox(null);
  };
  const move = (e: React.PointerEvent): void => {
    const origin = drawing.current;
    if (!origin) {
      return;
    }
    const p = toFraction(e);
    if (Math.abs(p.x - origin.x) > 0.012 || Math.abs(p.y - origin.y) > 0.012) {
      moved.current = true;
    }
    if (moved.current) {
      setBox({ x: Math.min(origin.x, p.x), y: Math.min(origin.y, p.y), w: Math.abs(p.x - origin.x), h: Math.abs(p.y - origin.y) });
    }
  };
  const up = (e: React.PointerEvent): void => {
    const origin = drawing.current;
    drawing.current = null;
    if (!origin) {
      return;
    }
    if (!moved.current) {
      // A click: a box of the finder is taken out, or put back.
      const index = pickFace(shown, origin.x, origin.y);
      const picked = index >= 0 ? shown[index] : undefined;
      if (picked) {
        onChange(toggleRemoved(spec, picked.track.id));
      }
      return;
    }
    setBox((b) => (b && (b.w < 0.015 || b.h < 0.015) ? null : b));
    void e;
  };

  const add = async (): Promise<void> => {
    if (!box) {
      return;
    }
    setBusy(true);
    setError(null);
    const handle = rpc<{ spec: FaceBlurSpec; track: FaceTrackData }>('faceblur.addRegion', { project, clipId: clip.id, at, box });
    call.current = handle;
    try {
      const reply = await handle.promise;
      onChange(reply.spec);
      setBox(null);
    } catch (e) {
      if (!isCancelled(e)) {
        setError(errorMessage(e));
      }
    } finally {
      setBusy(false);
      call.current = null;
    }
  };

  const aspect = clip.sourceWidth > 0 && clip.sourceHeight > 0 ? clip.sourceWidth / clip.sourceHeight : 16 / 9;
  const length = Math.max(0.2, visible - 0.1);

  return (
    <Dialog
      open={open}
      onOpenChange={(o) => {
        if (!o) {
          call.current?.cancel();
        }
        onOpenChange(o);
      }}
    >
      <DialogContent title={t('tools.faceBlur.dialogTitle')} description={t('tools.faceBlur.dialogDescription')} className="w-[min(720px,calc(100vw-48px))] p-6">
        <div className="space-y-4" data-testid="faceblur-dialog">
          <div className="mx-auto overflow-hidden rounded-xl bg-black ring-1 ring-border" style={{ aspectRatio: aspect, width: `min(100%, calc(52vh * ${aspect}))` }}>
            <div ref={area} className="relative size-full touch-none select-none" onPointerDown={down} onPointerMove={move} onPointerUp={up} onPointerCancel={up} style={{ cursor: 'crosshair' }} data-testid="faceblur-area">
              {frame ? <img src={fileUrl(frame)} alt={t('tools.faceBlur.frameAlt')} draggable={false} className="pointer-events-none absolute inset-0 size-full object-fill" /> : frameFailed ? null : <Skeleton className="absolute inset-0 rounded-none" />}
              {shown.map((s) => (
                <div
                  key={s.track.id}
                  data-testid={`faceblur-box-${s.track.id}`}
                  data-hidden={s.hidden}
                  className={cn('pointer-events-none absolute grid place-items-center rounded-[40%] border-2', s.hidden ? 'border-accent bg-accent/20' : 'border-dashed border-white/80 bg-transparent')}
                  style={{ left: `${(s.face.x - s.face.w / 2) * 100}%`, top: `${(s.face.y - s.face.h / 2) * 100}%`, width: `${s.face.w * 100}%`, height: `${s.face.h * 100}%` }}
                >
                  {s.hidden ? <EyeOff className="size-4 text-white drop-shadow" /> : <Eye className="size-4 text-white drop-shadow" />}
                </div>
              ))}
              {box ? <div className={cn('pointer-events-none absolute rounded-md border-2 border-accent bg-accent/15', busy && 'animate-pulse motion-reduce:animate-none')} style={{ left: `${box.x * 100}%`, top: `${box.y * 100}%`, width: `${box.w * 100}%`, height: `${box.h * 100}%` }} /> : null}
            </div>
          </div>
          {video ? (
            <div className="flex items-center gap-3">
              <span className="w-28 shrink-0 text-sm text-muted-foreground">{t('tools.faceBlur.moment')}</span>
              <Slider aria-label={t('tools.faceBlur.moment')} min={0} max={length} step={0.05} value={[Math.min(local, length)]} disabled={busy} onValueChange={([v]) => setLocal(v ?? 0)} />
              <span className="w-14 shrink-0 text-right text-sm tabular text-muted-foreground">{t('common.seconds_short', { value: seconds1(local) })}</span>
            </div>
          ) : null}
          <p className="text-xs text-muted-foreground">
            {shown.length === 0 ? t('tools.faceBlur.momentNone') : t('tools.faceBlur.momentCount', { hidden: shown.filter((s) => s.hidden).length, count: shown.length })}
            {video ? ` ${t('tools.faceBlur.momentFollow')}` : ''}
          </p>
          {error ? (
            <p role="alert" className="text-sm text-destructive">
              {t('tools.faceBlur.addFailed', { message: error })}
            </p>
          ) : null}
          <div className="flex justify-end gap-2">
            <Button variant="secondary" onClick={() => onOpenChange(false)}>
              {t('tools.redEye.done')}
            </Button>
            <Button variant="primary" disabled={!box || busy} onClick={() => void add()} data-testid="faceblur-add">
              {busy ? <Spinner /> : <Plus />} {busy ? t('tools.faceBlur.following') : t('tools.faceBlur.addZone')}
            </Button>
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}
