#!/usr/bin/env node
// One-shot build of the offline map data (Natural Earth + GeoNames) into renderer/geo/.
// Usage: node scripts/build-geodata.mjs [--min-pop 30000]
// No npm dependencies. Downloads are cached in $MUNINN_TOOLS/dl/naturalearth (dev fallback ~/projects/photostory-tools).
import { existsSync, mkdirSync, readFileSync, writeFileSync, renameSync, statSync } from 'node:fs';
import { homedir } from 'node:os';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const HERE = dirname(fileURLToPath(import.meta.url));
const OUT = join(HERE, '..', 'geo');
const CACHE = join(process.env.MUNINN_TOOLS || join(homedir(), "projects/photostory-tools"), "dl/naturalearth");
const TOOLS = process.env.MUNINN_TOOLS || join(homedir(), "projects/photostory-tools");
const GEONAMES = join(TOOLS, "geonames/cities1000.txt");
const BASE = 'https://raw.githubusercontent.com/nvkelso/natural-earth-vector/master/geojson/';
const FILES = [
  'ne_50m_land', 'ne_10m_land', 'ne_50m_lakes', 'ne_10m_lakes', 'ne_50m_admin_0_countries',
  'ne_50m_admin_0_boundary_lines_land', 'ne_10m_admin_0_boundary_lines_land',
  'ne_50m_admin_1_states_provinces_lines', 'ne_10m_admin_1_states_provinces_lines',
];
const minPopArg = process.argv.indexOf('--min-pop');
const MIN_POP = minPopArg > 0 ? Number(process.argv[minPopArg + 1]) : 30000;

// Per level of detail: quantisation step (degrees) and Douglas-Peucker tolerance (degrees).
const LOD = [
  { step: 0.01, tol: 0.05 },
  { step: 0.001, tol: 0.003 },
];

async function download(name) {
  const file = join(CACHE, name + '.geojson');
  if (existsSync(file) && statSync(file).size > 0) {
    return file;
  }
  mkdirSync(CACHE, { recursive: true });
  const res = await fetch(BASE + name + '.geojson');
  if (!res.ok) {
    throw new Error(`download ${name}: HTTP ${res.status}`);
  }
  const tmp = file + '.part';
  writeFileSync(tmp, Buffer.from(await res.arrayBuffer()));
  renameSync(tmp, file);
  return file;
}

function readGeo(name) {
  return JSON.parse(readFileSync(join(CACHE, name + '.geojson'), 'utf8'));
}

// ---- geometry -------------------------------------------------------------------------

function distSq(px, py, ax, ay, bx, by) {
  const dx = bx - ax;
  const dy = by - ay;
  const l2 = dx * dx + dy * dy;
  let t = l2 === 0 ? 0 : ((px - ax) * dx + (py - ay) * dy) / l2;
  t = Math.max(0, Math.min(1, t));
  const cx = ax + t * dx - px;
  const cy = ay + t * dy - py;
  return cx * cx + cy * cy;
}

/** Douglas-Peucker on pts (array of [x,y]) between indices i0..i1 inclusive; marks keep[]. */
function dp(pts, i0, i1, tolSq, keep) {
  const stack = [[i0, i1]];
  while (stack.length > 0) {
    const [a, b] = stack.pop();
    let maxD = -1;
    let idx = -1;
    for (let i = a + 1; i < b; i++) {
      const d = distSq(pts[i][0], pts[i][1], pts[a][0], pts[a][1], pts[b][0], pts[b][1]);
      if (d > maxD) {
        maxD = d;
        idx = i;
      }
    }
    if (idx >= 0 && maxD > tolSq) {
      keep[idx] = 1;
      stack.push([a, idx], [idx, b]);
    }
  }
}

function simplifyLine(pts, tol) {
  if (pts.length < 3) {
    return pts.slice();
  }
  const keep = new Uint8Array(pts.length);
  keep[0] = 1;
  keep[pts.length - 1] = 1;
  dp(pts, 0, pts.length - 1, tol * tol, keep);
  return pts.filter((_, i) => keep[i] === 1);
}

