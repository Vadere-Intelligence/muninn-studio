import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { beginWorking, runWorking, shownWorking, WORKING_DELAY_MS, WORKING_DELAY_SEEN_MS, WORKING_MIN_MS } from '../src/lib/working';

beforeEach(() => void vi.useFakeTimers());
afterEach(() => {
  vi.runAllTimers();
  vi.useRealTimers();
});

describe('the notice of slow operations', () => {
  it('a quick operation never shows it', () => {
    const work = beginWorking({ title: 'a' });
    vi.advanceTimersByTime(WORKING_DELAY_MS - 1);
    work.end();
    vi.advanceTimersByTime(5000);
    expect(shownWorking()).toBeNull();
  });

  it('a slow one shows it, with its progress, and it stays long enough to be read', () => {
    const work = beginWorking({ title: 'a' });
    vi.advanceTimersByTime(WORKING_DELAY_MS);
    expect(shownWorking()?.title).toBe('a');
    work.update({ done: 3, total: 10 });
    expect(shownWorking()).toMatchObject({ title: 'a', done: 3, total: 10 });
    work.end();
    expect(shownWorking()).not.toBeNull();
    vi.advanceTimersByTime(WORKING_MIN_MS);
    expect(shownWorking()).toBeNull();
  });

  it('quick edits one after another do not add up to a slow one', () => {
    for (let i = 0; i < 10; i++) {
      const work = beginWorking({ title: 'a' });
      vi.advanceTimersByTime(200);
      work.end();
    }
    expect(shownWorking()).toBeNull();
  });

  it('two at once: it stays until the last one ends', () => {
    const a = beginWorking({ title: 'a' });
    const b = beginWorking({ title: 'b' });
    vi.advanceTimersByTime(1000);
    b.end();
    expect(shownWorking()?.title).toBe('a');
    a.end();
    expect(shownWorking()).toBeNull();
  });

  it('goes away when the operation fails, and the error reaches the caller', async () => {
    const failing = runWorking({ title: 'a' }, async () => {
      await new Promise((r) => setTimeout(r, 1000));
      throw new Error('no');
    });
    const seen = expect(failing).rejects.toThrow('no');
    await vi.advanceTimersByTimeAsync(WORKING_DELAY_MS);
    expect(shownWorking()).not.toBeNull();
    await vi.advanceTimersByTimeAsync(1000);
    await seen;
    expect(shownWorking()).toBeNull();
  });
});

describe('one wait made of two operations', () => {
  it('the notice of the first passes to the second without a blink', () => {
    const seen: (string | null)[] = [];
    const server = beginWorking({ title: 'server' });
    vi.advanceTimersByTime(1000);
    // the server has answered: the change goes to the preview, which is another operation
    const preview = beginWorking({ title: 'preview' });
    server.end();
    seen.push(shownWorking()?.title ?? null);
    vi.advanceTimersByTime(100);
    seen.push(shownWorking()?.title ?? null);
    preview.end();
    vi.advanceTimersByTime(WORKING_MIN_MS);
    seen.push(shownWorking()?.title ?? null);
    expect(seen).toEqual(['preview', 'preview', null]);
  });

  it('a change the screen shows already waits longer, unless the notice was up', () => {
    const slider = beginWorking({ title: 'slider' }, 'edit', WORKING_DELAY_SEEN_MS);
    vi.advanceTimersByTime(WORKING_DELAY_SEEN_MS - 1);
    expect(shownWorking()).toBeNull();
    vi.advanceTimersByTime(1);
    expect(shownWorking()?.title).toBe('slider');
    slider.end();
    vi.advanceTimersByTime(WORKING_MIN_MS);
    const server = beginWorking({ title: 'server' });
    vi.advanceTimersByTime(WORKING_DELAY_MS);
    const preview = beginWorking({ title: 'preview' }, 'edit', WORKING_DELAY_SEEN_MS);
    server.end();
    expect(shownWorking()?.title).toBe('preview');
    preview.end();
  });

  it('two quick ones show nothing', () => {
    const server = beginWorking({ title: 'server' });
    vi.advanceTimersByTime(100);
    const preview = beginWorking({ title: 'preview' });
    server.end();
    vi.advanceTimersByTime(100);
    preview.end();
    vi.advanceTimersByTime(5000);
    expect(shownWorking()).toBeNull();
  });
});
