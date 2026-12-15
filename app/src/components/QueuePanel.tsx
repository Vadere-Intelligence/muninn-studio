import { ArrowDown, ArrowUp, CheckCircle2, ChevronRight, CircleAlert, FolderOpen, ListTodo, Pause, Play, RotateCcw, X } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Progress } from '@/components/ui/progress';
import { Spinner } from '@/components/ui/spinner';
import { Tip } from '@/components/ui/tooltip';
import { PowerOption } from '@/components/PowerOption';
import { durationText, totalEstimate, type TimeEstimate } from '@/lib/estimate';
import { t, useT } from '@/lib/i18n';
import { useJobs } from '@/lib/jobs';
import { activeCount, isFinished, type QueueJob } from '@/lib/queue';
import { cn } from '@/lib/utils';

/** Header button with the number of jobs waiting or running. */
export function QueueButton({ iconOnly = false }: { iconOnly?: boolean }): React.JSX.Element {
  const { t } = useT();
  const { queue, setPanelOpen } = useJobs();
  const count = activeCount(queue);
  return (
    <Tip label={t('export.queue.button.tip')}>
      <Button variant="outline" size={iconOnly ? 'icon' : 'default'} aria-label={count > 0 ? t('export.queue.button.labelPending', { count }) : t('export.queue.button.label')} className="relative" onClick={() => setPanelOpen(true)}>
        <ListTodo />
        {iconOnly ? null : t('export.queue.button.label')}
        {count > 0 ? (
          <span data-testid="queue-count" className="absolute -right-1.5 -top-1.5 grid h-5 min-w-5 place-items-center rounded-full bg-accent px-1 text-[11px] font-semibold leading-none text-accent-foreground tabular">
            {count}
          </span>
        ) : null}
      </Button>
    </Tip>
  );
}

function stateText(state: QueueJob['state']): string {
  return t(`export.queue.state.${state}`);
}

function JobRow({ job, index, last, eta }: { job: QueueJob; index: number; last: number; eta: TimeEstimate }): React.JSX.Element {
  const { t } = useT();
  const { move, remove, retry, cancelRunning } = useJobs();
  const pending = job.state === 'pending';
  /** «Cancelar» was pressed; the job says so until it has let go of its files (the rest of the window goes on working). */
  const [stopping, setStopping] = useState(false);
  const left = job.state === 'running' ? Math.max(0, eta.seconds * (1 - job.progress)) : eta.seconds;
  return (
    <li className="rounded-lg bg-raised px-3 py-2.5" data-testid="queue-job" data-state={job.state}>
      <div className="flex min-h-8 items-center gap-3">
        <span className="shrink-0" aria-hidden>
          {job.state === 'done' ? <CheckCircle2 className="size-4 text-accent-text" /> : job.state === 'running' ? <span className="breathe block size-4 rounded-full border-2 border-accent" /> : job.state === 'pending' ? <span className="block size-4 rounded-full border-2 border-border" /> : <CircleAlert className="size-4 text-destructive" />}
        </span>
        <span className="min-w-0 flex-1">
          <span className="block truncate text-sm font-medium">{job.title}</span>
          <span className="block truncate text-xs text-muted-foreground" title={job.detail}>
            {job.detail}
          </span>
        </span>
        <span className={cn('shrink-0 text-xs tabular', job.state === 'failed' || job.state === 'cancelled' || job.state === 'interrupted' ? 'text-destructive' : 'text-muted-foreground')}>
          {job.state === 'pending' || job.state === 'running' ? t(eta.approx ? 'export.queue.statusEtaApprox' : 'export.queue.statusEta', { state: stateText(job.state), time: durationText(left) }) : job.state === 'done' && job.seconds ? t('export.queue.doneIn', { time: durationText(job.seconds) }) : stateText(job.state)}
        </span>
        {pending ? (
          <>
            <button type="button" aria-label={t('export.queue.moveUp', { title: job.title })} disabled={index === 0} onClick={() => move(job.id, -1)} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-foreground disabled:opacity-30">
              <ArrowUp className="size-3.5" />
            </button>
            <button type="button" aria-label={t('export.queue.moveDown', { title: job.title })} disabled={index === last} onClick={() => move(job.id, 1)} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-foreground disabled:opacity-30">
              <ArrowDown className="size-3.5" />
            </button>
          </>
        ) : null}
        {job.state === 'running' ? (
          <Button
            variant="ghost"
            className="h-8 px-3"
            disabled={stopping}
            onClick={() => {
              setStopping(true);
              cancelRunning();
            }}
          >
            {stopping ? <Spinner /> : null}
            {stopping ? t('misc.working.cancelling') : t('common.cancel')}
          </Button>
        ) : null}
        {job.state === 'failed' || job.state === 'cancelled' || job.state === 'interrupted' ? (
          <button type="button" aria-label={t('export.queue.retry', { title: job.title })} onClick={() => {
              setStopping(false);
              retry(job.id);
            }} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-foreground">
            <RotateCcw className="size-3.5" />
          </button>
        ) : null}
        {job.state === 'done' && job.output ? (
          <button type="button" aria-label={t('export.queue.showInFolder', { title: job.title })} onClick={() => window.muninn.showInFolder(job.output!)} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-foreground">
            <FolderOpen className="size-3.5" />
          </button>
        ) : null}
        {job.state !== 'running' ? (
          <button type="button" aria-label={t('export.queue.removeJob', { title: job.title })} onClick={() => remove(job.id)} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-destructive">
            <X className="size-3.5" />
          </button>
        ) : null}
      </div>
      {job.state === 'running' ? <Progress className="mt-2" value={job.progress} label={t('export.queue.progressOf', { title: job.title })} /> : null}
      {job.error && job.state !== 'running' ? <p className="mt-1.5 select-text pl-7 text-xs text-destructive">{job.error}</p> : null}
    </li>
  );
}

