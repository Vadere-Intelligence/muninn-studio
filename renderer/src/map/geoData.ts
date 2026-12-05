// Decoder for the offline map data in renderer/geo/ (built by scripts/build-geodata.mjs).
// Natural Earth (public domain) + GeoNames (CC-BY 4.0). See geo/LICENSES.md.

export interface PolyLine {
  /** [lon0, lat0, lon1, lat1, ...] decoded degrees. */
  pts: Float32Array;
  /** minLon, minLat, maxLon, maxLat. */
  bbox: [number, number, number, number];
  closed: boolean;
}
/** lods[0] coarse (world/continent view), lods[1] fine (country/region view). */
export interface GeoLayer {
  lods: [PolyLine[], PolyLine[]];
}
export interface GeoCountryLabel {
  /** Spanish name. */
  name: string;
  /** English name (absent in data built before both were kept). */
  en?: string;
  lon: number;
  lat: number;
  rank: number;
}
export interface GeoCity {
  name: string;
  lat: number;
  lon: number;
  pop: number;
}
export interface GeoData {
  land: GeoLayer;
  lakes: GeoLayer;
  borders: GeoLayer;
  regions: GeoLayer;
  countries: GeoCountryLabel[];
  cities: GeoCity[];
}

/** Raw polyline layer: q = quantisation step per LOD (degrees); each polyline is
 *  [closed, minX, minY, maxX, maxY, x0, y0, dx1, dy1, ...] in quantised units. */
interface RawLayer {
  q: [number, number];
  lods: [number[][], number[][]];
}
interface RawLabels {
  countries: GeoCountryLabel[];
  cities: [string, number, number, number][];
}
export interface RawGeo {
  land: RawLayer;
  lakes: RawLayer;
  borders: RawLayer;
  regions: RawLayer;
  labels: RawLabels;
}

function decodePolyLine(raw: number[], step: number): PolyLine {
  const n = (raw.length - 5) / 2;
  const pts = new Float32Array(n * 2);
  let x = raw[5] ?? 0;
  let y = raw[6] ?? 0;
  pts[0] = x * step;
  pts[1] = y * step;
  for (let i = 1; i < n; i++) {
    x += raw[5 + i * 2] ?? 0;
    y += raw[6 + i * 2] ?? 0;
    pts[i * 2] = x * step;
    pts[i * 2 + 1] = y * step;
  }
  return {
    pts,
    bbox: [(raw[1] ?? 0) * step, (raw[2] ?? 0) * step, (raw[3] ?? 0) * step, (raw[4] ?? 0) * step],
    closed: raw[0] === 1,
  };
}

function decodeLayer(raw: RawLayer): GeoLayer {
  return {
    lods: [
      raw.lods[0].map((p) => decodePolyLine(p, raw.q[0])),
      raw.lods[1].map((p) => decodePolyLine(p, raw.q[1])),
    ],
  };
}

/** Pure decoder (used by tests with a tiny fixture). */
export function decodeGeo(raw: unknown): GeoData {
  const r = raw as RawGeo;
  return {
    land: decodeLayer(r.land),
    lakes: decodeLayer(r.lakes),
    borders: decodeLayer(r.borders),
    regions: decodeLayer(r.regions),
    countries: r.labels.countries.map((c) => ({ name: c.name, ...(c.en ? { en: c.en } : {}), lon: c.lon, lat: c.lat, rank: c.rank })),
    cities: r.labels.cities.map((c) => ({ name: c[0], lat: c[1], lon: c[2], pop: c[3] })),
  };
}

let cached: Promise<GeoData> | null = null;

export function loadGeo(): Promise<GeoData> {
  if (!cached) {
    cached = (async () => {
      const [land, lakes, borders, regions, labels] = await Promise.all([
        import('../../geo/land.json'),
        import('../../geo/lakes.json'),
        import('../../geo/borders.json'),
        import('../../geo/regions.json'),
        import('../../geo/labels.json'),
      ]);
      return decodeGeo({
        land: land.default,
        lakes: lakes.default,
        borders: borders.default,
        regions: regions.default,
        labels: labels.default,
      });
    })();
    cached.catch(() => {
      cached = null;
    });
  }
  return cached;
}

/** The name of a country in the language of the film (the renderer's locale): English when asked and known, else Spanish. */
export function countryName(c: GeoCountryLabel, locale: 'en' | 'es'): string {
  return locale === 'en' ? (c.en ?? c.name) : c.name;
}
