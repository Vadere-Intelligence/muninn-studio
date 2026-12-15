import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { beginWorking, runWorking, shownWorking, WORKING_DELAY_MS, WORKING_MIN_MS } from '../src/lib/working';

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
