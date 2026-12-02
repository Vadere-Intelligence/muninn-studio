import { describe, expect, it } from 'vitest';
import { mergeWindowOrder, sameRange, scrollLeftFor, visibleRange } from '../src/lib/virtual';

describe('visibleRange', () => {
  it('mounts the viewport plus the overscan and nothing else', () => {
    const r = visibleRange(14400, 1440, 144, 5000, 10);
    expect(r).toEqual({ start: 90, end: 120 });
    expect(r.end - r.start).toBeLessThan(40);
  });

  it('clamps at both ends', () => {
    expect(visibleRange(0, 1000, 144, 5000, 5).start).toBe(0);
    expect(visibleRange(10_000_000, 1000, 144, 5000, 5).end).toBe(5000);
    expect(visibleRange(-50, 1000, 144, 3, 5)).toEqual({ start: 0, end: 3 });
  });

  it('is empty for no items', () => {
    expect(visibleRange(0, 1000, 144, 0)).toEqual({ start: 0, end: 0 });
  });
});

describe('scrollLeftFor', () => {
  it('centres an item and clamps to the scrollable width', () => {
    expect(scrollLeftFor(100, 1000, 100, 1000)).toBe(100 * 100 + 50 - 500);
    expect(scrollLeftFor(0, 1000, 100, 1000)).toBe(0);
    expect(scrollLeftFor(999, 1000, 100, 1000)).toBe(1000 * 100 - 1000);
  });
});

describe('mergeWindowOrder', () => {
  it('keeps what is outside the window and takes the new order inside it', () => {
    const order = ['a', 'b', 'c', 'd', 'e', 'f'];
    expect(mergeWindowOrder(order, { start: 1, end: 4 }, ['d', 'b', 'c'])).toEqual(['a', 'd', 'b', 'c', 'e', 'f']);
  });
});

describe('sameRange', () => {
  it('compares both ends', () => {
    expect(sameRange({ start: 1, end: 2 }, { start: 1, end: 2 })).toBe(true);
    expect(sameRange({ start: 1, end: 2 }, { start: 1, end: 3 })).toBe(false);
  });
});
