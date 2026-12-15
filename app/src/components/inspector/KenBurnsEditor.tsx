import { naturalSeconds } from 'muninn-renderer';
import { GripVertical, Plus, ScanFace, Timer, Trash2 } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Spinner } from '@/components/ui/spinner';
import { Select } from '@/components/ui/select';
import { CAMERA_PRESETS, facesMove, HOLDS, insertAfter, pointName, pointsOf, presetOf, reorder, smooth, SPEEDS, speedIdOf, withPoints, type CameraPoint } from '@/lib/camera';
import { useCameraEdit } from '@/lib/cameraEdit';
import { fileUrl, rpc } from '@/lib/rpc';
import type { Clip, KenBurns, Rect } from '@/lib/types';
import { cn } from '@/lib/utils';
import { f, t, useT } from '@/lib/i18n';

const seconds = (s: number): string => t('common.seconds_short', { value: f.number(s, 1) });

/** What the camera sees at `rect`: the picture seen through that window, in the film's frame. */
function Framed({ clip, thumbnail, rect, aspect, className }: { clip: Clip; thumbnail: string | null; rect: Rect; aspect: number; className?: string }): React.JSX.Element {
  const w = Math.max(0.05, rect.w);
  const h = Math.max(0.05, rect.h);
  return (
    <div className={cn('relative overflow-hidden rounded-md bg-black ring-1 ring-border', className)} style={{ aspectRatio: String(aspect) }}>
      {thumbnail ? (
        <div className="absolute" style={{ width: `${100 / w}%`, height: `${100 / h}%`, left: `${(-rect.x / w) * 100}%`, top: `${(-rect.y / h) * 100}%` }}>
          {clip.fit === 'contain-blur' ? <img src={fileUrl(thumbnail)} alt="" className="absolute inset-0 size-full scale-125 object-cover opacity-60 blur-md" draggable={false} /> : null}
          <img src={fileUrl(thumbnail)} alt="" className={cn('absolute inset-0 size-full', clip.fit === 'cover' ? 'object-cover' : 'object-contain')} draggable={false} />
        </div>
      ) : null}
    </div>
  );
}

interface Props {
  clip: Clip;
  thumbnail: string | null;
  value: KenBurns;
  onChange: (kb: KenBurns) => void;
  /** Width over height of the film's picture (16:9 unless the film has another canvas). */
  frameAspect?: number;
  /** Size of the film's picture, to put the faces in the frame. */
  output?: { width: number; height: number };
  /** Seconds the clip is on screen that are not its own (the half of each transition that covers it). */
  overlap?: number;
  /** Sets the length of the photo and locks it. */
  onFitDuration?: (visibleSeconds: number) => void;
}

/**
 * The camera path of a photo: a list of points with the speed of the stretch that arrives at each and a pause on it.
 * The frame of the selected point is edited on the big preview (CameraLayer).
 */
