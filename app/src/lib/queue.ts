// The job queue («Cola»): a plain state machine, no React and no server calls, so it can be tested on its own.
import type { RpcMethod } from '@shared/api';
import type { EstimateInput, JobKind } from './estimate';
import { t } from './i18n';

export type JobState = 'pending' | 'running' | 'done' | 'failed' | 'cancelled' | 'interrupted';

/** A piece of work saved when it was added: the call to make and its settings at that moment, so later edits of the film change nothing. */
export interface QueueJob {
  id: string;
  kind: JobKind;
  /** «Película 4K», «Blu-ray», «Limpiar entrevista.wav». */
  title: string;
  /** The film or file it is about and where it goes. */
  detail: string;
  method: RpcMethod;
  params: unknown;
  /** Files the Electron guard must let the server write (the places the user chose); kept so a restart can allow them again. */
  allow: string[];
  /** What the time estimate depends on. */
  input: EstimateInput;
  state: JobState;
  progress: number;
  error?: string;
  output?: string;
  startedAt?: number;
  /** Seconds the job really took. */
  seconds?: number;
}

export interface QueueState {
  jobs: QueueJob[];
  /** Paused: the running job finishes, the next one does not start. A queue that was restored from disk starts paused. */
  paused: boolean;
  /** Jobs that ended since the queue last went idle, and how many of them did not end well. */
  batch: { ran: number; bad: number };
}

export const EMPTY_QUEUE: QueueState = { jobs: [], paused: false, batch: { ran: 0, bad: 0 } };

export type QueueAction =
  | { type: 'add'; job: QueueJob }
  | { type: 'start'; id: string; now: number }
  | { type: 'progress'; id: string; fraction: number }
  | { type: 'finish'; id: string; output?: string; seconds: number }
  | { type: 'fail'; id: string; message: string }
  | { type: 'cancelled'; id: string }
  | { type: 'remove'; id: string }
  | { type: 'move'; id: string; delta: -1 | 1 }
  | { type: 'pause' }
  | { type: 'resume' }
  | { type: 'retry'; id: string }
  | { type: 'clearFinished' }
  | { type: 'batchEnd' }
  | { type: 'restore'; saved: unknown };

const FINISHED: JobState[] = ['done', 'failed', 'cancelled', 'interrupted'];

export function isFinished(job: QueueJob): boolean {
  return FINISHED.includes(job.state);
}

function patch(state: QueueState, id: string, change: (job: QueueJob) => QueueJob): QueueState {
  return { ...state, jobs: state.jobs.map((j) => (j.id === id ? change(j) : j)) };
}

export function queueReducer(state: QueueState, action: QueueAction): QueueState {
  switch (action.type) {
    case 'add':
      return { ...state, jobs: [...state.jobs, { ...action.job, state: 'pending', progress: 0 }] };
    case 'start':
      return patch(state, action.id, (j) => (j.state === 'pending' ? { ...j, state: 'running', progress: 0, startedAt: action.now, error: undefined } : j));
    case 'progress':
      // a step nobody can see (the bar shows whole percents) changes nothing
      if (!state.jobs.some((j) => j.id === action.id && j.state === 'running' && Math.min(1, action.fraction) - j.progress >= 0.002)) {
        return state;
      }
      return patch(state, action.id, (j) => (j.state === 'running' ? { ...j, progress: Math.max(j.progress, Math.min(1, Math.max(0, action.fraction))) } : j));
    case 'finish':
      return { ...patch(state, action.id, (j) => ({ ...j, state: 'done', progress: 1, output: action.output ?? j.output, seconds: action.seconds })), batch: { ...state.batch, ran: state.batch.ran + 1 } };
    case 'fail':
      // One job failing never stops the next: it is marked, counted as bad (no shutdown at the end) and the queue goes on.
      return { ...patch(state, action.id, (j) => ({ ...j, state: 'failed', error: action.message })), batch: { ran: state.batch.ran + 1, bad: state.batch.bad + 1 } };
    case 'cancelled':
      return { ...patch(state, action.id, (j) => ({ ...j, state: 'cancelled' })), batch: { ran: state.batch.ran + 1, bad: state.batch.bad + 1 } };
    case 'remove':
      // A running job is stopped with «Cancelar» first.
      return { ...state, jobs: state.jobs.filter((j) => j.id !== action.id || j.state === 'running') };
    case 'move': {
      const i = state.jobs.findIndex((j) => j.id === action.id);
      const j = i + action.delta;
      if (i < 0 || j < 0 || j >= state.jobs.length || state.jobs[i]!.state !== 'pending' || state.jobs[j]!.state !== 'pending') {
        return state;
      }
      const jobs = [...state.jobs];
      [jobs[i], jobs[j]] = [jobs[j]!, jobs[i]!];
      return { ...state, jobs };
    }
    case 'pause':
      return { ...state, paused: true };
    case 'resume':
      return { ...state, paused: false };
    case 'retry':
      return patch(state, action.id, (j) => (isFinished(j) && j.state !== 'done' ? { ...j, state: 'pending', progress: 0, error: undefined, seconds: undefined } : j));
    case 'clearFinished':
      return { ...state, jobs: state.jobs.filter((j) => !isFinished(j)) };
    case 'batchEnd':
      return { ...state, batch: { ran: 0, bad: 0 } };
    case 'restore':
      return restoreQueue(action.saved);
  }
}

