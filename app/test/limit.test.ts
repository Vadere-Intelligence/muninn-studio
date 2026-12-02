import { describe, expect, it } from 'vitest';
import { createLimiter } from '../src/lib/limit';

function deferred(): { promise: Promise<void>; done: () => void } {
  let done!: () => void;
  const promise = new Promise<void>((resolve) => {
    done = resolve;
  });
  return { promise, done };
}

describe('createLimiter', () => {
  it('never runs more than max tasks at once', async () => {
    const limit = createLimiter(3);
    let running = 0;
    let peak = 0;
    const gates = Array.from({ length: 10 }, deferred);
    const results = gates.map((g, i) =>
      limit(async () => {
        running++;
        peak = Math.max(peak, running);
        await g.promise;
        running--;
        return i;
      }),
    );
    for (const g of gates) {
      g.done();
      await Promise.resolve();
    }
    expect(await Promise.all(results)).toEqual([0, 1, 2, 3, 4, 5, 6, 7, 8, 9]);
    expect(peak).toBe(3);
  });

  it('starts the newest waiting task first when lifo', async () => {
    const limit = createLimiter(1, true);
    const order: number[] = [];
    const gate = deferred();
    const first = limit(async () => {
      await gate.promise;
      order.push(0);
    });
    const rest = [1, 2, 3].map((n) => limit(async () => void order.push(n)));
    gate.done();
    await Promise.all([first, ...rest]);
    expect(order).toEqual([0, 3, 2, 1]);
  });

  it('keeps going after a task fails', async () => {
    const limit = createLimiter(1);
    const failing = limit(() => Promise.reject(new Error('boom')));
    const fine = limit(() => Promise.resolve('ok'));
    await expect(failing).rejects.toThrow('boom');
    await expect(fine).resolves.toBe('ok');
  });
});
