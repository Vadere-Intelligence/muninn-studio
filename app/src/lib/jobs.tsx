// The work that outlives a dialog: the job queue, the measured speeds, the «apagar al terminar» choice and its countdown.
import * as React from 'react';
import { createContext, useCallback, useContext, useEffect, useMemo, useReducer, useRef, useState } from 'react';
import { toast } from 'sonner';
import { PowerCountdown } from '@/components/PowerCountdown';
import { markBusy } from '@/lib/busy';
import { addMeasurement, estimate as estimateTime, type EstimateInput, type Measurement, type TimeEstimate } from '@/lib/estimate';
import { friendlyError } from '@/lib/errors';
import { t } from '@/lib/i18n';
import { activeCount, EMPTY_QUEUE, endedWell, isDrained, jobFraction, nextRunnable, queueReducer, runningJob, serializeQueue, type QueueJob, type QueueState } from '@/lib/queue';
import { isCancelled, rpc } from '@/lib/rpc';
import type { Progress } from '@/lib/types';

/** What to do with the computer when everything is done. */
export type PowerChoice = 'none' | 'shutdown' | 'suspend';

/** What a caller gives to add a job; the queue fills in the rest. */
export type NewJob = Omit<QueueJob, 'id' | 'state' | 'progress'>;

export interface JobsApi {
  queue: QueueState;
  /** A job of the queue is running (a direct export would fight it for the renderer). */
  running: boolean;
  enqueue: (job: NewJob) => void;
  remove: (id: string) => void;
  move: (id: string, delta: -1 | 1) => void;
  pause: () => void;
  resume: () => void;
  retry: (id: string) => void;
  clearFinished: () => void;
  cancelRunning: () => void;
  /** Seconds and «aprox.» for a job, from the heuristic and what this computer measured. */
  estimate: (input: EstimateInput) => TimeEstimate;
  /** A job finished outside the queue (the export dialog): remember how long it took. */
  record: (input: EstimateInput, seconds: number) => void;
  power: PowerChoice;
  setPower: (choice: PowerChoice) => void;
  /** A job that did not go through the queue ended: shuts down when it went well and the choice is on. */
  afterDirect: (ok: boolean) => void;
  panelOpen: boolean;
  setPanelOpen: (open: boolean) => void;
  cleanOpen: boolean;
  setCleanOpen: (open: boolean) => void;
}

const JobsContext = createContext<JobsApi | null>(null);

/** What a screen that only counts the jobs needs. It changes when a job comes, goes or ends, and not with the progress of the one that runs. */
export interface JobsGlance {
  /** Waiting or running. */
  active: number;
  /** Every job of the list, the finished ones too. */
  total: number;
  setCleanOpen: (open: boolean) => void;
}

const GlanceContext = createContext<JobsGlance | null>(null);

/** The count of jobs for a screen that is expensive to draw (the editor, the start): `useJobs` draws it again several times a second while a job runs. */
export function useJobsGlance(): JobsGlance {
  const glance = useContext(GlanceContext);
  if (!glance) {
    throw new Error('useJobsGlance needs a JobsProvider');
  }
  return glance;
}

export function useJobs(): JobsApi {
  const api = useContext(JobsContext);
  if (!api) {
    throw new Error('useJobs needs a JobsProvider');
  }
  return api;
}

/** Keeps the computer awake while `on` (an export in a dialog); the queue does its own. */
export function useKeepAwake(reason: string, on: boolean): void {
  useEffect(() => {
    void window.muninn.power.keepAwake(reason, on).catch(() => undefined);
    return () => {
      void window.muninn.power.keepAwake(reason, false).catch(() => undefined);
    };
  }, [reason, on]);
}

/** Seconds the countdown lasts before the computer goes down. */
export const COUNTDOWN_SECONDS = 60;

