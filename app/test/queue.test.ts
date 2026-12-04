import { describe, expect, it } from 'vitest';
import { activeCount, EMPTY_QUEUE, endedWell, isDrained, jobFraction, nextRunnable, queueReducer, restoreQueue, serializeQueue, type QueueAction, type QueueJob, type QueueState } from '../src/lib/queue';

const job = (id: string, over: Partial<QueueJob> = {}): QueueJob => ({ id, kind: 'film', title: `Trabajo ${id}`, detail: '', method: 'render.start', params: { out: `/v/${id}.mp4` }, allow: [`/v/${id}.mp4`], input: { kind: 'film', quantity: 10 }, state: 'pending', progress: 0, ...over });
const run = (state: QueueState, ...actions: QueueAction[]): QueueState => actions.reduce(queueReducer, state);
const three = (): QueueState => run(EMPTY_QUEUE, { type: 'add', job: job('a') }, { type: 'add', job: job('b') }, { type: 'add', job: job('c') });

describe('queue order and runs', () => {
  it('runs one job at a time, in order', () => {
    let s = three();
    expect(nextRunnable(s)?.id).toBe('a');
    s = run(s, { type: 'start', id: 'a', now: 1 });
    expect(nextRunnable(s)).toBeUndefined();
    s = run(s, { type: 'finish', id: 'a', output: '/v/a.mp4', seconds: 5 });
    expect(s.jobs[0]).toMatchObject({ state: 'done', output: '/v/a.mp4', progress: 1 });
    expect(nextRunnable(s)?.id).toBe('b');
  });

  it('a failed job is marked and the next one still runs', () => {
    let s = run(three(), { type: 'start', id: 'a', now: 1 }, { type: 'fail', id: 'a', message: 'Disco lleno' });
    expect(s.jobs[0]).toMatchObject({ state: 'failed', error: 'Disco lleno' });
    expect(nextRunnable(s)?.id).toBe('b');
    s = run(s, { type: 'start', id: 'b', now: 2 }, { type: 'finish', id: 'b', seconds: 1 }, { type: 'start', id: 'c', now: 3 }, { type: 'finish', id: 'c', seconds: 1 });
    expect(isDrained(s)).toBe(true);
    expect(s.batch).toEqual({ ran: 3, bad: 1 });
  });

  it('reorders only waiting jobs', () => {
    let s = run(three(), { type: 'move', id: 'c', delta: -1 });
    expect(s.jobs.map((j) => j.id)).toEqual(['a', 'c', 'b']);
    s = run(s, { type: 'move', id: 'a', delta: -1 }, { type: 'move', id: 'b', delta: 1 });
    expect(s.jobs.map((j) => j.id)).toEqual(['a', 'c', 'b']);
    s = run(s, { type: 'start', id: 'a', now: 1 }, { type: 'move', id: 'c', delta: -1 });
    expect(s.jobs.map((j) => j.id)).toEqual(['a', 'c', 'b']);
  });

  it('removes waiting and finished jobs but never one that is running', () => {
    let s = run(three(), { type: 'start', id: 'a', now: 1 }, { type: 'remove', id: 'a' }, { type: 'remove', id: 'b' });
    expect(s.jobs.map((j) => j.id)).toEqual(['a', 'c']);
    s = run(s, { type: 'finish', id: 'a', seconds: 1 }, { type: 'clearFinished' });
    expect(s.jobs.map((j) => j.id)).toEqual(['c']);
  });

  it('pause stops the next job from starting and resume lets it', () => {
    let s = run(three(), { type: 'pause' });
    expect(nextRunnable(s)).toBeUndefined();
    s = run(s, { type: 'resume' });
    expect(nextRunnable(s)?.id).toBe('a');
  });

  it('retry puts a failed, cancelled or interrupted job back in line, never a finished one', () => {
    let s = run(three(), { type: 'start', id: 'a', now: 1 }, { type: 'cancelled', id: 'a' }, { type: 'start', id: 'b', now: 2 }, { type: 'finish', id: 'b', seconds: 1 });
    s = run(s, { type: 'retry', id: 'a' }, { type: 'retry', id: 'b' });
    expect(s.jobs.map((j) => j.state)).toEqual(['pending', 'done', 'pending']);
  });

  it('progress only grows and only while running', () => {
    let s = run(three(), { type: 'progress', id: 'a', fraction: 0.5 });
    expect(s.jobs[0]!.progress).toBe(0);
    s = run(s, { type: 'start', id: 'a', now: 1 }, { type: 'progress', id: 'a', fraction: 0.6 }, { type: 'progress', id: 'a', fraction: 0.4 });
    expect(s.jobs[0]!.progress).toBe(0.6);
  });
});

