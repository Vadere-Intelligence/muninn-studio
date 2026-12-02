import { describe, expect, it } from 'vitest';
import { EQ_RANGE_DB, eqGainAt, eqIsFlat, FLAT_EQ, freqToX, fullEq, moveEqHandle, setBandQ, xToFreq } from '../src/lib/eq';

describe('free equaliser curve', () => {
  it('is flat when nothing is changed', () => {
    expect(eqIsFlat(null)).toBe(true);
    expect(eqIsFlat(FLAT_EQ)).toBe(true);
    for (const f of [30, 200, 1000, 8000, 18000]) {
      expect(eqGainAt(FLAT_EQ, f)).toBeCloseTo(0, 6);
    }
  });

  it('a peaking band gives its gain at its centre and little far away', () => {
    const eq = moveEqHandle(FLAT_EQ, 1, 1000, 6);
    expect(eqIsFlat(eq)).toBe(false);
    expect(eqGainAt(eq, 1000)).toBeCloseTo(6, 1);
    expect(Math.abs(eqGainAt(eq, 40))).toBeLessThan(0.5);
    expect(Math.abs(eqGainAt(eq, 16000))).toBeLessThan(0.5);
  });

  it('the shelves lift one end and leave the other', () => {
    const bass = moveEqHandle(FLAT_EQ, 'low', 150, 8);
    expect(eqGainAt(bass, 30)).toBeGreaterThan(6);
    expect(Math.abs(eqGainAt(bass, 8000))).toBeLessThan(0.3);
    const treble = moveEqHandle(FLAT_EQ, 'high', 6000, -8);
    expect(eqGainAt(treble, 18000)).toBeLessThan(-6);
    expect(Math.abs(eqGainAt(treble, 200))).toBeLessThan(0.3);
  });

  it('keeps every handle inside what the filter accepts', () => {
    const eq = moveEqHandle(FLAT_EQ, 0, 5, 99);
    expect(eq.bands[0]).toMatchObject({ freq: 60, gain: EQ_RANGE_DB });
    expect(moveEqHandle(FLAT_EQ, 'low', 5000, -99)).toMatchObject({ lowFreq: 600, lowGain: -EQ_RANGE_DB });
    expect(moveEqHandle(FLAT_EQ, 'high', 100, 0).highFreq).toBe(2000);
    expect(setBandQ(FLAT_EQ, 2, 99).bands[2]!.q).toBe(4);
    expect(setBandQ(FLAT_EQ, 2, 0).bands[2]!.q).toBe(0.3);
  });

  it('always gives three bands to the editor', () => {
    expect(fullEq(undefined).bands).toHaveLength(3);
    expect(fullEq({ lowGain: 2, lowFreq: 90, bands: [{ freq: 500, gain: 1, q: 1 }], highGain: 0, highFreq: 8000 }).bands).toHaveLength(3);
  });

  it('maps frequencies on a logarithmic axis and back', () => {
    expect(freqToX(20)).toBeCloseTo(0, 6);
    expect(freqToX(20000)).toBeCloseTo(1, 6);
    expect(freqToX(632.4555)).toBeCloseTo(0.5, 3);
    expect(xToFreq(freqToX(1234))).toBeCloseTo(1234, 3);
  });
});
