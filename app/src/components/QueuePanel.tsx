import { ArrowDown, ArrowUp, CheckCircle2, CircleAlert, FolderOpen, ListTodo, Pause, Play, RotateCcw, Sparkles, X } from 'lucide-react';
import * as React from 'react';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Progress } from '@/components/ui/progress';
import { Tip } from '@/components/ui/tooltip';
import { PowerOption } from '@/components/PowerOption';
import { durationText, totalEstimate, type TimeEstimate } from '@/lib/estimate';
import { useJobs } from '@/lib/jobs';
import { activeCount, isFinished, type QueueJob } from '@/lib/queue';
import { cn } from '@/lib/utils';

/** Header button with the number of jobs waiting or running. */
export function QueueButton({ iconOnly = false }: { iconOnly?: boolean }): React.JSX.Element {
  const { queue, setPanelOpen } = useJobs();
  const count = activeCount(queue);
  return (
    <Tip label="Los vídeos, discos y limpiezas que esperan su turno">
      <Button variant="outline" size={iconOnly ? 'icon' : 'default'} aria-label={count > 0 ? `Cola, ${String(count)} pendientes` : 'Cola'} className="relative" onClick={() => setPanelOpen(true)}>
        <ListTodo />
        {iconOnly ? null : 'Cola'}
        {count > 0 ? (
          <span data-testid="queue-count" className="absolute -right-1.5 -top-1.5 grid h-5 min-w-5 place-items-center rounded-full bg-accent px-1 text-[11px] font-semibold leading-none text-accent-foreground tabular">
            {count}
          </span>
        ) : null}
      </Button>
    </Tip>
  );
}

const STATE_TEXT: Record<QueueJob['state'], string> = {
  pending: 'Esperando',
  running: 'Trabajando',
  done: 'Hecho',
  failed: 'No ha podido hacerse',
  cancelled: 'Cancelado',
  interrupted: 'Interrumpido',
};

function JobRow({ job, index, last, eta }: { job: QueueJob; index: number; last: number; eta: TimeEstimate }): React.JSX.Element {
  const { move, remove, retry, cancelRunning } = useJobs();
  const pending = job.state === 'pending';
  const left = job.state === 'running' ? Math.max(0, eta.seconds * (1 - job.progress)) : eta.seconds;
  return (
    <li className="rounded-lg bg-raised px-3 py-2.5" data-testid="queue-job" data-state={job.state}>
      <div className="flex min-h-8 items-center gap-3">
        <span className="shrink-0" aria-hidden>
          {job.state === 'done' ? <CheckCircle2 className="size-4 text-accent-text" /> : job.state === 'running' ? <span className="breathe block size-4 rounded-full border-2 border-accent" /> : job.state === 'pending' ? <span className="block size-4 rounded-full border-2 border-border" /> : <CircleAlert className="size-4 text-destructive" />}
        </span>
        <span className="min-w-0 flex-1">
          <span className="block truncate text-sm font-medium">{job.title}</span>
          <span className="block truncate text-xs text-muted-foreground">{job.detail}</span>
        </span>
        <span className={cn('shrink-0 text-xs tabular', job.state === 'failed' || job.state === 'cancelled' || job.state === 'interrupted' ? 'text-destructive' : 'text-muted-foreground')}>
          {job.state === 'pending' || job.state === 'running' ? `${STATE_TEXT[job.state]} · ${eta.approx ? 'aprox. ' : ''}${durationText(left)}` : job.state === 'done' && job.seconds ? `Hecho en ${durationText(job.seconds)}` : STATE_TEXT[job.state]}
        </span>
        {pending ? (
          <>
            <button type="button" aria-label={`Subir ${job.title}`} disabled={index === 0} onClick={() => move(job.id, -1)} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-foreground disabled:opacity-30">
              <ArrowUp className="size-3.5" />
            </button>
            <button type="button" aria-label={`Bajar ${job.title}`} disabled={index === last} onClick={() => move(job.id, 1)} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-foreground disabled:opacity-30">
              <ArrowDown className="size-3.5" />
            </button>
          </>
        ) : null}
        {job.state === 'running' ? (
          <Button variant="ghost" className="h-8 px-3" onClick={cancelRunning}>
            Cancelar
          </Button>
        ) : null}
        {job.state === 'failed' || job.state === 'cancelled' || job.state === 'interrupted' ? (
          <button type="button" aria-label={`Volver a intentar ${job.title}`} onClick={() => retry(job.id)} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-foreground">
            <RotateCcw className="size-3.5" />
          </button>
        ) : null}
        {job.state === 'done' && job.output ? (
          <button type="button" aria-label={`Mostrar ${job.title} en la carpeta`} onClick={() => window.muninn.showInFolder(job.output!)} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-foreground">
            <FolderOpen className="size-3.5" />
          </button>
        ) : null}
        {job.state !== 'running' ? (
          <button type="button" aria-label={`Quitar ${job.title}`} onClick={() => remove(job.id)} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-destructive">
            <X className="size-3.5" />
          </button>
        ) : null}
      </div>
      {job.state === 'running' ? <Progress className="mt-2" value={job.progress} label={`Progreso de ${job.title}`} /> : null}
      {job.error && job.state !== 'running' ? <p className="mt-1.5 select-text pl-7 text-xs text-destructive">{job.error}</p> : null}
    </li>
  );
}

