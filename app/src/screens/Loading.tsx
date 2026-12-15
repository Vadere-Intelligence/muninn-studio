import * as React from 'react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { Brand } from '@/components/Brand';
import { Button } from '@/components/ui/button';
import { Progress } from '@/components/ui/progress';
import { Skeleton } from '@/components/ui/skeleton';
import { Spinner } from '@/components/ui/spinner';
import { f, tDynamic, useT } from '@/lib/i18n';
import { listFolder, runPool, spread, thumbnail } from '@/lib/media';
import { fileUrl, isCancelled } from '@/lib/rpc';
import type { Loaded, Progress as ProgressEvent } from '@/lib/types';
import { cn } from '@/lib/utils';

/** Weight of every stage in the whole bar, in the order the server runs them. */
const STAGES: { id: string; weight: number; unit?: 'photos' | 'videos' | 'songs' | 'clips' }[] = [
  { id: 'probing', weight: 0.04 },
  { id: 'hashing', weight: 0.08 },
  { id: 'photos', weight: 0.4, unit: 'photos' },
  { id: 'people', weight: 0.03 },
  { id: 'duplicates', weight: 0.03 },
  { id: 'videos', weight: 0.1, unit: 'videos' },
  { id: 'places', weight: 0.01 },
  { id: 'music', weight: 0.08, unit: 'songs' },
  { id: 'directing', weight: 0.03 },
  { id: 'proxies', weight: 0.14, unit: 'clips' },
  { id: 'audio', weight: 0.06 },
];

export interface Job {
  /** Unique per request: two jobs of the same kind are still two screens (the second one must run, not reuse the first). */
  id: string;
  /** The project file an "open" job opens. */
  path?: string;
  title: string;
  /** Folder whose photos fill the mosaic while the job runs. */
  mosaicFolder: string | null;
  run: (onProgress: (p: ProgressEvent) => void) => { promise: Promise<Loaded>; cancel: () => void };
}

interface Props {
  job: Job;
  onDone: (loaded: Loaded) => void;
  onCancel: () => void;
  /** The error as it came: the app turns it into plain Spanish (`friendlyError`) and keeps the original for the details. */
  onError: (error: unknown) => void;
}

const TILES = 36;

export function Loading({ job, onDone, onCancel, onError }: Props): React.JSX.Element {
  const { t } = useT();
  const [progress, setProgress] = useState({ stage: 'probing', fraction: 0, done: 0, total: 0 });
  const [thumbs, setThumbs] = useState<(string | undefined)[]>([]);
  /** «Cancelar» was pressed: the engine lets go of what it is doing (a video half read) a moment later. */
  const [cancelling, setCancelling] = useState(false);
  const best = useRef(0);
  const handle = useRef<{ cancel: () => void } | null>(null);

  useEffect(() => {
    let alive = true;
    const finished = new Map<string, number>();
    const call = job.run((p) => {
      if (!alive) {
        return;
      }
      const index = STAGES.findIndex((s) => s.id === p.stage);
      if (index < 0) {
        return;
      }
      const inner = p.total > 0 ? Math.min(1, p.done / p.total) : 0;
      finished.set(p.stage, inner);
      let sum = 0;
      for (let i = 0; i < index; i++) {
        sum += STAGES[i]?.weight ?? 0;
      }
      const overall = Math.max(best.current, sum + (STAGES[index]?.weight ?? 0) * inner);
      best.current = overall;
      setProgress({ stage: p.stage, fraction: overall, done: p.done, total: p.total });
    });
    handle.current = call;
    let settled = false;
    call.promise.then(
      (loaded) => {
        settled = true;
        if (alive) {
          onDone(loaded);
        }
      },
      (e: unknown) => {
        settled = true;
        if (!alive) {
          return;
        }
        if (isCancelled(e)) {
          onCancel();
        } else {
          onError(e);
        }
      },
    );
    return () => {
      alive = false;
      // Leaving the screen (another project opened meanwhile) stops the work on the server: an analysis can take minutes.
      if (!settled) {
        call.cancel();
      }
    };
    // The job is fixed for the lifetime of this screen.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => {
    if (!job.mosaicFolder) {
      return;
    }
    let cancelled = false;
    void listFolder(job.mosaicFolder)
      .then(async (l) => {
        const picks = spread(l.photos, TILES);
        setThumbs(new Array<string | undefined>(picks.length).fill(undefined));
        await runPool(
          picks,
          3,
          async (p, i) => {
            const thumb = await thumbnail(p, 200);
            if (!cancelled) {
              setThumbs((prev) => {
                const next = [...prev];
                next[i] = thumb;
                return next;
              });
            }
          },
          () => cancelled,
        );
      })
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [job.mosaicFolder]);

  const stage = STAGES.find((s) => s.id === progress.stage) ?? STAGES[0]!;
  const revealed = Math.ceil(Math.min(1, progress.fraction / 0.8) * thumbs.length);
  const detail = useMemo(() => {
    if (stage.unit && progress.total > 1) {
      return t(`start.loading.units.${stage.unit}`, { done: progress.done, total: progress.total, count: progress.total });
    }
    return '';
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [stage, progress.done, progress.total, t]);

  return (
    <div className="screen-in flex h-full flex-col px-12 pb-8 pt-5">
      <header className="flex h-12 items-center">
        <Brand />
      </header>
      <div className="mx-auto flex w-full max-w-[720px] flex-1 flex-col items-center justify-center gap-8">
        {thumbs.length > 0 ? (
          <div className="grid w-full grid-cols-9 gap-1.5" aria-hidden="true">
            {thumbs.map((thumb, i) => (
              <div key={i} className={cn('aspect-square overflow-hidden rounded-lg bg-raised', i >= revealed && 'opacity-40')}>
                {thumb && i < revealed ? <img src={fileUrl(thumb)} alt="" className="pop-in size-full object-cover" /> : i < revealed ? <Skeleton className="size-full" /> : null}
              </div>
            ))}
          </div>
        ) : null}
        <div className="w-full space-y-4 text-center">
          <p className="text-sm text-muted-foreground">{job.title}</p>
          <h1 className="font-display text-[clamp(26px,3vw,36px)] font-semibold tracking-tight" aria-live="polite">
            {tDynamic(`start.loading.stage.${stage.id}`, stage.id)}
          </h1>
          <div className="mx-auto w-full max-w-[560px] space-y-3">
            <Progress value={progress.fraction} label={t('start.loading.progress')} />
            <div className="flex h-5 justify-between text-sm text-muted-foreground tabular">
              <span>{detail}</span>
              <span>{f.percent(progress.fraction)}</span>
            </div>
          </div>
        </div>
        <Button
          variant="ghost"
          disabled={cancelling}
          onClick={() => {
            setCancelling(true);
            handle.current?.cancel();
          }}
        >
          {cancelling ? <Spinner /> : null}
          {cancelling ? t('misc.working.cancelling') : t('start.loading.cancel')}
        </Button>
      </div>
    </div>
  );
}
