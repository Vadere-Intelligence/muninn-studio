import { describe, expect, it } from 'vitest';
import { addMeasurement, durationText, estimate, heuristicRate, keyOf, KEEP_MEASUREMENTS, timeText, totalEstimate, type EstimateInput, type Measurement } from '../src/lib/estimate';

const film = (over: Partial<EstimateInput> = {}): EstimateInput => ({ kind: 'film', quantity: 600, width: 1920, height: 1080, fps: 25, codec: 'h264', hardware: false, ...over });

describe('heuristic', () => {
  it('grows with resolution, frame rate and heavier codecs', () => {
    const base = heuristicRate(film());
    expect(heuristicRate(film({ width: 3840, height: 2160 }))).toBeGreaterThan(base * 3);
    expect(heuristicRate(film({ fps: 50 }))).toBeCloseTo(base * 2, 5);
    expect(heuristicRate(film({ codec: 'hevc' }))).toBeGreaterThan(base);
    expect(heuristicRate(film({ codec: 'av1' }))).toBeGreaterThan(heuristicRate(film({ codec: 'hevc' })));
    expect(heuristicRate(film({ hdr: true, codec: 'hevc' }))).toBeGreaterThan(heuristicRate(film({ codec: 'hevc' })));
  });

  it('is faster with a hardware encoder and slower for a disc than for a file', () => {
    expect(heuristicRate(film({ hardware: true }))).toBeLessThan(heuristicRate(film()));
    expect(heuristicRate(film({ kind: 'disc', codec: 'bd' }))).toBeGreaterThan(heuristicRate(film()) * 2);
  });

  it('burning depends on the speed and cleaning on what is switched on', () => {
    const burn = (speed: number): EstimateInput => ({ kind: 'burn', quantity: 20, speed });
    expect(heuristicRate(burn(2))).toBeGreaterThan(heuristicRate(burn(0)));
    const clean = (o: Partial<NonNullable<EstimateInput['clean']>>): EstimateInput => ({ kind: 'clean', quantity: 100, clean: { video: true, audioNoise: false, normalize: false, stabilize: false, imageNoise: false, ...o } });
    expect(heuristicRate(clean({ stabilize: true }))).toBeGreaterThan(heuristicRate(clean({})));
    expect(heuristicRate({ kind: 'clean', quantity: 100, clean: { video: false, audioNoise: true, normalize: false, stabilize: false, imageNoise: false } })).toBeLessThan(heuristicRate(clean({})));
  });
});

describe('keys', () => {
  it('group by size, fps, codec and encoder, not by length or scene count', () => {
    expect(keyOf(film())).toBe('film|1080|25|h264|cpu');
    expect(keyOf(film({ quantity: 5, clips: 3000 }))).toBe(keyOf(film()));
    expect(keyOf(film({ width: 3840, height: 2160, hardware: true, codec: 'hevc', hdr: true }))).toBe('film|4k|25|hevc-hdr|hw');
    expect(keyOf(film({ width: 1080, height: 1920 }))).toBe('film|1080v|25|h264|cpu');
    expect(keyOf({ kind: 'burn', quantity: 1, speed: 4 })).toBe('burn|speed4');
  });
});

describe('learning', () => {
  it('says aprox. with the heuristic and unos with measurements of the same key', () => {
    const first = estimate(film(), []);
    expect(first).toMatchObject({ approx: true, source: 'heuristic' });
    expect(timeText(first)).toMatch(/^Tardará aprox\. /);
    const measured = addMeasurement([], film(), 300, 1000);
    const learned = estimate(film(), measured);
    expect(learned).toMatchObject({ approx: false, source: 'learned' });
    expect(learned.seconds).toBeCloseTo(300, 5);
    expect(timeText(learned)).toBe('Tardará unos 5 min');
  });

  it('uses the median of the last measurements, so one odd run does not move it', () => {
    let list: Measurement[] = [];
    [120, 125, 118, 900, 122].forEach((s, i) => {
      list = addMeasurement(list, film({ quantity: 100 }), s, i + 1);
    });
    expect(estimate(film({ quantity: 100 }), list).seconds).toBeCloseTo(122, 5);
  });

  it('only keeps the last N of a key', () => {
    let list: Measurement[] = [];
    for (let i = 0; i < KEEP_MEASUREMENTS + 3; i++) {
      list = addMeasurement(list, film({ quantity: 100 }), i < 3 ? 1000 : 100, i + 1);
    }
    expect(estimate(film({ quantity: 100 }), list).seconds).toBeCloseTo(100, 5);
  });

  it('scales the heuristic by how this computer did on other jobs of the kind', () => {
    // A 1080p job took twice the heuristic: a 4K job is predicted at twice its heuristic too, and is still «aprox.».
    const h = heuristicRate(film({ quantity: 100 })) * 100 + 10;
    const list = addMeasurement([], film({ quantity: 100 }), h * 2, 1);
    const plain = estimate(film({ quantity: 100, width: 3840, height: 2160 }), []);
    const scaled = estimate(film({ quantity: 100, width: 3840, height: 2160 }), list);
    expect(scaled.approx).toBe(true);
    expect(scaled.source).toBe('scaled');
    expect(scaled.seconds / plain.seconds).toBeCloseTo(2, 1);
    // another kind is not affected
    expect(estimate({ kind: 'burn', quantity: 10, speed: 0 }, list).source).toBe('heuristic');
  });

  it('ignores jobs too short to tell, and cancelled ones with no time', () => {
    expect(addMeasurement([], film({ quantity: 0 }), 10)).toEqual([]);
    expect(addMeasurement([], film(), 0)).toEqual([]);
    expect(addMeasurement([], film(), Number.NaN)).toEqual([]);
  });
});

describe('text', () => {
  it('writes minutes the way a person says them', () => {
    expect(durationText(20)).toBe('menos de un minuto');
    expect(durationText(150)).toBe('3 min');
    expect(durationText(25 * 60 + 40)).toBe('25 min');
    expect(durationText(3600)).toBe('1 h');
    expect(durationText(80 * 60)).toBe('1 h 20 min');
  });

  it('totals several jobs and stays approximate when one is', () => {
    const t = totalEstimate([
      { seconds: 600, approx: false, source: 'learned' },
      { seconds: 300, approx: true, source: 'heuristic' },
    ]);
    expect(t.seconds).toBe(900);
    expect(t.approx).toBe(true);
  });
});