export function KenBurnsEditor({ clip, thumbnail, value, onChange, frameAspect = 16 / 9, output, overlap = 0, onFitDuration }: Props): React.JSX.Element {
  const { t } = useT();
  const camera = useCameraEdit();
  const points = pointsOf(value);
  const selected = camera.target && camera.target.clipId === clip.id ? Math.min(camera.target.index, points.length - 1) : 0;
  const [dragging, setDragging] = useState<number | null>(null);
  const [over, setOver] = useState<number | null>(null);
  const [faces, setFaces] = useState<'idle' | 'busy' | 'none'>('idle');
  const preset = presetOf(value);
  const { setTarget } = camera;

  useEffect(() => {
    setTarget(clip.id, 0);
    return () => setTarget(null);
  }, [clip.id, setTarget]);

  const pick = (index: number): void => setTarget(clip.id, index);
  const change = (next: CameraPoint[], index = selected): void => {
    onChange(withPoints(value, next));
    pick(index);
  };
  const patch = (index: number, part: Partial<CameraPoint>): void => change(points.map((p, i) => (i === index ? { ...p, ...part } : p)));
  const natural = naturalSeconds(smooth(value));

  const goToFaces = async (): Promise<void> => {
    setFaces('busy');
    try {
      const r = await rpc<{ faces: Rect[] }>('photo.faces', { path: clip.source, sourceWidth: clip.sourceWidth, sourceHeight: clip.sourceHeight, outputWidth: output?.width ?? 1920, outputHeight: output?.height ?? 1080, fit: clip.fit }).promise;
      const move = facesMove(r.faces);
      if (!move) {
        setFaces('none');
        return;
      }
      setFaces('idle');
      onChange(move);
      pick(1);
    } catch {
      setFaces('none');
    }
  };

  return (
    <div className="space-y-3">
      <div className="grid grid-cols-4 gap-1.5" role="group" aria-label={t('inspector.camera.moves')}>
        {CAMERA_PRESETS.map((p) => (
          <button
            key={p.id}
            type="button"
            title={p.hint}
            aria-pressed={preset?.id === p.id}
            onClick={() => {
              onChange(smooth({ ...p.move }));
              pick(0);
            }}
            className={cn('h-9 truncate rounded-lg px-1.5 text-xs font-medium transition-colors', preset?.id === p.id ? 'bg-accent text-accent-foreground' : 'bg-raised text-muted-foreground hover:text-foreground')}
          >
            {p.label}
          </button>
        ))}
      </div>
      {clip.kind === 'photo' ? (
        <div className="space-y-1">
          <Button variant="outline" className="w-full" disabled={faces === 'busy'} onClick={() => void goToFaces()}>
            {faces === 'busy' ? <Spinner /> : <ScanFace />} {faces === 'busy' ? t('inspector.camera.searching') : t('inspector.camera.goToFaces')}
          </Button>
          {faces === 'none' ? <p className="text-xs text-muted-foreground">{t('inspector.camera.noFaces')}</p> : null}
        </div>
      ) : null}

      <ol className="space-y-1.5" aria-label={t('inspector.camera.points')}>
        {points.map((point, i) => {
          const isSelected = i === selected;
          return (
            <li
              key={i}
              data-testid={`camera-point-${i}`}
              aria-current={isSelected ? 'true' : undefined}
              onDragOver={(e) => {
                if (dragging !== null) {
                  e.preventDefault();
                  setOver(i);
                }
              }}
              onDrop={(e) => {
                e.preventDefault();
                if (dragging !== null && dragging !== i) {
                  change(reorder(points, dragging, i), i);
                }
                setDragging(null);
                setOver(null);
              }}
              className={cn('rounded-xl border p-2 transition-colors', isSelected ? 'border-accent bg-accent/10' : 'border-border bg-raised/60', over === i && dragging !== i && 'ring-2 ring-accent')}
            >
              <div className="flex items-center gap-2">
                <span
                  draggable
                  role="presentation"
                  title={t('inspector.camera.dragToReorder')}
                  onDragStart={(e) => {
                    e.dataTransfer.effectAllowed = 'move';
                    e.dataTransfer.setData('text/plain', String(i));
                    setDragging(i);
                  }}
                  onDragEnd={() => {
                    setDragging(null);
                    setOver(null);
                  }}
                  className="grid size-6 shrink-0 cursor-grab place-items-center rounded text-muted-foreground hover:text-foreground active:cursor-grabbing"
                >
                  <GripVertical className="size-4" />
                </span>
                <button type="button" onClick={() => pick(i)} aria-label={t('inspector.camera.edit', { name: pointName(i, points.length) })} className="flex min-w-0 flex-1 items-center gap-2.5 text-left">
                  <Framed clip={clip} thumbnail={thumbnail} rect={point.rect} aspect={frameAspect} className="h-9 shrink-0" />
                  <span className="truncate text-sm font-medium">{pointName(i, points.length)}</span>
                </button>
                {points.length > 2 ? (
                  <button
                    type="button"
                    aria-label={t('inspector.camera.remove', { name: pointName(i, points.length) })}
                    title={t('inspector.camera.removePoint')}
                    onClick={() => change(points.filter((_, j) => j !== i), Math.min(selected, points.length - 2))}
                    className="grid size-7 shrink-0 place-items-center rounded-md text-muted-foreground transition-colors hover:bg-raised hover:text-destructive"
                  >
                    <Trash2 className="size-4" />
                  </button>
                ) : null}
              </div>
              <div className="mt-2 flex min-w-0 items-center gap-2">
                {i > 0 ? (
                  <div className="flex h-7 flex-1 items-center gap-0.5 rounded-md bg-raised p-0.5" role="group" aria-label={t('inspector.camera.speedTo', { name: pointName(i, points.length) })}>
                    {SPEEDS.map((s) => (
                      <button
                        key={s.id}
                        type="button"
                        aria-pressed={speedIdOf(point.speed) === s.id}
                        onClick={() => patch(i, { speed: s.value })}
                        className={cn('h-6 min-w-0 flex-1 rounded px-0 text-xs font-medium transition-colors', speedIdOf(point.speed) === s.id ? 'bg-surface text-foreground shadow-sm' : 'text-muted-foreground hover:text-foreground')}
                      >
                        {s.label}
                      </button>
                    ))}
                  </div>
                ) : (
                  <span className="min-w-0 flex-1 truncate text-xs text-muted-foreground">{t('inspector.camera.startsHere')}</span>
                )}
                <span className="shrink-0 text-xs text-muted-foreground">{t('inspector.camera.hold')}</span>
                <Select
                  size="sm"
                  label={t('inspector.camera.holdAt', { name: pointName(i, points.length) })}
                  value={String(point.hold)}
                  onChange={(v) => patch(i, { hold: Number(v) })}
                  options={HOLDS.map((h) => ({ value: String(h), label: seconds(h) }))}
                  className="w-[4.75rem] shrink-0"
                />
              </div>
            </li>
          );
        })}
      </ol>

      <div className="flex items-center justify-between gap-2">
        <Button variant="outline" onClick={() => change(insertAfter(points, selected), selected + 1)}>
          <Plus /> {t('inspector.camera.addPoint')}
        </Button>
        <p className="text-right text-xs text-muted-foreground">{t('inspector.camera.dragHint')}</p>
      </div>

      {onFitDuration ? (
        <div className="space-y-1 border-t border-border pt-3">
          <Button variant="outline" className="w-full" onClick={() => onFitDuration(Math.min(60, Math.max(1, Math.round((natural - overlap) * 10) / 10)))}>
            <Timer /> {t('inspector.camera.fit')}
          </Button>
          <p className="text-xs text-muted-foreground">{t('inspector.camera.fitHint', { seconds: seconds(natural) })}</p>
        </div>
      ) : null}
    </div>
  );
}