/** The queue: what is waiting, running and done, with the time each takes and the total. */
export function QueuePanel(): React.JSX.Element {
  const { queue, panelOpen, setPanelOpen, pause, resume, clearFinished, estimate, setCleanOpen } = useJobs();
  const etas = queue.jobs.map((j) => estimate(j.input));
  const open = queue.jobs.filter((j) => !isFinished(j));
  const remaining = queue.jobs.flatMap((j, i) => (isFinished(j) ? [] : [{ ...etas[i]!, seconds: j.state === 'running' ? etas[i]!.seconds * (1 - j.progress) : etas[i]!.seconds }]));
  const total = totalEstimate(remaining);
  const waiting = queue.jobs.some((j) => j.state === 'pending');
  const finished = queue.jobs.some(isFinished);
  return (
    <Dialog open={panelOpen} onOpenChange={setPanelOpen}>
      <DialogContent title="Cola de trabajos" description="Se hacen de uno en uno. Puedes seguir con tu película mientras tanto." bodyClassName="flex min-h-0 flex-1 flex-col" className="flex h-[min(640px,calc(100vh-48px))] w-[min(640px,calc(100vw-48px))] flex-col" data-testid="queue-panel">
        {queue.paused && waiting ? (
          <div className="mb-3 flex items-center justify-between gap-3 rounded-lg border border-border px-3 py-2 text-sm" data-testid="queue-paused">
            <span>La cola está en pausa. No empezará nada hasta que la reanudes.</span>
            <Button variant="primary" className="h-8 px-3" onClick={resume}>
              Reanudar
            </Button>
          </div>
        ) : null}
        <div className="-mr-3 min-h-0 flex-1 overflow-y-auto pr-3">
          {queue.jobs.length === 0 ? (
            <div className="grid h-full place-items-center text-center text-sm text-muted-foreground">
              <p>
                No hay nada en la cola.
                <br />
                Usa «Añadir a la cola» al exportar, grabar o limpiar un archivo.
              </p>
            </div>
          ) : (
            <ul className="space-y-1.5">
              {queue.jobs.map((j, i) => (
                <JobRow key={j.id} job={j} index={i} last={queue.jobs.length - 1} eta={etas[i]!} />
              ))}
            </ul>
          )}
        </div>
        <div className="mt-4 shrink-0 space-y-3 border-t border-border pt-4">
          {open.length > 0 ? (
            <p className="text-xs text-muted-foreground tabular" data-testid="queue-total">
              Total: {total.approx ? 'aprox. ' : ''}
              {durationText(total.seconds)}
            </p>
          ) : null}
          <PowerOption />
          <div className="flex items-center justify-end gap-2">
            <Button variant="ghost" className="mr-auto" onClick={() => setCleanOpen(true)}>
              <Sparkles /> Limpiar un archivo…
            </Button>
            {finished ? (
              <Button variant="ghost" onClick={clearFinished}>
                Quitar los terminados
              </Button>
            ) : null}
            {queue.paused ? (
              <Button variant="secondary" disabled={!waiting} onClick={resume}>
                <Play /> Reanudar
              </Button>
            ) : (
              <Button variant="secondary" disabled={open.length === 0} onClick={pause}>
                <Pause /> Pausar
              </Button>
            )}
            <Button variant="primary" onClick={() => setPanelOpen(false)}>
              Cerrar
            </Button>
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}
