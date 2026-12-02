import * as React from 'react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { Brand } from '@/components/Brand';
import { Button } from '@/components/ui/button';
import { Progress } from '@/components/ui/progress';
import { listFolder, runPool, spread, thumbnail } from '@/lib/media';
import { fileUrl, isCancelled } from '@/lib/rpc';
import type { Loaded, Progress as ProgressEvent } from '@/lib/types';
import { cn } from '@/lib/utils';

/** Weight of every stage in the whole bar, in the order the server runs them. */
const STAGES: { id: string; weight: number; title: string; unit?: [string, string] }[] = [
  { id: 'probing', weight: 0.04, title: 'Mirando lo que hay en la carpeta…' },
  { id: 'hashing', weight: 0.08, title: 'Reconociendo tus archivos…' },
  { id: 'photos', weight: 0.4, title: 'Buscando las mejores fotos…', unit: ['foto', 'fotos'] },
  { id: 'people', weight: 0.03, title: 'Reconociendo a quién sale en cada foto…' },
  { id: 'duplicates', weight: 0.03, title: 'Quitando fotos repetidas…' },
  { id: 'videos', weight: 0.1, title: 'Buscando los mejores momentos de tus vídeos…', unit: ['vídeo', 'vídeos'] },
  { id: 'places', weight: 0.01, title: 'Averiguando dónde fue…' },
  { id: 'music', weight: 0.08, title: 'Escuchando el ritmo de la música…', unit: ['canción', 'canciones'] },
  { id: 'directing', weight: 0.03, title: 'Montando la película…' },
  { id: 'proxies', weight: 0.14, title: 'Preparando la vista previa…', unit: ['clip', 'clips'] },
  { id: 'audio', weight: 0.06, title: 'Mezclando el sonido…' },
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
  const [progress, setProgress] = useState({ stage: 'probing', fraction: 0, done: 0, total: 0 });
  const [thumbs, setThumbs] = useState<(string | undefined)[]>([]);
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
            const t = await thumbnail(p, 200);
            if (!cancelled) {
              setThumbs((prev) => {
                const next = [...prev];
                next[i] = t;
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
      return `${progress.done} de ${progress.total} ${progress.total === 1 ? stage.unit[0] : stage.unit[1]}`;
    }
    return '';
  }, [stage, progress.done, progress.total]);

  return (
    <div className="screen-in flex h-full flex-col px-12 pb-8 pt-5">
      <header className="flex h-12 items-center">
        <Brand />
      </header>
      <div className="mx-auto flex w-full max-w-[720px] flex-1 flex-col items-center justify-center gap-8">
        {thumbs.length > 0 ? (
          <div className="grid w-full grid-cols-9 gap-1.5" aria-hidden="true">
            {thumbs.map((t, i) => (
              <div key={i} className={cn('aspect-square overflow-hidden rounded-lg bg-raised', i >= revealed && 'opacity-40')}>
                {t && i < revealed ? <img src={fileUrl(t)} alt="" className="pop-in size-full object-cover" /> : null}
              </div>
            ))}
          </div>
        ) : null}
        <div className="w-full space-y-4 text-center">
          <p className="text-sm text-muted-foreground">{job.title}</p>
          <h1 className="font-display text-[clamp(26px,3vw,36px)] font-semibold tracking-tight" aria-live="polite">
            {stage.title}
          </h1>
          <div className="mx-auto w-full max-w-[560px] space-y-3">
            <Progress value={progress.fraction} label="Progreso" />
            <div className="flex h-5 justify-between text-sm text-muted-foreground tabular">
              <span>{detail}</span>
              <span>{Math.round(progress.fraction * 100)} %</span>
            </div>
          </div>
        </div>
        <Button variant="ghost" onClick={() => handle.current?.cancel()}>
          Cancelar
        </Button>
      </div>
    </div>
  );
}
