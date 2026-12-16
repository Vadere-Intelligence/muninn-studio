import { describe, expect, it } from 'vitest';
import { lastWins } from '../src/lib/lastWins';

describe('requests that wait for the same question', () => {
  it('only the last one goes on, whichever is answered first', async () => {
    const answers: ((ok: boolean) => void)[] = [];
    const leave = lastWins(() => new Promise((resolve) => answers.push(resolve)));
    const first = leave();
    const second = leave();
    answers[1]!(true);
    expect(await second).toBe(true);
    answers[0]!(true);
    expect(await first).toBe(false);
  });

  it('a «no» is a no', async () => {
    expect(await lastWins(() => Promise.resolve(false))()).toBe(false);
  });
});
