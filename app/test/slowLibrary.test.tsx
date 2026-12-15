// @vitest-environment happy-dom
import { act, useState } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { RunningPanel } from '../src/components/ExportShell';
import { TooltipProvider } from '../src/components/ui/tooltip';
import { WorkingOverlay } from '../src/components/WorkingOverlay';
import { t } from '../src/lib/i18n';
import { JobsProvider, useJobs, useJobsGlance, type JobsApi } from '../src/lib/jobs';
import { keepRows, withRating, type LibRow } from '../src/lib/library';
import { WORKING_DELAY_MS, WORKING_MIN_MS } from '../src/lib/working';
import { Library } from '../src/screens/Library';
import { fakeBridge } from './fakeBridge';

const row = (id: number, over: Partial<LibRow> = {}): LibRow => ({ id, path: `/p/${id}.jpg`, kind: 'photo', takenAt: 1, width: 4, height: 3, duration: 0, rating: 0, hasPlace: false, ...over });
const tick = (ms: number): Promise<void> => act(async () => void (await vi.advanceTimersByTimeAsync(ms)));

/** The page subscribes to the engine's events once for its whole life: every bridge of this file hands them over here. */
const listeners: ((e: unknown) => void)[] = [];
const onEvent = (listener: (e: unknown) => void): (() => void) => {
  listeners.push(listener);
  return () => undefined;
};

