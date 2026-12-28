// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { FlushWait, FLUSH_MAX_MS } from '../electron/closing';
import { CLOSING_NOTICE_AFTER_MS, type CloseReply, FLUSH_ALIVE_EVERY_MS } from '../shared/api';
import { t } from '../src/lib/i18n';
import { fakeBridge } from './fakeBridge';

const flush = vi.hoisted(() => ({ editor: (): Promise<boolean> => Promise.resolve(true) }));
vi.mock('@/lib/session', async (original) => ({ ...(await original<object>()), flushEditor: () => flush.editor() }));

import { App } from '../src/App';

/** A save the test ends when it wants. */
function slowSave(): (saved: boolean) => void {
  let end!: (saved: boolean) => void;
  flush.editor = () => new Promise((resolve) => (end = resolve));
  return (saved) => end(saved);
}

describe('closing with a save that takes long says so (R4-2)', () => {
  let root: Root;
  let close: () => Promise<CloseReply>;
  let stay: () => void;

  beforeEach(async () => {
    vi.useFakeTimers();
    fakeBridge({
      onCloseRequest: (handler: typeof close) => {
        close = handler;
        return () => undefined;
      },
      onCloseKept: (handler: typeof stay) => {
        stay = handler;
        return () => undefined;
      },
    });
    root = createRoot(document.body.appendChild(document.createElement('div')));
    await act(async () => root.render(<App />));
  });

  afterEach(async () => {
    await act(async () => root.unmount());
    document.body.innerHTML = '';
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  const notice = (): HTMLElement | null => document.querySelector<HTMLElement>('[data-testid="closing-notice"]');
  const pass = (ms: number): Promise<void> => act(async () => void (await vi.advanceTimersByTimeAsync(ms)));
  /** The window asks to close: the reply, once there is one. */
  async function ask(): Promise<{ reply: CloseReply | null }> {
    const asked: { reply: CloseReply | null } = { reply: null };
    await act(async () => void close().then((r) => (asked.reply = r)));
    return asked;
  }

  it('a quick save shows nothing', async () => {
    flush.editor = () => Promise.resolve(true);
    const asked = await ask();
    expect(asked.reply).toEqual({ unsaved: false, busy: null });
    await pass(CLOSING_NOTICE_AFTER_MS * 2);
    expect(notice()).toBeNull();
  });

  it('a slow one shows the notice until it ends', async () => {
    const end = slowSave();
    const asked = await ask();
    expect(notice()).toBeNull();
    await pass(CLOSING_NOTICE_AFTER_MS);
    expect(notice()?.textContent).toContain(t('misc.app.closingTitle'));
    await pass(60_000);
    expect(notice()).not.toBeNull();
    await act(async () => end(false));
    expect(asked.reply).toEqual({ unsaved: true, busy: null });
    expect(notice()).toBeNull();
  });

  it('staying takes it away though the save goes on, and closing again is another wait, which the old save does not end', async () => {
    const first = slowSave();
    await ask();
    await pass(CLOSING_NOTICE_AFTER_MS);
    await act(async () => stay());
    expect(notice()).toBeNull();

    const second = slowSave();
    await ask();
    await pass(CLOSING_NOTICE_AFTER_MS);
    expect(notice()).not.toBeNull();
    await act(async () => first(true));
    expect(notice()).not.toBeNull();
    await act(async () => second(true));
    expect(notice()).toBeNull();
  });
});

describe('the window’s wait for the last save (R3-7, R4-2)', () => {
  beforeEach(() => void vi.useFakeTimers());
  afterEach(() => void vi.useRealTimers());

  /** A wait whose page says every couple of seconds that it is still saving, as the preload does. */
  function waiting(gone = { now: false }): { wait: FlushWait; release: ReturnType<typeof vi.fn>; got: unknown[]; quiet: () => void } {
    const release = vi.fn();
    const wait = new FlushWait(() => gone.now, release);
    const alive = setInterval(() => wait.alive(), FLUSH_ALIVE_EVERY_MS);
    const got: unknown[] = [];
    void wait.result.then((r) => got.push(r));
    return { wait, release, got, quiet: () => clearInterval(alive) };
  }

  it('closing again while it saves asks at once; a double click on the X does not', async () => {
    const w = waiting();
    await vi.advanceTimersByTimeAsync(200);
    w.wait.closeAgain();
    await vi.advanceTimersByTimeAsync(30_000);
    expect(w.got).toEqual([]);
    w.wait.closeAgain();
    await vi.advanceTimersByTimeAsync(0);
    expect(w.got).toEqual(['late']);
    // the save ending later changes nothing
    w.wait.replied({ unsaved: false, busy: null });
    await vi.advanceTimersByTimeAsync(FLUSH_MAX_MS);
    expect(w.got).toEqual(['late']);
    expect(w.release).toHaveBeenCalledTimes(1);
  });

  it('the page’s answer ends it; a silent page, three minutes or a crash too', async () => {
    const answered = waiting();
    answered.wait.replied({ unsaved: false, busy: null });
    await vi.advanceTimersByTimeAsync(0);
    expect(answered.got).toEqual([{ unsaved: false, busy: null }]);

    const silent = waiting();
    silent.quiet();
    await vi.advanceTimersByTimeAsync(9_900);
    expect(silent.got).toEqual([]);
    await vi.advanceTimersByTimeAsync(200);
    expect(silent.got).toEqual(['late']);

    const endless = waiting();
    await vi.advanceTimersByTimeAsync(FLUSH_MAX_MS - 1_000);
    expect(endless.got).toEqual([]);
    await vi.advanceTimersByTimeAsync(1_000);
    expect(endless.got).toEqual(['late']);

    const gone = waiting({ now: true });
    await vi.advanceTimersByTimeAsync(0);
    expect(gone.got).toEqual(['crashed']);
    expect(gone.release).toHaveBeenCalledTimes(1);
  });
});

describe('leaving a film whose save takes long can be called off', () => {
  let root: Root;
  const picked = vi.fn(async () => '/films/Otra.muninn');
  const asked: string[] = [];
  const pass = (ms: number): Promise<void> => act(async () => void (await vi.advanceTimersByTimeAsync(ms)));
  const button = (name: string): HTMLButtonElement | undefined => [...document.querySelectorAll('button')].find((b) => b.textContent!.trim() === name);
  const saving = (): HTMLElement | null => document.querySelector<HTMLElement>('[data-testid="working-overlay"]');

  beforeEach(async () => {
    vi.useFakeTimers();
    asked.length = 0;
    fakeBridge({ pickProject: picked, call: (method: string) => (asked.push(method), new Promise(() => undefined)) });
    root = createRoot(document.body.appendChild(document.createElement('div')));
    await act(async () => root.render(<App />));
  });
  afterEach(async () => {
    await act(async () => root.unmount());
    document.body.innerHTML = '';
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  it('«Cancelar» stays, though the save ends later', async () => {
    const end = slowSave();
    await act(async () => window.dispatchEvent(new KeyboardEvent('keydown', { key: 'o', ctrlKey: true, bubbles: true })));
    await pass(1000);
    expect(picked).toHaveBeenCalled();
    expect(saving()?.textContent).toContain(t('misc.app.savingFilm'));
    await act(async () => button(t('common.cancel'))!.click());
    await pass(1000);
    expect(saving()).toBeNull();
    await act(async () => end(true));
    await pass(1000);
    expect(asked).not.toContain('project.open');

    // asked again, it goes on
    flush.editor = () => Promise.resolve(true);
    await act(async () => window.dispatchEvent(new KeyboardEvent('keydown', { key: 'o', ctrlKey: true, bubbles: true })));
    await pass(1000);
    expect(asked).toContain('project.open');
  });
});