/** Closed ring given without the repeated last point. Split at the point farthest from the first. */
function simplifyRing(pts, tol) {
  if (pts.length <= 4) {
    return pts.slice();
  }
  let far = 0;
  let best = -1;
  for (let i = 1; i < pts.length; i++) {
    const d = (pts[i][0] - pts[0][0]) ** 2 + (pts[i][1] - pts[0][1]) ** 2;
    if (d > best) {
      best = d;
      far = i;
    }
  }
  const closed = pts.concat([pts[0]]);
  const keep = new Uint8Array(closed.length);
  keep[0] = 1;
  keep[far] = 1;
  keep[closed.length - 1] = 1;
  dp(closed, 0, far, tol * tol, keep);
  dp(closed, far, closed.length - 1, tol * tol, keep);
  const out = [];
  for (let i = 0; i < closed.length - 1; i++) {
    if (keep[i] === 1) {
      out.push(closed[i]);
    }
  }
  return out;
}

/** Quantise, drop consecutive duplicates; returns integer points. */
function quantise(pts, step) {
  const out = [];
  for (const p of pts) {
    const x = Math.round(p[0] / step);
    const y = Math.round(p[1] / step);
    const last = out[out.length - 1];
    if (!last || last[0] !== x || last[1] !== y) {
      out.push([x, y]);
    }
  }
  return out;
}

/**
 * Encoded polyline: [closed, minX, minY, maxX, maxY, x0, y0, dx1, dy1, ...] in quantised units.
 * Returns null when the polyline degenerates.
 */
function encode(pts, closed, lod) {
  let q = quantise(pts, lod.step);
  if (closed && q.length > 1) {
    const f = q[0];
    const l = q[q.length - 1];
    if (f[0] === l[0] && f[1] === l[1]) {
      q.pop();
    }
  }
  if (q.length < (closed ? 3 : 2)) {
    return null;
  }
  let minX = Infinity;
  let minY = Infinity;
  let maxX = -Infinity;
  let maxY = -Infinity;
  for (const [x, y] of q) {
    minX = Math.min(minX, x);
    maxX = Math.max(maxX, x);
    minY = Math.min(minY, y);
    maxY = Math.max(maxY, y);
  }
  const out = [closed ? 1 : 0, minX, minY, maxX, maxY, q[0][0], q[0][1]];
  for (let i = 1; i < q.length; i++) {
    out.push(q[i][0] - q[i - 1][0], q[i][1] - q[i - 1][1]);
  }
  return { enc: out, count: q.length };
}

function ringsOf(geometry) {
  const rings = [];
  if (!geometry) {
    return rings;
  }
  const polys = geometry.type === 'Polygon' ? [geometry.coordinates]
    : geometry.type === 'MultiPolygon' ? geometry.coordinates : [];
  for (const poly of polys) {
    for (const ring of poly) {
      rings.push(ring.slice(0, -1));
    }
  }
  return rings;
}

function linesOf(geometry) {
  if (!geometry) {
    return [];
  }
  if (geometry.type === 'LineString') {
    return [geometry.coordinates];
  }
  if (geometry.type === 'MultiLineString') {
    return geometry.coordinates;
  }
  return [];
}

/** Join lines that share exact end points into longer chains (fewer polylines, less overhead). */
function mergeLines(lines) {
  const key = (p) => p[0] + ',' + p[1];
  const byEnd = new Map();
  const alive = lines.map((l) => l.slice());
  const add = (k, i) => {
    const a = byEnd.get(k);
    if (a) {
      a.add(i);
    } else {
      byEnd.set(k, new Set([i]));
    }
  };
  alive.forEach((l, i) => {
    add(key(l[0]), i);
    add(key(l[l.length - 1]), i);
  });
  const dead = new Set();
  const drop = (k, i) => {
    const a = byEnd.get(k);
    if (a) {
      a.delete(i);
    }
  };
  for (let i = 0; i < alive.length; i++) {
    if (dead.has(i)) {
      continue;
    }
    let cur = alive[i];
    for (let guard = 0; guard < 100000; guard++) {
      const tail = key(cur[cur.length - 1]);
      const cand = [...(byEnd.get(tail) ?? [])].find((j) => j !== i && !dead.has(j));
      if (cand === undefined) {
        break;
      }
      const o = alive[cand];
      dead.add(cand);
      drop(key(o[0]), cand);
      drop(key(o[o.length - 1]), cand);
      drop(tail, i);
      const next = key(o[0]) === tail ? o.slice(1) : o.slice(0, -1).reverse();
      cur = cur.concat(next);
      drop(key(cur[cur.length - 1]), i);
      add(key(cur[cur.length - 1]), i);
    }
    alive[i] = cur;
  }
  return alive.filter((_, i) => !dead.has(i));
}