let root: Root;
beforeEach(() => {
  vi.useFakeTimers();
  root = createRoot(document.body.appendChild(document.createElement('div')));
});
afterEach(async () => {
  await act(async () => root.unmount());
  await vi.runOnlyPendingTimersAsync();
  document.body.innerHTML = '';
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe('the rows of the library', () => {
  it('asked again, a photo that has not changed is the same object, so its cell is not drawn again', () => {
    const old = [row(1), row(2), row(3)];
    const next = keepRows(old, [row(1), row(2, { rating: 4 }), row(3), row(4)]);
    expect(next[0]).toBe(old[0]);
    expect(next[1]).not.toBe(old[1]);
    expect(next[1]!.rating).toBe(4);
    expect(next[2]).toBe(old[2]);
    expect(keepRows(old, [row(1), row(2), row(3)])).toBe(old);
    // the same photos in another order are another list
    expect(keepRows(old, [row(3), row(2), row(1)]).map((r) => r.id)).toEqual([3, 2, 1]);
    // a field that is gone counts as a change
    expect(keepRows([row(1, { motion: true })], [row(1)])[0]!.motion).toBeUndefined();
  });

  it('the stars change only the photos they are given to', () => {
    const old = [row(1), row(2)];
    const next = withRating(old, [2], 5);
    expect(next[0]).toBe(old[0]);
    expect(next[1]!.rating).toBe(5);
  });
});

describe('the library when the engine takes long', () => {
  const rows = Array.from({ length: 30 }, (_, i) => row(i + 1));
  const waiting: Record<string, ((value: unknown) => void)[]> = {};
  const answers: Record<string, unknown> = {
    'library.status': { path: '', exists: true, folders: [], counts: { items: 30, photos: 30, videos: 0, people: 0, named: 0, tags: 0, albums: 0, pending: 0, pendingAi: 0 }, scan: { running: false, stage: 'idle', done: 0, total: 0 }, aiAvailable: true, textModel: false, importDestination: '' },
    'library.facets': { places: [], tags: [], years: [], people: [], albums: [] },
    'memories.list': { items: [] },
    'theme.list': { themes: [] },
  };
  const reply = (items: LibRow[]): unknown => ({ items, total: items.length, english: null, contentSearch: false, textModel: false, unindexed: 0, understood: [] });
  const answer = (method: string, value: unknown): Promise<void> => act(async () => waiting[method]!.shift()!(value));
  const grey = (): number => document.querySelectorAll('[data-testid="library-grid"] [role="status"] [data-testid="skeleton"]').length;
  const cells = (): NodeListOf<HTMLElement> => document.querySelectorAll('[data-testid="library-cell"]');

  beforeEach(async () => {
    Object.keys(waiting).forEach((k) => delete waiting[k]);
    fakeBridge({
      onEvent,
      call: (method: string) => (method in answers ? Promise.resolve(answers[method]) : new Promise((resolve) => (waiting[method] ??= []).push(resolve))),
    });
    await act(async () =>
      root.render(
        <TooltipProvider>
          <Library theme="dark" toggleTheme={() => undefined} onBack={() => undefined} onImport={() => undefined} onNewFilm={() => undefined} />
          <WorkingOverlay />
        </TooltipProvider>,
      ),
    );
    // the first look at the counts asks for the photos again: both questions get the same answer
    while (waiting['library.query']?.length) {
      await answer('library.query', reply(rows));
    }
  });

  const filter = (label: string): Promise<void> => act(async () => [...document.querySelectorAll<HTMLElement>('[role="radio"]')].find((b) => b.textContent === label)!.click());

  it('a quick filter shows nothing in between; a slow one, grey cells in the place of the photos', async () => {
    expect(cells().length).toBeGreaterThan(0);
    await filter(t('library.kind.videos'));
    await tick(WORKING_DELAY_MS - 50);
    expect(grey()).toBe(0);
    expect(cells().length).toBeGreaterThan(0);
    await tick(100);
    expect(grey()).toBeGreaterThan(0);
    expect(cells().length).toBe(0);
    expect(document.querySelector('[data-testid="library-grid"]')!.getAttribute('aria-busy')).toBe('true');
    await answer('library.query', reply([row(7, { kind: 'video' })]));
    expect(grey()).toBe(0);
    expect(cells().length).toBe(1);
  });

  it('the stars light at once, before the engine has written them, and without a notice over the window', async () => {
    await act(async () => cells()[0]!.click());
    const star = (): HTMLElement => document.querySelector<HTMLElement>(`[data-testid="library-detail"] [aria-label="${t('library.stars.n', { count: 4 })}"]`)!;
    await act(async () => star().click());
    expect(star().getAttribute('aria-pressed')).toBe('true');
    await tick(3000);
    expect(star().getAttribute('aria-pressed')).toBe('true');
    expect(document.querySelector('[data-testid="working-overlay"]')).toBeNull();
  });
});

describe('a job of the queue that runs', () => {
  it('its progress does not draw again a screen that only counts the jobs', async () => {
    const progress = (done: number): void => listeners.forEach((l) => l({ method: 'progress', params: { requestId: call, stage: 'rendering', done, total: 1000 } }));
    fakeBridge({
      onEvent,
      call: (_method: string, _params: unknown, id: number) => {
        call = id;
        return new Promise(() => undefined);
      },
      store: { read: () => Promise.resolve(null), write: () => Promise.resolve() },
      power: { keepAwake: () => Promise.resolve() },
    });
    let call = 0;
    let drawn = 0;
    let all = 0;
    let jobs!: JobsApi;
    const Glance = (): React.JSX.Element => {
      drawn++;
      return <b>{useJobsGlance().active}</b>;
    };
    const Row = (): null => {
      all++;
      jobs = useJobs();
      return null;
    };
    await act(async () => root.render(<JobsProvider><Glance /><Row /></JobsProvider>));
    await act(async () => jobs.enqueue({ kind: 'film', title: 'a', detail: '', method: 'render.start', params: {}, allow: [], input: { kind: 'film', quantity: 1 } as never }));
    expect(document.querySelector('b')!.textContent).toBe('1');
    const before = drawn;
    const rowsBefore = all;
    for (let i = 1; i <= 20; i++) {
      await act(async () => progress(i * 40));
    }
    expect(all - rowsBefore).toBeGreaterThanOrEqual(20);
    expect(drawn).toBe(before);
    expect(jobs.queue.jobs[0]!.progress).toBeGreaterThan(0.7);
  });
});

describe('«Cancelar» of an export', () => {
  it('says that it is stopping until the engine has let go, and then gives the window back', async () => {
    fakeBridge({});
    let cancelled = 0;
    let end!: () => void;
    const Screen = (): React.JSX.Element => {
      const [running, setRunning] = useState(true);
      end = () => setRunning(false);
      return <TooltipProvider>{running ? <RunningPanel title="x" fraction={0.5} started={Date.now()} onCancel={() => cancelled++} what="film" /> : null}<WorkingOverlay /></TooltipProvider>;
    };
    await act(async () => root.render(<Screen />));
    const overlay = (): Element | null => document.querySelector('[data-testid="working-overlay"]');
    await act(async () => [...document.querySelectorAll('button')].find((b) => b.textContent === t('common.cancel'))!.click());
    expect(cancelled).toBe(1);
    expect(overlay()).toBeNull();
    await tick(WORKING_DELAY_MS + 10);
    expect(overlay()).not.toBeNull();
    await act(async () => end());
    await tick(WORKING_MIN_MS + 10);
    expect(overlay()).toBeNull();
  });
});
