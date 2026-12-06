import { describe, expect, it, vi } from 'vitest';
import { whenOpen } from '../src/lib/session';

vi.mock('../src/lib/rpc', () => ({ rpc: vi.fn(), errorMessage: String, isCancelled: () => false }));

describe('an editor that is closed', () => {
  it('lets actions through while open and turns them into no-ops once closed', () => {
    const closed = { current: false };
    const calls: number[] = [];
    const edit = whenOpen(closed, (n: number) => void calls.push(n));
    edit(1);
    closed.current = true;
    edit(2);
    closed.current = false;
    edit(3);
    expect(calls).toEqual([1, 3]);
  });
});