function buildLod(geo, kind, lod) {
  const polys = [];
  let points = 0;
  const minExtent = kind === 'ring' ? lod.step * (lod.tol / lod.step > 20 ? 20 : 3) : 0;
  let all = [];
  for (const f of geo.features) {
    all = all.concat(kind === 'ring' ? ringsOf(f.geometry) : linesOf(f.geometry));
  }
  if (kind === 'line') {
    all = mergeLines(all);
  }
  {
    for (const part of all) {
      if (part.length < 2) {
        continue;
      }
      if (kind === 'ring') {
        let x0 = Infinity;
        let x1 = -Infinity;
        let y0 = Infinity;
        let y1 = -Infinity;
        for (const p of part) {
          x0 = Math.min(x0, p[0]);
          x1 = Math.max(x1, p[0]);
          y0 = Math.min(y0, p[1]);
          y1 = Math.max(y1, p[1]);
        }
        if (Math.max(x1 - x0, y1 - y0) < minExtent) {
          continue;
        }
      }
      const s = kind === 'ring' ? simplifyRing(part, lod.tol) : simplifyLine(part, lod.tol);
      const e = encode(s, kind === 'ring', lod);
      if (e) {
        polys.push(e.enc);
        points += e.count;
      }
    }
  }
  return { polys, points };
}

function writeLayer(name, sources, kind) {
  const lods = [];
  const stats = [];
  for (let i = 0; i < 2; i++) {
    const r = buildLod(readGeo(sources[i]), kind, LOD[i]);
    lods.push(r.polys);
    stats.push(`${sources[i]}: ${r.polys.length} polylines, ${r.points} points`);
  }
  const json = JSON.stringify({ q: [LOD[0].step, LOD[1].step], lods });
  writeFileSync(join(OUT, name + '.json'), json);
  console.log(`${name}.json  ${(json.length / 1024).toFixed(0)} KB  | ${stats.join(' | ')}`);
}

// ---- labels ---------------------------------------------------------------------------

function buildLabels() {
  const countries = [];
  for (const f of readGeo('ne_50m_admin_0_countries').features) {
    const p = f.properties;
    const lon = p.LABEL_X;
    const lat = p.LABEL_Y;
    if (typeof lon !== 'number' || typeof lat !== 'number') {
      continue;
    }
    // Both languages: the map labels follow the language of the film.
    const name = p.NAME_ES || p.NAME;
    const en = p.NAME_EN || p.NAME;
    const rank = typeof p.LABELRANK === 'number' ? p.LABELRANK : 5;
    countries.push({ name, en, lon: Math.round(lon * 100) / 100, lat: Math.round(lat * 100) / 100, rank });
  }
  const cities = [];
  for (const line of readFileSync(GEONAMES, 'utf8').split('\n')) {
    if (!line) {
      continue;
    }
    const c = line.split('\t');
    const pop = Number(c[14]);
    if (!(pop >= MIN_POP)) {
      continue;
    }
    cities.push([c[1], Math.round(Number(c[4]) * 1000) / 1000, Math.round(Number(c[5]) * 1000) / 1000, pop]);
  }
  cities.sort((a, b) => b[3] - a[3]);
  const json = JSON.stringify({ countries, cities });
  writeFileSync(join(OUT, 'labels.json'), json);
  console.log(`labels.json  ${(json.length / 1024).toFixed(0)} KB  | ${countries.length} countries, ${cities.length} cities (pop >= ${MIN_POP})`);
}

async function main() {
  mkdirSync(OUT, { recursive: true });
  for (const name of FILES) {
    await download(name);
  }
  writeLayer('land', ['ne_50m_land', 'ne_10m_land'], 'ring');
  writeLayer('lakes', ['ne_50m_lakes', 'ne_10m_lakes'], 'ring');
  writeLayer('borders', ['ne_50m_admin_0_boundary_lines_land', 'ne_10m_admin_0_boundary_lines_land'], 'line');
  writeLayer('regions', ['ne_50m_admin_1_states_provinces_lines', 'ne_10m_admin_1_states_provinces_lines'], 'line');
  buildLabels();
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