/** What goes to the disk: the jobs and whether the queue is paused. */
export function serializeQueue(state: QueueState): unknown {
  return { version: 1, paused: state.paused, jobs: state.jobs.map((j) => ({ ...j, progress: 0 })) };
}

/**
 * The queue of the last run. Nothing starts by itself: jobs that were waiting stay waiting and the queue is paused («Reanudar»);
 * the job that was running when the app stopped shows as interrupted, with «Volver a intentarlo».
 */
export function restoreQueue(saved: unknown): QueueState {
  const jobs = (saved as { jobs?: unknown } | null)?.jobs;
  if (!Array.isArray(jobs)) {
    return EMPTY_QUEUE;
  }
  const valid = (jobs as QueueJob[]).filter((j) => typeof j === 'object' && j !== null && typeof j.id === 'string' && typeof j.method === 'string');
  const restored = valid.map((j): QueueJob => ({ ...j, progress: 0, state: j.state === 'running' ? 'interrupted' : j.state, error: j.state === 'running' ? t('export.queue.interruptedOnClose') : j.error }));
  return { jobs: restored, paused: restored.some((j) => j.state === 'pending'), batch: { ran: 0, bad: 0 } };
}

export function runningJob(state: QueueState): QueueJob | undefined {
  return state.jobs.find((j) => j.state === 'running');
}

/** The job that should start now: none while paused or while one runs. */
export function nextRunnable(state: QueueState): QueueJob | undefined {
  if (state.paused || runningJob(state)) {
    return undefined;
  }
  return state.jobs.find((j) => j.state === 'pending');
}

/** Waiting or running. */
export function activeCount(state: QueueState): number {
  return state.jobs.filter((j) => j.state === 'pending' || j.state === 'running').length;
}

/** Everything that was started has ended and nothing is waiting. */
export function isDrained(state: QueueState): boolean {
  return state.batch.ran > 0 && activeCount(state) === 0;
}

/** The queue ended with every job done: the only case where shutting down is allowed. */
export function endedWell(state: QueueState): boolean {
  return isDrained(state) && state.batch.bad === 0;
}

const DISC_STAGES: { id: string; weight: number }[] = [
  { id: 'render', weight: 0.35 },
  { id: 'encode', weight: 0.35 },
  { id: 'menus', weight: 0.05 },
  { id: 'authoring', weight: 0.15 },
  { id: 'verify', weight: 0.1 },
];

/** 0..1 of a job from a `progress` notification, the same way each dialog draws its bar. */
export function jobFraction(kind: JobKind, p: { stage: string; done: number; total: number }): number {
  const within = p.total > 0 ? Math.min(1, p.done / p.total) : 0;
  switch (kind) {
    case 'film':
      return p.stage === 'rendering' && p.total > 0 ? 0.1 + 0.88 * within : p.stage === 'preparing' && p.total > 0 ? 0.1 * within : p.stage === 'done' ? 1 : 0.02;
    case 'disc': {
      const at = Math.max(0, DISC_STAGES.findIndex((x) => x.id === p.stage));
      return p.stage === 'done' ? 1 : DISC_STAGES.slice(0, at).reduce((s, x) => s + x.weight, 0) + (DISC_STAGES[at]?.weight ?? 0) * within;
    }
    case 'burn':
      return p.stage === 'verifying' ? 0.7 + 0.3 * within : 0.7 * within;
    default:
      return within;
  }
}
