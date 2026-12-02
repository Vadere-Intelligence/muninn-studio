import { describe, expect, it } from 'vitest';
import { sizeRangeText } from '../src/lib/exportSize';

describe('sizeRangeText', () => {
  it('writes a range in gigabytes with a decimal comma', () => {
    expect(sizeRangeText({ low: 1_200_000_000, high: 1_600_000_000 })).toBe('Ocupará unos 1,2–1,6 GB');
  });

  it('writes megabytes rounded to tens above 100', () => {
    expect(sizeRangeText({ low: 212_000_000, high: 447_000_000 })).toBe('Ocupará unos 210–450 MB');
  });

  it('keeps both units when the range crosses 1 GB', () => {
    expect(sizeRangeText({ low: 800_000_000, high: 1_300_000_000 })).toBe('Ocupará unos 800 MB–1,3 GB');
  });

  it('does not repeat a figure when both ends round the same', () => {
    expect(sizeRangeText({ low: 5_100_000_000, high: 5_120_000_000 })).toBe('Ocupará unos 5,1 GB');
  });

  it('shows small files in whole megabytes', () => {
    expect(sizeRangeText({ low: 3_000_000, high: 9_400_000 })).toBe('Ocupará unos 3–9 MB');
  });
});
