import { readdirSync, statSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { countryName, decodeGeo, loadGeo, type PolyLine } from '../src/map/geoData.js';

const layer = { q: [0.01, 0.001], lods: [[[1, 0, 0, 100, 50, 0, 0, 100, 0, 0, 50]], [[0, -10, 5, 20, 5, -10, 5, 30, 0]]] };
const empty = { q: [0.01, 0.001], lods: [[], []] };

function covers(rings: PolyLine[], lon: number, lat: number): boolean {
  return rings.some((r) => r.bbox[0] <= lon && r.bbox[2] >= lon && r.bbox[1] <= lat && r.bbox[3] >= lat);
}

describe('geoData decoding', () => {
  it('round-trips a tiny fixture (delta decoding, bbox, closed flag)', () => {
    const g = decodeGeo({
      land: layer,
      lakes: empty,
      borders: empty,
      regions: empty,
      labels: { countries: [{ name: 'X', lon: 1, lat: 2, rank: 3 }], cities: [['Y', 10.5, 20.25, 1234]] },
    });
    const ring = g.land.lods[0][0]!;
    expect(ring.closed).toBe(true);
    expect(Array.from(ring.pts)).toEqual([0, 0, 1, 0, 1, 0.5].map((v) => Math.fround(v)));
    expect(ring.bbox).toEqual([0, 0, 1, 0.5]);
    const line = g.land.lods[1][0]!;
    expect(line.closed).toBe(false);
    expect(line.pts[0]).toBeCloseTo(-0.01, 5);
    expect(line.pts[2]).toBeCloseTo(0.02, 5);
    expect(g.countries[0]).toEqual({ name: 'X', lon: 1, lat: 2, rank: 3 });
    expect(g.cities[0]).toEqual({ name: 'Y', lat: 10.5, lon: 20.25, pop: 1234 });
  });
});

describe('bundled geo data', () => {
  it('loads with sane counts and is cached', async () => {
    const g = await loadGeo();
    expect(await loadGeo()).toBe(g);
    expect(g.land.lods[0].length).toBeGreaterThan(500);
    expect(g.land.lods[1].length).toBeGreaterThan(3000);
    expect(g.borders.lods[1].length).toBeGreaterThan(100);
    expect(g.regions.lods[1].length).toBeGreaterThan(1000);
    expect(g.lakes.lods[1].length).toBeGreaterThan(500);
    expect(g.countries.length).toBeGreaterThan(200);
    expect(g.cities.length).toBeGreaterThan(5000);
  });

  it('land covers Asturias at both levels of detail', async () => {
    const g = await loadGeo();
    expect(covers(g.land.lods[0], -5.7, 43.4)).toBe(true);
    expect(covers(g.land.lods[1], -5.7, 43.4)).toBe(true);
  });

  it('contains Gijon, Oviedo and Spanish country names', async () => {
    const g = await loadGeo();
    expect(g.cities.some((c) => c.name === 'Gijón' && Math.abs(c.lat - 43.54) < 0.1)).toBe(true);
    expect(g.cities.some((c) => c.name === 'Oviedo')).toBe(true);
    expect(g.countries.some((c) => c.name === 'España')).toBe(true);
  });

  it('has the English name of every country, so an English film does not burn Spanish names into its map', async () => {
    const g = await loadGeo();
    const uk = g.countries.find((c) => c.name === 'Reino Unido');
    expect(uk && countryName(uk, 'en')).toBe('United Kingdom');
    expect(uk && countryName(uk, 'es')).toBe('Reino Unido');
    expect(g.countries.every((c) => typeof c.en === 'string' && c.en.length > 0)).toBe(true);
    // Data built before both names were kept still draws (in Spanish).
    expect(countryName({ name: 'Alemania', lon: 0, lat: 0, rank: 1 }, 'en')).toBe('Alemania');
  });

  it('stays within the size budget', () => {
    const dir = fileURLToPath(new URL('../geo/', import.meta.url));
    let total = 0;
    for (const f of readdirSync(dir)) {
      if (f.endsWith('.json')) {
        total += statSync(join(dir, f)).size;
      }
    }
    expect(total).toBeLessThan(6 * 1024 * 1024);
  });
});