/** The queue's jobs with the paused notice above them: the body of the queue dialog and of the queue screen in «Exportar». */
export function QueueList(): React.JSX.Element {
  const { t } = useT();
  const { queue, resume, estimate } = useJobs();
  const etas = queue.jobs.map((j) => estimate(j.input));
  const waiting = queue.jobs.some((j) => j.state === 'pending');
  return (
    <>
      {queue.paused && waiting ? (
        <div className="mb-3 flex items-center justify-between gap-3 rounded-lg border border-border px-3 py-2 text-sm" data-testid="queue-paused">
          <span>{t('export.queue.panel.paused')}</span>
          <Button variant="primary" className="h-8 px-3" onClick={resume}>
            {t('export.queue.panel.resume')}
          </Button>
        </div>
      ) : null}
      {queue.jobs.length === 0 ? (
        <div className="grid h-full place-items-center text-center text-sm text-muted-foreground">
          <p>
            {t('export.queue.panel.empty')}
            <br />
            {t('export.queue.panel.emptyHint')}
          </p>
        </div>
      ) : (
        <ul className="space-y-1.5">
          {queue.jobs.map((j, i) => (
            <JobRow key={j.id} job={j} index={i} last={queue.jobs.length - 1} eta={etas[i]!} />
          ))}
        </ul>
      )}
    </>
  );
}

/** The total time left and the power choice, above the buttons of the queue. */
export function QueueSummary(): React.JSX.Element {
  const { t } = useT();
  const { queue, estimate } = useJobs();
  const remaining = queue.jobs.flatMap((j) => {
    if (isFinished(j)) {
      return [];
    }
    const eta = estimate(j.input);
    return [{ ...eta, seconds: j.state === 'running' ? eta.seconds * (1 - j.progress) : eta.seconds }];
  });
  const total = totalEstimate(remaining);
  return (
    <>
      {remaining.length > 0 ? (
        <p className="text-xs text-muted-foreground tabular" data-testid="queue-total">
          {t(total.approx ? 'export.queue.panel.totalApprox' : 'export.queue.panel.total', { time: durationText(total.seconds) })}
        </p>
      ) : null}
      <PowerOption />
    </>
  );
}

