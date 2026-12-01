import { describe, expect, it } from 'vitest';
import { gigabytes, mediaProblem, type Drive } from '../src/lib/burn';

const drive = (media: Drive['media'], writesBluRay = true): Drive => ({ path: '/dev/sr0', name: 'Test', writesBluRay, media });
const blank = { kind: 'BD-R', state: 'blank', capacityBytes: 25_025_314_816, capacityIsNominal: true, blank: true, rewritable: false };

describe('media check before burning', () => {
  it('accepts a blank BD-R that is big enough and a rewritable disc with data', () => {
    expect(mediaProblem(drive(blank), 20e9)).toBeNull();
    expect(mediaProblem(drive({ ...blank, kind: 'BD-RE', state: 'complete', blank: false, rewritable: true }), 20e9)).toBeNull();
  });

  it('explains every refusal in plain Spanish', () => {
    expect(mediaProblem(undefined, 1)).toMatch(/ninguna grabadora/);
    expect(mediaProblem(drive(blank, false), 1)).toMatch(/no graba Blu-ray/);
    expect(mediaProblem(drive(null), 1)).toMatch(/Pon un Blu-ray virgen/);
    expect(mediaProblem(drive({ ...blank, kind: 'DVD-R' }), 1)).toMatch(/no es un Blu-ray/);
    expect(mediaProblem(drive({ ...blank, kind: 'BD-ROM', blank: false }), 1)).toMatch(/de fábrica/);
    expect(mediaProblem(drive({ ...blank, state: 'complete', blank: false }), 1)).toMatch(/ya tiene datos/);
    expect(mediaProblem(drive(blank), 30e9)).toBe('La imagen ocupa 30,0 GB y al disco le caben 25,0 GB.');
  });

  it('writes sizes with a decimal comma', () => {
    expect(gigabytes(4_700_000_000)).toBe('4,7 GB');
  });
});
