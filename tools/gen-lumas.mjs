// Generates the "Cortinillas" luma masks (8-bit gray PNG, 960x540) into src/Muninn.Core/Data/lumas/ plus index.json and CREDITS.md.
// Every mask is our own work (procedural, no third-party material). Run: node tools/gen-lumas.mjs
// Each mask is histogram-equalised, so the area already switched grows linearly with the transition's progress.
import { deflateSync } from 'node:zlib';
import { mkdirSync, writeFileSync, readdirSync, readFileSync, unlinkSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const W = 960;
const H = 540;
const ASPECT = W / H;
const out = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', 'src', 'Muninn.Core', 'Data', 'lumas');
mkdirSync(out, { recursive: true });
for (const f of readdirSync(out)) {
  if (f.endsWith('.png')) {
    unlinkSync(path.join(out, f));
  }
}

// ---- helpers ----
function hash2(x, y, seed = 0) {
  let h = (Math.imul(x | 0, 374761393) + Math.imul(y | 0, 668265263) + Math.imul(seed | 0, 2147483647)) | 0;
  h = Math.imul(h ^ (h >>> 13), 1274126177);
  h ^= h >>> 16;
  return (h >>> 0) / 4294967295;
}
function vnoise(x, y, seed) {
  const xi = Math.floor(x);
  const yi = Math.floor(y);
  const fx = x - xi;
  const fy = y - yi;
  const sx = fx * fx * (3 - 2 * fx);
  const sy = fy * fy * (3 - 2 * fy);
  const a = hash2(xi, yi, seed);
  const b = hash2(xi + 1, yi, seed);
  const c = hash2(xi, yi + 1, seed);
  const d = hash2(xi + 1, yi + 1, seed);
  return a + (b - a) * sx + (c - a) * sy + (a - b - c + d) * sx * sy;
}
function fbm(x, y, seed) {
  let v = 0;
  let amp = 0.5;
  for (let o = 0; o < 5; o++) {
    v += amp * vnoise(x, y, seed + o);
    x *= 2;
    y *= 2;
    amp *= 0.5;
  }
  return v;
}
const frac = (v) => v - Math.floor(v);
const tri = (v) => Math.abs(frac(v) * 2 - 1);
// centred coordinates: x in [-ASPECT/2, ASPECT/2], y in [-0.5, 0.5]; polar angle clockwise from 12 o'clock in [0, 1)
const polar = (cx, cy) => ({ r: Math.hypot(cx, cy), a: frac(Math.atan2(cx, -cy) / (2 * Math.PI)) });

function starRadius(theta, points, inner) {
  const s = Math.PI / points;
  let phi = ((theta % (2 * s)) + 2 * s) % (2 * s);
  if (phi > s) {
    phi = 2 * s - phi;
  }
  // line from the outer tip (1,0) to the inner vertex inner*(cos s, sin s); intersect with the ray at angle phi
  const x1 = 1;
  const y1 = 0;
  const x2 = inner * Math.cos(s);
  const y2 = inner * Math.sin(s);
  const dx = Math.cos(phi);
  const dy = Math.sin(phi);
  const den = dx * (y2 - y1) - dy * (x2 - x1);
  return (x1 * (y2 - y1) - y1 * (x2 - x1)) / den;
}
function heartRadius(t) {
  // polar heart curve, t measured from straight up
  const th = t + Math.PI / 2;
  return (Math.sin(th) * Math.sqrt(Math.abs(Math.cos(th)))) / (Math.sin(th) + 1.4) - 2 * Math.sin(th) + 2;
}

// Heart outline (x = 16 sin^3 t, y = 13 cos t - 5 cos 2t - 2 cos 3t - cos 4t) as radius by angle around its centre (0, -2.5).
const HEART_BINS = 1440;
const HEART_SCALE = 29 / 0.8;
const HEART_R = new Float64Array(HEART_BINS).fill(1);
for (let i = 0; i < 40000; i++) {
  const t = (i / 40000) * 2 * Math.PI;
  const hx = 16 * Math.sin(t) ** 3;
  const hy = 13 * Math.cos(t) - 5 * Math.cos(2 * t) - 2 * Math.cos(3 * t) - Math.cos(4 * t) + 2.5;
  const bin = Math.floor(((Math.atan2(hy, hx) + Math.PI) / (2 * Math.PI)) * (HEART_BINS - 1));
  HEART_R[bin] = Math.hypot(hx, hy);
}

// ---- mask definitions: [id, name, Spanish label, tags, f(u, v, cx, cy)] ----
// u, v in [0,1] (v down), cx, cy centred and aspect corrected.
const MASKS = [
  ['clock', 'LumaClock', 'Reloj', (u, v, cx, cy) => polar(cx, cy).a],
  ['clock-double', 'LumaClockDouble', 'Reloj doble', (u, v, cx, cy) => Math.abs(polar(cx, cy).a * 2 - 1)],
  ['clock-quarters', 'LumaClockQuarters', 'Cuatro agujas', (u, v, cx, cy) => frac(polar(cx, cy).a * 4)],
  ['radial-out', 'LumaRadialOut', 'Círculo que se abre', (u, v, cx, cy) => Math.hypot(cx, cy)],
  ['radial-in', 'LumaRadialIn', 'Círculo que se cierra', (u, v, cx, cy) => 1 - Math.hypot(cx, cy)],
  ['oval', 'LumaOval', 'Óvalo', (u, v) => Math.hypot(u - 0.5, v - 0.5)],
  ['square', 'LumaSquare', 'Cuadrado', (u, v, cx, cy) => Math.max(Math.abs(cx), Math.abs(cy))],
  ['diamond', 'LumaDiamond', 'Rombo', (u, v, cx, cy) => Math.abs(cx) + Math.abs(cy)],
  ['diamonds', 'LumaDiamonds', 'Rombos', (u, v, cx, cy) => {
    const gx = frac(cx * 6) - 0.5;
    const gy = frac(cy * 6) - 0.5;
    return (Math.abs(gx) + Math.abs(gy)) * 0.7 + Math.hypot(cx, cy) * 0.3;
  }],
  ['cross', 'LumaCross', 'Cruz', (u, v, cx, cy) => Math.min(Math.abs(cx), Math.abs(cy))],
  ['spiral', 'LumaSpiral', 'Espiral', (u, v, cx, cy) => {
    const p = polar(cx, cy);
    return frac(p.a + p.r * 1.6) * 0.8 + p.r * 0.2;
  }],
  ['spiral-double', 'LumaSpiralDouble', 'Espiral doble', (u, v, cx, cy) => {
    const p = polar(cx, cy);
    return frac(p.a * 2 + p.r * 2.4) * 0.7 + p.r * 0.3;
  }],
  ['rings', 'LumaRings', 'Anillos', (u, v, cx, cy) => {
    const r = Math.hypot(cx, cy);
    return frac(r * 5) * 0.55 + r * 0.45;
  }],
  ['spokes', 'LumaSpokes', 'Aspas', (u, v, cx, cy) => frac(polar(cx, cy).a * 6) * 0.8 + Math.hypot(cx, cy) * 0.2],
  ['blinds-h', 'LumaBlindsHorizontal', 'Persiana horizontal', (u, v) => frac(v * 10) * 0.9 + v * 0.1],
  ['blinds-v', 'LumaBlindsVertical', 'Persiana vertical', (u) => frac(u * 14) * 0.9 + u * 0.1],
  ['blinds-diagonal', 'LumaBlindsDiagonal', 'Persiana diagonal', (u, v) => frac((u + v * 0.56) * 9) * 0.9 + (u + v) * 0.05],
  ['barn-doors', 'LumaBarnDoors', 'Puertas de granero', (u) => Math.abs(u - 0.5)],
  ['barn-doors-h', 'LumaBarnDoorsHorizontal', 'Puertas horizontales', (u, v) => Math.abs(v - 0.5)],
  ['curtain', 'LumaCurtain', 'Telón', (u) => Math.abs(u - 0.5) + 0.025 * Math.sin(u * 70)],
  ['sweep-diagonal', 'LumaSweepDiagonal', 'Barrido diagonal', (u, v) => u + v * 0.56],
  ['corner', 'LumaCorner', 'Desde la esquina', (u, v) => Math.hypot(u * ASPECT, v)],
  ['waves', 'LumaWaves', 'Olas', (u, v) => u + 0.1 * Math.sin(v * 16)],
  ['zigzag', 'LumaZigzag', 'Zigzag', (u, v) => u + 0.18 * tri(v * 5)],
  ['checker', 'LumaChecker', 'Ajedrez', (u, v) => {
    const i = Math.floor(u * 16);
    const j = Math.floor(v * 9);
    return ((i + j) % 2) * 0.5 + hash2(i, j, 3) * 0.5;
  }],
  ['checker-diagonal', 'LumaCheckerDiagonal', 'Ajedrez en diagonal', (u, v) => {
    const i = Math.floor(u * 16);
    const j = Math.floor(v * 9);
    return (i + j) / 25 + ((i + j) % 2) * 0.12;
  }],
  ['dots', 'LumaDots', 'Puntos que crecen', (u, v) => Math.hypot(frac(u * 16) - 0.5, frac(v * 9) - 0.5) * 0.8 + hash2(Math.floor(u * 16), Math.floor(v * 9), 5) * 0.2],
  ['blocks', 'LumaBlocks', 'Bloques al azar', (u, v) => hash2(Math.floor(u * 16), Math.floor(v * 9), 7)],
  ['blocks-fine', 'LumaBlocksFine', 'Mosaico al azar', (u, v) => hash2(Math.floor(u * 48), Math.floor(v * 27), 11)],
  ['dissolve', 'LumaDissolve', 'Granulado', (u, v) => hash2(Math.floor(u * 320), Math.floor(v * 180), 13)],
  ['clouds', 'LumaClouds', 'Nubes', (u, v) => fbm(u * 4 * ASPECT, v * 4, 17)],
  ['brush', 'LumaBrush', 'Pincelada', (u, v) => {
    const band = Math.floor(v * 14);
    return u * 0.7 + hash2(band, 0, 19) * 0.3 + 0.03 * vnoise(u * 20, v * 40, 21);
  }],
  ['brush-vertical', 'LumaBrushVertical', 'Pincelada vertical', (u, v) => {
    const band = Math.floor(u * 22);
    return v * 0.7 + hash2(band, 0, 23) * 0.3 + 0.03 * vnoise(u * 40, v * 20, 25);
  }],
  ['hexagons', 'LumaHexagons', 'Panal', (u, v) => {
    const s = 9;
    const x = (u * ASPECT * s) / 1.1547;
    const y = v * s;
    const row = Math.round(y / 1.5);
    const ox = row % 2 ? 0.5 : 0;
    const col = Math.round(x - ox);
    const dx = x - ox - col;
    const dy = y - row * 1.5;
    return hash2(col, row, 29) * 0.6 + Math.hypot(dx, dy) * 0.25;
  }],
  ['crystals', 'LumaCrystals', 'Cristales', (u, v) => {
    const gx = u * 10;
    const gy = v * 6;
    const ix = Math.floor(gx);
    const iy = Math.floor(gy);
    let best = 9;
    let id = 0;
    for (let j = -1; j <= 1; j++) {
      for (let i = -1; i <= 1; i++) {
        const px = ix + i + hash2(ix + i, iy + j, 31);
        const py = iy + j + hash2(ix + i, iy + j, 37);
        const d = Math.hypot((gx - px) * 1, (gy - py) * 1.6);
        if (d < best) {
          best = d;
          id = hash2(ix + i, iy + j, 41);
        }
      }
    }
    return id * 0.75 + best * 0.15;
  }],
  ['star', 'LumaStar', 'Estrella de cinco puntas', (u, v, cx, cy) => {
    const theta = Math.atan2(cx, -cy);
    return Math.hypot(cx, cy) / starRadius(theta, 5, 0.42);
  }],
  ['heart', 'LumaHeart', 'Corazón que se abre', (u, v, cx, cy) => {
    // distance relative to the heart outline at the same angle (outline table built once)
    const x = cx * HEART_SCALE;
    const y = -cy * HEART_SCALE + 2.5;
    const ang = Math.atan2(y, x);
    const idx = Math.floor(((ang + Math.PI) / (2 * Math.PI)) * (HEART_BINS - 1));
    return Math.hypot(x, y) / HEART_R[idx];
  }],
  ['flower', 'LumaFlower', 'Flor', (u, v, cx, cy) => {
    const theta = Math.atan2(cx, -cy);
    return Math.hypot(cx, cy) / (0.62 + 0.38 * Math.cos(theta * 6));
  }],
];

const MAPS = [['displacement-map', 'DisplacementMap', 'Mapa de desplazamiento', (u, v) => fbm(u * 5, v * 3, 43)]];

// ---- PNG writer (gray, 8 bit, adaptive row filters) ----
const CRC = (() => {
  const t = new Uint32Array(256);
  for (let n = 0; n < 256; n++) {
    let c = n;
    for (let k = 0; k < 8; k++) {
      c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
    }
    t[n] = c >>> 0;
  }
  return t;
})();
function crc32(buf) {
  let c = 0xffffffff;
  for (const b of buf) {
    c = CRC[(c ^ b) & 255] ^ (c >>> 8);
  }
  return (c ^ 0xffffffff) >>> 0;
}
function chunk(type, data) {
  const len = Buffer.alloc(4);
  len.writeUInt32BE(data.length);
  const body = Buffer.concat([Buffer.from(type, 'ascii'), data]);
  const crc = Buffer.alloc(4);
  crc.writeUInt32BE(crc32(body));
  return Buffer.concat([len, body, crc]);
}
function paeth(a, b, c) {
  const p = a + b - c;
  const pa = Math.abs(p - a);
  const pb = Math.abs(p - b);
  const pc = Math.abs(p - c);
  return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
}
function encodePng(px) {
  const raw = Buffer.alloc((W + 1) * H);
  for (let y = 0; y < H; y++) {
    let best = null;
    let bestScore = Infinity;
    for (let ft = 0; ft < 5; ft++) {
      const line = Buffer.alloc(W);
      let score = 0;
      for (let x = 0; x < W; x++) {
        const cur = px[y * W + x];
        const a = x > 0 ? px[y * W + x - 1] : 0;
        const b = y > 0 ? px[(y - 1) * W + x] : 0;
        const c = x > 0 && y > 0 ? px[(y - 1) * W + x - 1] : 0;
        const pred = ft === 0 ? 0 : ft === 1 ? a : ft === 2 ? b : ft === 3 ? (a + b) >> 1 : paeth(a, b, c);
        const v = (cur - pred) & 255;
        line[x] = v;
        score += v < 128 ? v : 256 - v;
      }
      if (score < bestScore) {
        bestScore = score;
        best = { ft, line };
      }
    }
    raw[y * (W + 1)] = best.ft;
    best.line.copy(raw, y * (W + 1) + 1);
  }
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(W, 0);
  ihdr.writeUInt32BE(H, 4);
  ihdr[8] = 8; // bit depth
  ihdr[9] = 0; // gray
  return Buffer.concat([
    Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]),
    chunk('IHDR', ihdr),
    chunk('IDAT', deflateSync(raw, { level: 9 })),
    chunk('IEND', Buffer.alloc(0)),
  ]);
}