describe('end of the queue and the shutdown rule', () => {
  it('ended well only when every job of the round is done', () => {
    const ok = run(three(), { type: 'start', id: 'a', now: 1 }, { type: 'finish', id: 'a', seconds: 1 }, { type: 'start', id: 'b', now: 1 }, { type: 'finish', id: 'b', seconds: 1 }, { type: 'start', id: 'c', now: 1 }, { type: 'finish', id: 'c', seconds: 1 });
    expect(endedWell(ok)).toBe(true);
    const failed = run(three(), { type: 'start', id: 'a', now: 1 }, { type: 'finish', id: 'a', seconds: 1 }, { type: 'start', id: 'b', now: 1 }, { type: 'fail', id: 'b', message: 'x' }, { type: 'start', id: 'c', now: 1 }, { type: 'finish', id: 'c', seconds: 1 });
    expect(isDrained(failed)).toBe(true);
    expect(endedWell(failed)).toBe(false);
    const cancelled = run(three(), { type: 'start', id: 'a', now: 1 }, { type: 'cancelled', id: 'a' }, { type: 'remove', id: 'b' }, { type: 'remove', id: 'c' });
    expect(endedWell(cancelled)).toBe(false);
  });

  it('is not over while jobs wait, even when paused', () => {
    const s = run(three(), { type: 'start', id: 'a', now: 1 }, { type: 'finish', id: 'a', seconds: 1 }, { type: 'pause' });
    expect(isDrained(s)).toBe(false);
    expect(activeCount(s)).toBe(2);
  });

  it('a new round starts clean after batchEnd', () => {
    const s = run(three(), { type: 'start', id: 'a', now: 1 }, { type: 'fail', id: 'a', message: 'x' }, { type: 'batchEnd' });
    expect(s.batch).toEqual({ ran: 0, bad: 0 });
  });
});

describe('persistence', () => {
  it('a restart keeps what was waiting, paused, and marks the running job as interrupted', () => {
    const live = run(three(), { type: 'start', id: 'a', now: 1 }, { type: 'progress', id: 'a', fraction: 0.5 });
    const saved = JSON.parse(JSON.stringify(serializeQueue(live))) as unknown;
    const back = restoreQueue(saved);
    expect(back.jobs.map((j) => j.state)).toEqual(['interrupted', 'pending', 'pending']);
    expect(back.jobs[0]!.error).toMatch(/interrump/i);
    expect(back.paused).toBe(true);
    expect(nextRunnable(back)).toBeUndefined();
    expect(back.jobs[1]!.params).toEqual({ out: '/v/b.mp4' });
    expect(back.jobs[1]!.allow).toEqual(['/v/b.mp4']);
    expect(nextRunnable(run(back, { type: 'resume' }))?.id).toBe('b');
  });

  it('survives garbage and an empty file', () => {
    expect(restoreQueue(null)).toEqual(EMPTY_QUEUE);
    expect(restoreQueue({ jobs: 'x' })).toEqual(EMPTY_QUEUE);
    expect(restoreQueue({ jobs: [null, { id: 3 }, job('ok', { state: 'done' })] }).jobs.map((j) => j.id)).toEqual(['ok']);
    expect(restoreQueue({ jobs: [job('d', { state: 'done' })] }).paused).toBe(false);
  });
});

describe('progress of each kind', () => {
  it('follows the bars of the dialogs', () => {
    expect(jobFraction('film', { stage: 'rendering', done: 50, total: 100 })).toBeCloseTo(0.54, 5);
    expect(jobFraction('film', { stage: 'preparing', done: 5, total: 10 })).toBeCloseTo(0.05, 5);
    expect(jobFraction('disc', { stage: 'encode', done: 1, total: 2 })).toBeCloseTo(0.35 + 0.175, 5);
    expect(jobFraction('burn', { stage: 'verifying', done: 1, total: 2 })).toBeCloseTo(0.85, 5);
    expect(jobFraction('clean', { stage: 'cleaning', done: 250, total: 1000 })).toBe(0.25);
  });
});
