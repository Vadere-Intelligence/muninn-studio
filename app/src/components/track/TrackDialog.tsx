import { Crosshair } from 'lucide-react';
import * as React from 'react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Select } from '@/components/ui/select';
import { Skeleton } from '@/components/ui/skeleton';
import { Slider } from '@/components/ui/slider';
import { Spinner } from '@/components/ui/spinner';
import { seconds1, visibleSeconds } from '@/lib/edit';
import { baseName } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { thumbnail } from '@/lib/media';
import { errorMessage, fileUrl, isCancelled, rpc, type CallHandle } from '@/lib/rpc';
import { sampleKeyframes, sourceOffset, sourceSecond, type TrackSpec } from '@/lib/track';
import type { Clip, Film, Project } from '@/lib/types';
import { cn } from '@/lib/utils';

interface Box {
  x: number;
  y: number;
  w: number;
  h: number;
}

export interface TrackDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  project: Project;
  film: Film;
  /** `draw`: choose an object and follow it. `fix`: put the object where it really is at one moment. */
  mode: 'draw' | 'fix';
  /** Scene to start with. */
  clipId: string;
  /** Seconds of film where each scene starts. */
  clipStarts: Map<string, number>;
  /** Playhead, in film seconds. */
  time: number;
  /** The track to correct (`fix` mode). */
  track?: TrackSpec | null;
  onTracked: (track: TrackSpec, clip: Clip) => void;
  onFixed: (offset: number, x: number, y: number) => void;
}

const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));

