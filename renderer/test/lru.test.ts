import { describe, expect, it } from 'vitest';
import { WeightedLru } from '../src/lru';

describe('WeightedLru', () => {
  it('evicts the least recently used entries until the budget fits', () => {
    const lru = new WeightedLru<string>();
    lru.touch('a', 40);
    lru.touch('b', 40);
    lru.touch('c', 40);
    lru.touch('a'); // a is now the newest
    expect(lru.weight).toBe(120);
    expect(lru.evict(100)).toEqual(['b']);
    expect(lru.has('b')).toBe(false);
    expect(lru.weight).toBe(80);
    expect(lru.evict(50)).toEqual(['c']);
    expect([...['a', 'b', 'c']].filter((k) => lru.has(k))).toEqual(['a']);
  });

  it('never evicts protected entries or goes under keepAtLeast', () => {
    const lru = new WeightedLru<number>();
    for (let i = 0; i < 10; i++) {
      lru.touch(i, 10);
    }
    const dropped = lru.evict(20, new Set([0, 1]), 3);
    expect(dropped).toEqual([2, 3, 4, 5, 6, 7, 8]);
    expect(lru.size).toBe(3);
    expect(lru.has(0)).toBe(true);
    expect(lru.has(1)).toBe(true);
    expect(lru.has(9)).toBe(true);
    const small = new WeightedLru<number>();
    for (let i = 0; i < 6; i++) {
      small.touch(i, 100);
    }
    expect(small.evict(0, new Set(), 4)).toEqual([0, 1]);
    expect(small.size).toBe(4);
  });

  it('replaces the weight of an entry that is touched again and supports remove', () => {
    const lru = new WeightedLru<string>();
    lru.touch('a', 10);
    lru.touch('a', 30);
    expect(lru.weight).toBe(30);
    expect(lru.size).toBe(1);
    lru.remove('a');
    expect(lru.weight).toBe(0);
    lru.remove('missing');
    expect(lru.size).toBe(0);
  });

  it('stays correct over many random operations', () => {
    const lru = new WeightedLru<number>();
    let seed = 7;
    const next = (): number => (seed = (seed * 1103515245 + 12345) & 0x7fffffff);
    for (let i = 0; i < 20000; i++) {
      lru.touch(next() % 300, 1 + (next() % 9));
      if (i % 50 === 0) {
        lru.evict(500, new Set(), 4);
        expect(lru.weight).toBeLessThanOrEqual(500 + 9);
      }
    }
  });
});