/** «Quitar los terminados» and «Pausar» / «Reanudar»: the queue's own buttons, before the one that leaves it. */
export function QueueButtons(): React.JSX.Element {
  const { t } = useT();
  const { queue, pause, resume, clearFinished } = useJobs();
  const waiting = queue.jobs.some((j) => j.state === 'pending');
  const finished = queue.jobs.some(isFinished);
  const open = queue.jobs.some((j) => !isFinished(j));
  return (
    <>
      {finished ? (
        <Button variant="ghost" onClick={clearFinished}>
          {t('export.queue.panel.clearFinished')}
        </Button>
      ) : null}
      {queue.paused ? (
        <Button variant="secondary" disabled={!waiting} onClick={resume}>
          <Play /> {t('export.queue.panel.resume')}
        </Button>
      ) : (
        <Button variant="secondary" disabled={!open} onClick={pause}>
          <Pause /> {t('export.queue.panel.pause')}
        </Button>
      )}
    </>
  );
}

/**
 * The queue's row on the first screen of «Exportar»: how many jobs wait or run (or how the last ones ended), and it opens the queue.
 * Shown only while the queue has jobs.
 */
export function QueueEntry({ onOpen }: { onOpen: () => void }): React.JSX.Element | null {
  const { t } = useT();
  const { queue } = useJobs();
  if (queue.jobs.length === 0) {
    return null;
  }
  const count = activeCount(queue);
  const running = queue.jobs.some((j) => j.state === 'running');
  const bad = queue.jobs.filter((j) => j.state === 'failed' || j.state === 'interrupted').length;
  const hint = count > 0 ? (running ? t('export.queue.entry.running', { count }) : t('export.queue.entry.waiting', { count })) : bad > 0 ? t('export.queue.entry.failed', { count: bad }) : t('export.queue.entry.done');
  return (
    <button type="button" onClick={onOpen} aria-labelledby="export-queue-title" aria-describedby="export-queue-hint" data-testid="export-queue-entry" className="flex min-h-16 w-full items-center gap-4 rounded-xl border border-border px-4 py-3 text-left transition-colors hover:bg-raised">
      <span aria-hidden className="relative grid size-10 shrink-0 place-items-center rounded-lg bg-raised text-accent-text [&_svg]:size-5">
        <ListTodo />
        {count > 0 ? <span className="absolute -right-1.5 -top-1.5 grid h-5 min-w-5 place-items-center rounded-full bg-accent px-1 text-[11px] font-semibold leading-none text-accent-foreground tabular">{count}</span> : null}
      </span>
      <span className="min-w-0 flex-1">
        <span id="export-queue-title" className="block text-sm font-medium">
          {t('export.queue.panel.title')}
        </span>
        <span id="export-queue-hint" className={cn('block text-xs', bad > 0 && count === 0 ? 'text-destructive' : 'text-muted-foreground')}>
          {hint}
        </span>
      </span>
      <ChevronRight aria-hidden className="size-4 shrink-0 text-muted-foreground" />
    </button>
  );
}

/** The queue: what is waiting, running and done, with the time each takes and the total. */
export function QueuePanel(): React.JSX.Element {
  const { t } = useT();
  const { panelOpen, setPanelOpen } = useJobs();
  return (
    <Dialog open={panelOpen} onOpenChange={setPanelOpen}>
      <DialogContent title={t('export.queue.panel.title')} description={t('export.queue.panel.description')} bodyClassName="flex min-h-0 flex-1 flex-col" className="flex h-[min(640px,calc(100vh-48px))] w-[min(640px,calc(100vw-48px))] flex-col" data-testid="queue-panel">
        <div className="-mr-3 min-h-0 flex-1 overflow-y-auto pr-3">
          <QueueList />
        </div>
        <div className="mt-4 shrink-0 space-y-3 border-t border-border pt-4">
          <QueueSummary />
          <div className="flex items-center justify-end gap-2">
            <QueueButtons />
            <Button variant="primary" onClick={() => setPanelOpen(false)}>
              {t('common.close')}
            </Button>
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}