export function JobsProvider({ children }: { children: React.ReactNode }): React.JSX.Element {
  const [queue, dispatch] = useReducer(queueReducer, EMPTY_QUEUE);
  const [timings, setTimings] = useState<Measurement[]>([]);
  const [power, setPower] = useState<PowerChoice>('none');
  const [countdown, setCountdown] = useState<{ action: 'shutdown' | 'suspend'; left: number } | null>(null);
  const [panelOpen, setPanelOpen] = useState(false);
  const [cleanOpen, setCleanOpen] = useState(false);
  const loaded = useRef(false);
  const current = useRef<{ id: string; cancel: () => void } | null>(null);
  const timingsRef = useRef(timings);
  timingsRef.current = timings;
  const powerRef = useRef(power);
  powerRef.current = power;
  const queueRef = useRef(queue);
  queueRef.current = queue;

  // What the last run left: the queue (paused, to resume on purpose) and the measured speeds.
  useEffect(() => {
    let alive = true;
    void Promise.all([window.muninn.store.read('queue'), window.muninn.store.read('timings')]).then(([saved, measured]) => {
      if (!alive) {
        return;
      }
      if (saved) {
        dispatch({ type: 'restore', saved });
      }
      if (Array.isArray(measured)) {
        setTimings(measured as Measurement[]);
      }
      loaded.current = true;
    });
    return () => {
      alive = false;
    };
  }, []);

  // The queue goes to the disk as it changes (progress is not saved: it changes every second).
  const persistKey = JSON.stringify(queue.jobs.map((j) => [j.id, j.state, j.error ?? '', j.output ?? ''])) + String(queue.paused);
  useEffect(() => {
    if (!loaded.current) {
      return;
    }
    const timer = window.setTimeout(() => void window.muninn.store.write('queue', serializeQueue(queueRef.current)).catch(() => undefined), 200);
    return () => window.clearTimeout(timer);
  }, [persistKey]);

  const record = useCallback((input: EstimateInput, seconds: number) => {
    const next = addMeasurement(timingsRef.current, input, seconds);
    setTimings(next);
    timingsRef.current = next;
    void window.muninn.store.write('timings', next).catch(() => undefined);
  }, []);

  const startCountdown = useCallback(() => {
    const choice = powerRef.current;
    if (choice !== 'none') {
      setCountdown({ action: choice, left: COUNTDOWN_SECONDS });
    }
  }, []);

  const runJob = useCallback(
    (job: QueueJob) => {
      const started = Date.now();
      dispatch({ type: 'start', id: job.id, now: started });
      const handle = rpc<Record<string, unknown>>(job.method, job.params, (p: Progress) => dispatch({ type: 'progress', id: job.id, fraction: jobFraction(job.kind, p) }));
      current.current = { id: job.id, cancel: handle.cancel };
      handle.promise
        .then((r) => {
          const seconds = (Date.now() - started) / 1000;
          const problems = Array.isArray(r.problems) ? (r.problems as string[]) : [];
          if (problems.length > 0) {
            dispatch({ type: 'fail', id: job.id, message: t('export.queue.checkFound', { problems: problems.join(' · ') }) });
            return;
          }
          record(job.input, seconds);
          const output = [r.videoPath, r.isoPath, r.path].find((x): x is string => typeof x === 'string');
          dispatch({ type: 'finish', id: job.id, output, seconds });
        })
        .catch((e: unknown) => {
          dispatch(isCancelled(e) ? { type: 'cancelled', id: job.id } : { type: 'fail', id: job.id, message: friendlyError(e) });
        })
        .finally(() => {
          current.current = null;
        });
    },
    [record],
  );

  // One job at a time: when nothing runs and the queue is not paused, the first waiting job starts.
  useEffect(() => {
    const next = nextRunnable(queue);
    if (next && !current.current) {
      runJob(next);
    }
  }, [queue, runJob]);

  // The queue emptied: shut down only if every job of this round went well.
  useEffect(() => {
    if (!isDrained(queue)) {
      return;
    }
    const bad = queue.batch.bad;
    if (endedWell(queue)) {
      toast.success(t('export.queue.finished'));
      startCountdown();
    } else {
      toast.error(t('export.queue.finishedWithErrors'), { description: t('export.queue.failedJobs', { count: bad }) });
    }
    dispatch({ type: 'batchEnd' });
  }, [queue, startCountdown]);

  const running = runningJob(queue) !== undefined;
  useEffect(() => {
    markBusy('queue', running ? t('export.queue.busyLabel') : null);
    void window.muninn.power.keepAwake('queue', running).catch(() => undefined);
    return () => markBusy('queue', null);
  }, [running]);

  const api = useMemo<JobsApi>(
    () => ({
      queue,
      running,
      enqueue: (job) => dispatch({ type: 'add', job: { ...job, id: crypto.randomUUID(), state: 'pending', progress: 0 } }),
      remove: (id) => dispatch({ type: 'remove', id }),
      move: (id, delta) => dispatch({ type: 'move', id, delta }),
      pause: () => dispatch({ type: 'pause' }),
      resume: () => dispatch({ type: 'resume' }),
      retry: (id) => dispatch({ type: 'retry', id }),
      clearFinished: () => dispatch({ type: 'clearFinished' }),
      cancelRunning: () => current.current?.cancel(),
      estimate: (input) => estimateTime(input, timings),
      record,
      power,
      setPower,
      afterDirect: (ok) => {
        if (ok && activeCount(queueRef.current) === 0) {
          startCountdown();
        }
      },
      panelOpen,
      setPanelOpen,
      cleanOpen,
      setCleanOpen,
    }),
    [queue, running, timings, record, power, panelOpen, cleanOpen, startCountdown],
  );

  const active = activeCount(queue);
  const total = queue.jobs.length;
  const glance = useMemo<JobsGlance>(() => ({ active, total, setCleanOpen }), [active, total]);

  return (
    <JobsContext.Provider value={api}>
      <GlanceContext.Provider value={glance}>{children}</GlanceContext.Provider>
      <PowerCountdown
        countdown={countdown}
        setCountdown={setCountdown}
        onDone={() => {
          setCountdown(null);
          setPower('none');
        }}
      />
    </JobsContext.Provider>
  );
}