/** A still of the video where the user draws a box around the object (or, to correct, clicks where it is). */
export function TrackDialog({ open, onOpenChange, project, film, mode, clipId, clipStarts, time, track, onTracked, onFixed }: TrackDialogProps): React.JSX.Element {
  const { t } = useT();
  const videos = film.tracks.visual.filter((c) => c.kind === 'video');
  const [chosen, setChosen] = useState(clipId);
  const clip = videos.find((c) => c.id === chosen) ?? videos[0];
  const index = clip ? film.tracks.visual.indexOf(clip) : -1;
  const length = clip && index >= 0 ? visibleSeconds(film, index) : 1;
  const [local, setLocal] = useState(0);
  const [frame, setFrame] = useState<string | null>(null);
  const [box, setBox] = useState<Box | null>(null);
  const [point, setPoint] = useState<{ x: number; y: number } | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const area = useRef<HTMLDivElement>(null);
  const drawing = useRef<{ x: number; y: number } | null>(null);
  const call = useRef<CallHandle<unknown> | null>(null);

  // Each time it opens: the scene under the playhead (or the one asked for) and the moment of the playhead.
  useEffect(() => {
    if (!open) {
      return;
    }
    const wanted = videos.find((c) => c.id === clipId) ?? videos[0];
    setChosen(wanted?.id ?? '');
    const at = wanted ? time - (clipStarts.get(wanted.id) ?? 0) : 0;
    setLocal(clamp(at, 0, Math.max(0, (wanted ? visibleSeconds(film, film.tracks.visual.indexOf(wanted)) : 1) - 0.1)));
    setBox(null);
    setPoint(null);
    setError(null);
    setBusy(false);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open]);

  const sourceAt = clip ? sourceSecond(clip, local) : 0;
  useEffect(() => {
    if (!open || !clip) {
      return;
    }
    let alive = true;
    const timer = window.setTimeout(() => {
      void thumbnail(clip.source, 960, Math.round(sourceAt * 20) / 20)
        .then((p) => alive && setFrame(p))
        .catch(() => alive && setFrame(null));
    }, 120);
    return () => {
      alive = false;
      window.clearTimeout(timer);
    };
  }, [open, clip, sourceAt]);

  // In `fix` mode the marker starts where the tracker believes the object is.
  const guess = useMemo(() => {
    if (mode !== 'fix' || !clip || !track) {
      return null;
    }
    return sampleKeyframes(track.keyframes, sourceOffset(clip, track, local));
  }, [mode, clip, track, local]);
  useEffect(() => {
    setPoint(guess);
  }, [guess?.x, guess?.y]); // eslint-disable-line react-hooks/exhaustive-deps

  if (!clip) {
    return (
      <Dialog open={open} onOpenChange={onOpenChange}>
        <DialogContent title={t('tools.track.dialogTitle')} description={t('tools.track.dialogNeedVideo')}>
          <p className="text-sm text-muted-foreground">{t('tools.track.dialogNeedVideoBody')}</p>
        </DialogContent>
      </Dialog>
    );
  }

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
    const p = toFraction(e);
    if (mode === 'fix') {
      setPoint(p);
      drawing.current = p;
      return;
    }
    drawing.current = p;
    setBox({ x: p.x, y: p.y, w: 0, h: 0 });
  };
  const move = (e: React.PointerEvent): void => {
    const origin = drawing.current;
    if (!origin) {
      return;
    }
    const p = toFraction(e);
    if (mode === 'fix') {
      setPoint(p);
      return;
    }
    setBox({ x: Math.min(origin.x, p.x), y: Math.min(origin.y, p.y), w: Math.abs(p.x - origin.x), h: Math.abs(p.y - origin.y) });
  };
  const up = (): void => {
    drawing.current = null;
    setBox((b) => (b && (b.w < 0.02 || b.h < 0.02) ? null : b));
  };

  const run = async (): Promise<void> => {
    if (!box) {
      return;
    }
    setBusy(true);
    setError(null);
    const handle = rpc<{ track: TrackSpec }>('track.start', { project, clipId: clip.id, box, at: local });
    call.current = handle;
    try {
      const reply = await handle.promise;
      onTracked(reply.track, clip);
      onOpenChange(false);
    } catch (e) {
      if (!isCancelled(e)) {
        setError(errorMessage(e));
      }
    } finally {
      setBusy(false);
      call.current = null;
    }
  };

  const fix = (): void => {
    if (point && track) {
      onFixed(sourceOffset(clip, track, local), point.x, point.y);
      onOpenChange(false);
    }
  };

  const aspect = clip.sourceWidth > 0 && clip.sourceHeight > 0 ? clip.sourceWidth / clip.sourceHeight : 16 / 9;
  const title = mode === 'draw' ? t('tools.track.dialogTitle') : t('tools.track.fixTitle');
  const description = mode === 'draw' ? t('tools.track.drawDescription') : t('tools.track.fixDescription');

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
      <DialogContent title={title} description={description} className="w-[min(720px,calc(100vw-48px))] p-6">
        <div className="space-y-4">
          {videos.length > 1 && mode === 'draw' ? (
            <div className="flex items-center justify-between gap-3 text-sm">
              <span>{t('tools.track.video')}</span>
              <Select<string>
                label={t('tools.track.video')}
                value={clip.id}
                disabled={busy}
                onChange={(id) => {
                  setChosen(id);
                  setLocal(0);
                  setBox(null);
                }}
                className="min-w-0 flex-1"
                options={videos.map((v) => ({ value: v.id, label: t('tools.track.sceneOption', { n: film.tracks.visual.indexOf(v) + 1, file: baseName(v.source) }) }))}
              />
            </div>
          ) : null}
          <div className="mx-auto w-full overflow-hidden rounded-xl bg-black ring-1 ring-border" style={{ aspectRatio: aspect, maxHeight: '52vh' }}>
            <div ref={area} className="relative size-full touch-none select-none" onPointerDown={down} onPointerMove={move} onPointerUp={up} onPointerCancel={up} style={{ cursor: 'crosshair' }}>
              {frame ? <img src={fileUrl(frame)} alt={t('tools.track.frameAlt')} draggable={false} className="pointer-events-none absolute inset-0 size-full object-contain" /> : <Skeleton className="absolute inset-0 rounded-none" />}
              {mode === 'draw' && box ? <div className={cn('pointer-events-none absolute rounded-md border-2 border-accent bg-accent/15', busy && 'animate-pulse')} style={{ left: `${box.x * 100}%`, top: `${box.y * 100}%`, width: `${box.w * 100}%`, height: `${box.h * 100}%` }} /> : null}
              {mode === 'fix' && point ? (
                <div className="pointer-events-none absolute -translate-x-1/2 -translate-y-1/2 text-accent drop-shadow" style={{ left: `${point.x * 100}%`, top: `${point.y * 100}%` }}>
                  <Crosshair className="size-9" strokeWidth={1.75} />
                </div>
              ) : null}
              {mode === 'draw' && !box ? <p className="pointer-events-none absolute inset-x-0 bottom-3 text-center text-sm text-white/90 [text-shadow:0_1px_6px_rgba(0,0,0,.8)]">{t('tools.track.dragHint')}</p> : null}
            </div>
          </div>
          <div className="flex items-center gap-3">
            <span className="w-28 shrink-0 text-sm text-muted-foreground">{t('tools.track.moment')}</span>
            <Slider aria-label={t('tools.track.moment')} min={0} max={Math.max(0.2, length - 0.1)} step={0.05} value={[Math.min(local, Math.max(0.2, length - 0.1))]} disabled={busy} onValueChange={([v]) => setLocal(v ?? 0)} />
            <span className="w-14 shrink-0 text-right text-sm tabular text-muted-foreground">{t('common.seconds_short', { value: seconds1(local) })}</span>
          </div>
          <p className="text-xs text-muted-foreground">{mode === 'draw' ? t('tools.track.drawHelp') : t('tools.track.fixHelp')}</p>
          {error ? (
            <p role="alert" className="text-sm text-destructive">
              {t('tools.track.failed', { message: error })}
            </p>
          ) : null}
          <div className="flex justify-end gap-2">
            <Button
              variant="secondary"
              onClick={() => {
                call.current?.cancel();
                onOpenChange(false);
              }}
            >
              {t('common.cancel')}
            </Button>
            {mode === 'draw' ? (
              <Button variant="primary" disabled={!box || busy} onClick={() => void run()}>
                {busy ? <Spinner /> : <Crosshair />} {busy ? t('tools.track.tracking') : t('tools.track.track')}
              </Button>
            ) : (
              <Button variant="primary" disabled={!point} onClick={fix}>
                {t('tools.track.fixHere')}
              </Button>
            )}
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}