function render(fn) {
  const vals = new Float64Array(W * H);
  let lo = Infinity;
  let hi = -Infinity;
  for (let y = 0; y < H; y++) {
    for (let x = 0; x < W; x++) {
      const u = (x + 0.5) / W;
      const v = (y + 0.5) / H;
      const val = fn(u, v, (u - 0.5) * ASPECT, v - 0.5);
      vals[y * W + x] = val;
      lo = Math.min(lo, val);
      hi = Math.max(hi, val);
    }
  }
  // equalise through a 4096-bin cumulative histogram (equal values keep equal levels)
  const BINS = 4096;
  const hist = new Float64Array(BINS);
  const bin = (v) => Math.min(BINS - 1, Math.floor(((v - lo) / (hi - lo || 1)) * BINS));
  for (const v of vals) {
    hist[bin(v)]++;
  }
  const cdf = new Float64Array(BINS);
  let acc = 0;
  for (let i = 0; i < BINS; i++) {
    cdf[i] = acc / (W * H);
    acc += hist[i];
  }
  const px = new Uint8Array(W * H);
  for (let i = 0; i < px.length; i++) {
    px[i] = Math.round(cdf[bin(vals[i])] * 255);
  }
  return px;
}

const index = [];
let total = 0;
for (const [kind, list] of [['mask', MASKS], ['map', MAPS]]) {
  for (const [id, name, labelEs, fn] of list) {
    const png = encodePng(render(fn));
    writeFileSync(path.join(out, `${id}.png`), png);
    total += png.length;
    index.push({ id, kind, file: `${id}.png`, kind, name, labelEs, source: 'Generated by tools/gen-lumas.mjs (procedural, own work)', license: 'CC0-1.0' });
  }
}
// Spanish labels and picker families live in one file shared by the vendor script, the server and the app.
const labelsPath = path.resolve(out, '..', '..', '..', '..', 'renderer', 'src', 'transition-labels.es.json');
const labels = JSON.parse(readFileSync(labelsPath, 'utf8'));
for (const e of index.filter((x) => x.kind === 'mask')) {
  labels[e.name] = { label: e.labelEs, family: 'Cortinillas' };
}
labels.luma = { label: 'Cortinilla clásica', family: 'Cortinillas' };
labels.displacement = { label: 'Desplazamiento con mapa', family: 'Distorsión' };
writeFileSync(labelsPath, JSON.stringify(labels, null, 1) + '\n');
writeFileSync(path.join(out, 'index.json'), JSON.stringify(index, null, 1) + '\n');
writeFileSync(
  path.join(out, 'CREDITS.md'),
  '# Cortinillas (luma masks) - sources and licences\n\n' +
    'Every file in this folder is generated by `tools/gen-lumas.mjs` (procedural, no third-party material) and released under CC0-1.0 (public domain).\n' +
    'No external luma pack is bundled: the KDE Store wipes (category 185) mix licences (several are Pixabay-derived) and none states CC0 on its page.\n\n' +
    '| File | Name | Spanish label | Source | Licence |\n|---|---|---|---|---|\n' +
    index.map((e) => `| ${e.file} | ${e.name} | ${e.labelEs} | tools/gen-lumas.mjs | CC0-1.0 |`).join('\n') + '\n',
);
console.log(`${index.length} files, ${(total / 1024 / 1024).toFixed(2)} MB`);
