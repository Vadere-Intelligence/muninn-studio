// Draws one frame of the animated travel map with Canvas 2D from the bundled offline data (Natural Earth + GeoNames).
// A pure function of (spec, progress, size): the preview, the export and the storyboard thumbnail all call it.
import type { MapSpec, MapStyle, MapTransport } from '../plan.js';
import type { GeoData, PolyLine } from './geoData.js';
import type { TileSet } from './tiles.js';
import { buildLegs, buildTimeline, cameraAt, markerAt, pointOnLeg, project, worldToScreen, type Camera, type Leg, type World } from './mapRoute.js';

type Ctx2D = OffscreenCanvasRenderingContext2D | CanvasRenderingContext2D;

export interface MapPalette {
  sea: string;
  seaDeep: string;
  land: string;
  landEdge: string;
  lake: string;
  border: string;
  region: string;
  grid: string;
  label: string;
  labelHalo: string;
  countryLabel: string;
  route: string;
  routeCasing: string;
  routeFuture: string;
  stop: string;
  stopRing: string;
  pillFill: string;
  pillText: string;
  pillBorder: string;
  badge: string;
  badgeIcon: string;
  title: string;
  fontLabel: string;
  fontTitle: string;
  labelItalic: boolean;
  frame: boolean;
  glow: boolean;
}

export const PALETTES: Record<MapStyle, MapPalette> = {
  classic: {
    sea: '#c9dfec', seaDeep: '#b7d2e3', land: '#f6f3ea', landEdge: '#9fb3bf', lake: '#c9dfec', border: '#b9b3a5', region: '#dedacd', grid: 'rgba(255,255,255,0.0)',
    label: '#4a5560', labelHalo: 'rgba(246,243,234,0.85)', countryLabel: 'rgba(80,92,104,0.5)',
    route: '#e2452d', routeCasing: '#ffffff', routeFuture: 'rgba(226,69,45,0.28)', stop: '#e2452d', stopRing: '#ffffff',
    pillFill: '#ffffff', pillText: '#1c2530', pillBorder: 'rgba(28,37,48,0.14)', badge: '#ffffff', badgeIcon: '#e2452d', title: '#1c2530',
    fontLabel: 'Plus Jakarta Sans', fontTitle: 'Plus Jakarta Sans', labelItalic: false, frame: false, glow: false,
  },
  dark: {
    sea: '#0d1520', seaDeep: '#0a111a', land: '#1b2533', landEdge: '#3d5068', lake: '#0d1520', border: '#35465c', region: '#243145', grid: 'rgba(120,150,190,0.05)',
    label: '#b8c4d6', labelHalo: 'rgba(13,21,32,0.85)', countryLabel: 'rgba(160,178,205,0.42)',
    route: '#f4b24b', routeCasing: 'rgba(13,21,32,0.9)', routeFuture: 'rgba(244,178,75,0.25)', stop: '#f4b24b', stopRing: '#0d1520',
    pillFill: '#121b29', pillText: '#eef2f8', pillBorder: 'rgba(244,178,75,0.35)', badge: '#f4b24b', badgeIcon: '#1a1204', title: '#eef2f8',
    fontLabel: 'Plus Jakarta Sans', fontTitle: 'Plus Jakarta Sans', labelItalic: false, frame: false, glow: true,
  },
  vintage: {
    sea: '#d9c9a2', seaDeep: '#cdbb91', land: '#f0e4c0', landEdge: '#8d7248', lake: '#d9c9a2', border: '#a58a5c', region: '#d9c79b', grid: 'rgba(120,92,52,0.22)',
    label: '#4d3720', labelHalo: 'rgba(240,228,192,0.8)', countryLabel: 'rgba(90,64,34,0.5)',
    route: '#8c2f1d', routeCasing: 'rgba(240,228,192,0.95)', routeFuture: 'rgba(140,47,29,0.3)', stop: '#8c2f1d', stopRing: '#f0e4c0',
    pillFill: '#f6ecd0', pillText: '#3f2c17', pillBorder: 'rgba(77,55,32,0.45)', badge: '#f6ecd0', badgeIcon: '#8c2f1d', title: '#3f2c17',
    fontLabel: 'Cormorant Garamond', fontTitle: 'Playfair Display', labelItalic: true, frame: true, glow: false,
  },
};

const FALLBACK = '"Noto Sans", "DejaVu Sans", sans-serif';
const clamp01 = (v: number): number => Math.min(1, Math.max(0, v));
const smooth = (t: number): number => t * t * (3 - 2 * t);

// Projected copies of the polylines (world units), made once.
const projected = new WeakMap<PolyLine, Float32Array>();

function worldPoints(line: PolyLine): Float32Array {
  let out = projected.get(line);
  if (!out) {
    const n = line.pts.length / 2;
    out = new Float32Array(n * 2);
    for (let i = 0; i < n; i++) {
      const w = project(line.pts[i * 2 + 1] as number, line.pts[i * 2] as number);
      out[i * 2] = w.x;
      out[i * 2 + 1] = w.y;
    }
    projected.set(line, out);
  }
  return out;
}

interface View {
  cam: Camera;
  w: number;
  h: number;
  /** World-space rectangle that is visible (with a margin). */
  x0: number;
  y0: number;
  x1: number;
  y1: number;
  /** Longitude span in degrees. */
  lonSpan: number;
  ref: number;
}

function inView(line: PolyLine, v: View): boolean {
  const a = project(line.bbox[1], line.bbox[0]);
  const b = project(line.bbox[3], line.bbox[2]);
  const minY = Math.min(a.y, b.y);
  const maxY = Math.max(a.y, b.y);
  return !(b.x < v.x0 || a.x > v.x1 || maxY < v.y0 || minY > v.y1);
}

function tracePolys(ctx: Ctx2D, lines: PolyLine[], v: View, close: boolean): void {
  const { cam, w, h } = v;
  for (const line of lines) {
    if (!inView(line, v)) {
      continue;
    }
    const pts = worldPoints(line);
    const n = pts.length / 2;
    for (let i = 0; i < n; i++) {
      const x = ((pts[i * 2] as number) - cam.cx) * cam.scale + w / 2;
      const y = ((pts[i * 2 + 1] as number) - cam.cy) * cam.scale + h / 2;
      if (i === 0) {
        ctx.moveTo(x, y);
      } else {
        ctx.lineTo(x, y);
      }
    }
    if (close) {
      ctx.closePath();
    }
  }
}

interface Occupied {
  x: number;
  y: number;
  w: number;
  h: number;
}

function overlaps(a: Occupied, list: Occupied[]): boolean {
  return list.some((b) => a.x < b.x + b.w && a.x + a.w > b.x && a.y < b.y + b.h && a.y + a.h > b.y);
}

function roundRectPath(ctx: Ctx2D, x: number, y: number, w: number, h: number, r: number): void {
  const rr = Math.min(r, w / 2, h / 2);
  ctx.beginPath();
  ctx.moveTo(x + rr, y);
  ctx.arcTo(x + w, y, x + w, y + h, rr);
  ctx.arcTo(x + w, y + h, x, y + h, rr);
  ctx.arcTo(x, y + h, x, y, rr);
  ctx.arcTo(x, y, x + w, y, rr);
  ctx.closePath();
}

function drawBase(ctx: Ctx2D, geo: GeoData, v: View, pal: MapPalette): void {
  const { w, h, ref } = v;
  const lod = v.lonSpan > 35 ? 0 : 1;

  // Sea with a gentle vertical shading.
  const sea = ctx.createLinearGradient(0, 0, 0, h);
  sea.addColorStop(0, pal.sea);
  sea.addColorStop(1, pal.seaDeep);
  ctx.fillStyle = sea;
  ctx.fillRect(0, 0, w, h);

  // Graticule (every 1, 5, 10 or 30 degrees by zoom).
  if (pal.grid !== 'rgba(255,255,255,0.0)') {
    const step = v.lonSpan > 60 ? 30 : v.lonSpan > 25 ? 10 : v.lonSpan > 6 ? 5 : v.lonSpan > 1.5 ? 1 : 0.25;
    ctx.strokeStyle = pal.grid;
    ctx.lineWidth = Math.max(1, ref * 0.0014);
    ctx.beginPath();
    const lonFrom = Math.floor(((v.x0 * 360) - 180) / step) * step;
    const lonTo = Math.ceil(((v.x1 * 360) - 180) / step) * step;
    for (let lon = lonFrom; lon <= lonTo; lon += step) {
      const p0 = worldToScreen(v.cam, w, h, project(80, lon));
      const p1 = worldToScreen(v.cam, w, h, project(-80, lon));
      ctx.moveTo(p0.x, Math.min(p0.y, 0));
      ctx.lineTo(p1.x, Math.max(p1.y, h));
    }
    const top = unprojectLat(v.y0);
    const bottom = unprojectLat(v.y1);
    const latFrom = Math.floor(Math.min(top, bottom) / step) * step;
    const latTo = Math.ceil(Math.max(top, bottom) / step) * step;
    for (let lat = Math.max(-80, latFrom); lat <= Math.min(80, latTo); lat += step) {
      const p0 = worldToScreen(v.cam, w, h, project(lat, -180));
      const p1 = worldToScreen(v.cam, w, h, project(lat, 180));
      ctx.moveTo(Math.min(p0.x, 0), p0.y);
      ctx.lineTo(Math.max(p1.x, w), p1.y);
    }
    ctx.stroke();
  }

  // Land with a soft coast glow, then the lakes.
  const land = geo.land.lods[lod];
  ctx.beginPath();
  tracePolys(ctx, land, v, true);
  if (pal.glow) {
    ctx.save();
    ctx.shadowColor = pal.landEdge;
    ctx.shadowBlur = ref * 0.02;
    ctx.fillStyle = pal.land;
    ctx.fill('evenodd');
    ctx.restore();
  } else {
    ctx.fillStyle = pal.land;
    ctx.fill('evenodd');
  }
  ctx.beginPath();
  tracePolys(ctx, geo.lakes.lods[lod], v, true);
  ctx.fillStyle = pal.lake;
  ctx.fill('evenodd');

  ctx.lineJoin = 'round';
  ctx.lineCap = 'round';
  if (v.lonSpan < 28) {
    ctx.beginPath();
    tracePolys(ctx, geo.regions.lods[lod], v, false);
    ctx.strokeStyle = pal.region;
    ctx.lineWidth = Math.max(1, ref * 0.0016);
    ctx.stroke();
  }
  ctx.beginPath();
  tracePolys(ctx, geo.borders.lods[lod], v, false);
  ctx.strokeStyle = pal.border;
  ctx.lineWidth = Math.max(1, ref * 0.0024);
  if (pal.frame) {
    ctx.setLineDash([ref * 0.012, ref * 0.008]);
  }
  ctx.stroke();
  ctx.setLineDash([]);

  // Coast line.
  ctx.beginPath();
  tracePolys(ctx, land, v, true);
  ctx.strokeStyle = pal.landEdge;
  ctx.lineWidth = Math.max(1, ref * (pal.frame ? 0.003 : 0.0026));
  ctx.stroke();
}

function unprojectLat(y: number): number {
  const n = Math.PI - 2 * Math.PI * y;
  return (180 / Math.PI) * Math.atan(0.5 * (Math.exp(n) - Math.exp(-n)));
}

function setLabelFont(ctx: Ctx2D, pal: MapPalette, px: number, weight: number, family: string = pal.fontLabel): void {
  ctx.font = `${pal.labelItalic && family === pal.fontLabel ? 'italic ' : ''}${weight} ${px}px "${family}", ${FALLBACK}`;
}

function drawContextLabels(ctx: Ctx2D, geo: GeoData, v: View, pal: MapPalette, taken: Occupied[]): void {
  const { w, h, ref } = v;
  ctx.textAlign = 'center';
  ctx.textBaseline = 'middle';
  // Country names while the view is wide.
  if (v.lonSpan > 7) {
    const size = Math.max(9, ref * (v.lonSpan > 60 ? 0.02 : 0.026));
    setLabelFont(ctx, pal, size, 600);
    (ctx as unknown as { letterSpacing: string }).letterSpacing = `${(size * 0.18).toFixed(1)}px`;
    ctx.fillStyle = pal.countryLabel;
    const limit = v.lonSpan > 60 ? 30 : 14;
    let drawn = 0;
    for (const c of [...geo.countries].sort((a, b) => a.rank - b.rank)) {
      if (drawn >= limit) {
        break;
      }
      const p = worldToScreen(v.cam, w, h, project(c.lat, c.lon));
      if (p.x < w * 0.06 || p.x > w * 0.94 || p.y < h * 0.06 || p.y > h * 0.94) {
        continue;
      }
      const text = c.name.toLocaleUpperCase('es');
      const tw = ctx.measureText(text).width;
      const box = { x: p.x - tw / 2, y: p.y - size, w: tw, h: size * 2 };
      if (overlaps(box, taken)) {
        continue;
      }
      ctx.fillText(text, p.x, p.y);
      taken.push(box);
      drawn++;
    }
    (ctx as unknown as { letterSpacing: string }).letterSpacing = '0px';
  }

  // Cities, by importance, as many as fit without touching.
  const threshold = v.lonSpan > 25 ? 1_500_000 : v.lonSpan > 12 ? 500_000 : v.lonSpan > 5 ? 150_000 : v.lonSpan > 2 ? 60_000 : 30_000;
  if (v.lonSpan > 40) {
    return;
  }
  const size = Math.max(9, ref * 0.0235);
  setLabelFont(ctx, pal, size, 500);
  const lon0 = v.x0 * 360 - 180;
  const lon1 = v.x1 * 360 - 180;
  const lat0 = unprojectLat(v.y1);
  const lat1 = unprojectLat(v.y0);
  const candidates = geo.cities.filter((c) => c.pop >= threshold && c.lon >= lon0 && c.lon <= lon1 && c.lat >= lat0 && c.lat <= lat1).sort((a, b) => b.pop - a.pop || a.name.localeCompare(b.name));
  let shown = 0;
  const cap = Math.round(8 + (w / 1920) * 12);
  for (const c of candidates) {
    if (shown >= cap) {
      break;
    }
    const p = worldToScreen(v.cam, w, h, project(c.lat, c.lon));
    if (p.x < w * 0.04 || p.x > w * 0.96 || p.y < h * 0.05 || p.y > h * 0.95) {
      continue;
    }
    const tw = ctx.measureText(c.name).width;
    const box = { x: p.x - tw / 2 - size * 0.4, y: p.y - size * 1.7, w: tw + size * 0.8, h: size * 2.2 };
    if (overlaps(box, taken)) {
      continue;
    }
    ctx.fillStyle = pal.label;
    ctx.globalAlpha = 0.75;
    ctx.beginPath();
    ctx.arc(p.x, p.y, Math.max(1.5, size * 0.17), 0, Math.PI * 2);
    ctx.fill();
    ctx.strokeStyle = pal.labelHalo;
    ctx.lineWidth = size * 0.28;
    ctx.lineJoin = 'round';
    ctx.strokeText(c.name, p.x, p.y - size * 0.95);
    ctx.fillText(c.name, p.x, p.y - size * 0.95);
    ctx.globalAlpha = 1;
    taken.push(box);
    shown++;
  }
}

/** Samples of a leg as screen points. */
function legScreenPath(leg: Leg, v: View, upTo: number, steps = 40): { x: number; y: number }[] {
  const out: { x: number; y: number }[] = [];
  const n = Math.max(2, Math.ceil(steps * Math.max(0.05, upTo)));
  for (let i = 0; i <= n; i++) {
    out.push(worldToScreen(v.cam, v.w, v.h, pointOnLeg(leg, (i / n) * upTo)));
  }
  return out;
}

function strokePath(ctx: Ctx2D, pts: { x: number; y: number }[]): void {
  ctx.beginPath();
  pts.forEach((p, i) => (i === 0 ? ctx.moveTo(p.x, p.y) : ctx.lineTo(p.x, p.y)));
  ctx.stroke();
}

function drawRoute(ctx: Ctx2D, legs: Leg[], v: View, pal: MapPalette, leg: number, t: number, p: number): void {
  const { ref } = v;
  const width = Math.max(3, ref * 0.0085);
  ctx.lineCap = 'round';
  ctx.lineJoin = 'round';
  // The way still to go: faint and dotted.
  ctx.setLineDash([width * 0.1, width * 1.9]);
  ctx.strokeStyle = pal.routeFuture;
  ctx.lineWidth = width * 0.9;
  legs.forEach((l, i) => {
    if (i >= leg) {
      strokePath(ctx, legScreenPath(l, v, 1));
    }
  });
  ctx.setLineDash([]);
  // The way already travelled: casing, optional glow, line.
  const travelled = legs.map((l, i) => (i < leg ? 1 : i === leg ? t : 0));
  const dashed = pal.frame;
  for (const pass of [0, 1]) {
    if (pass === 0) {
      ctx.strokeStyle = pal.routeCasing;
      ctx.lineWidth = width * 1.75;
      ctx.setLineDash([]);
    } else {
      ctx.strokeStyle = pal.route;
      ctx.lineWidth = width;
      if (pal.glow) {
        ctx.shadowColor = pal.route;
        ctx.shadowBlur = ref * 0.025;
      }
      ctx.setLineDash(dashed ? [width * 2.2, width * 1.1] : []);
    }
    legs.forEach((l, i) => {
      const upTo = travelled[i] as number;
      if (upTo > 0.001) {
        strokePath(ctx, legScreenPath(l, v, upTo));
      }
    });
    ctx.shadowBlur = 0;
    ctx.shadowColor = 'rgba(0,0,0,0)';
  }
  ctx.setLineDash([]);
  void p;
}

/** Vehicle pictograms in a -1..1 box, pointing right. */
function drawIcon(ctx: Ctx2D, kind: MapTransport, size: number, angle: number, color: string, bg: string): void {
  ctx.save();
  ctx.scale(size, size);
  ctx.fillStyle = color;
  ctx.strokeStyle = color;
  ctx.lineCap = 'round';
  ctx.lineJoin = 'round';
  switch (kind) {
    case 'plane': {
      ctx.rotate(angle);
      ctx.beginPath();
      ctx.moveTo(1, 0);
      ctx.bezierCurveTo(0.8, -0.16, 0.2, -0.14, -0.2, -0.12);
      ctx.lineTo(-0.5, -0.55);
      ctx.lineTo(-0.72, -0.55);
      ctx.lineTo(-0.5, -0.1);
      ctx.lineTo(-0.82, -0.08);
      ctx.lineTo(-1, -0.32);
      ctx.lineTo(-1.1, -0.32);
      ctx.lineTo(-1, 0);
      ctx.lineTo(-1.1, 0.32);
      ctx.lineTo(-1, 0.32);
      ctx.lineTo(-0.82, 0.08);
      ctx.lineTo(-0.5, 0.1);
      ctx.lineTo(-0.72, 0.55);
      ctx.lineTo(-0.5, 0.55);
      ctx.lineTo(-0.2, 0.12);
      ctx.bezierCurveTo(0.2, 0.14, 0.8, 0.16, 1, 0);
      ctx.closePath();
      ctx.fill();
      break;
    }
    case 'car': {
      ctx.rotate(angle);
      roundRectPath(ctx, -1, -0.5, 2, 1, 0.36);
      ctx.fill();
      ctx.fillStyle = bg;
      roundRectPath(ctx, -0.22, -0.38, 0.62, 0.76, 0.16);
      ctx.fill();
      roundRectPath(ctx, -0.72, -0.34, 0.3, 0.68, 0.1);
      ctx.fill();
      break;
    }
    case 'train': {
      ctx.rotate(angle);
      roundRectPath(ctx, -1.05, -0.4, 2.1, 0.8, 0.3);
      ctx.fill();
      ctx.fillStyle = bg;
      for (const x of [-0.7, -0.15, 0.4]) {
        roundRectPath(ctx, x, -0.22, 0.38, 0.44, 0.08);
        ctx.fill();
      }
      break;
    }
    case 'boat': {
      ctx.rotate(angle);
      ctx.beginPath();
      ctx.moveTo(1.05, 0);
      ctx.bezierCurveTo(0.7, -0.52, 0.1, -0.52, -0.9, -0.5);
      ctx.lineTo(-0.9, 0.5);
      ctx.bezierCurveTo(0.1, 0.52, 0.7, 0.52, 1.05, 0);
      ctx.closePath();
      ctx.fill();
      ctx.fillStyle = bg;
      roundRectPath(ctx, -0.35, -0.24, 0.7, 0.48, 0.12);
      ctx.fill();
      break;
    }
    case 'walk': {
      ctx.lineWidth = 0.2;
      ctx.beginPath();
      ctx.arc(0.05, -0.62, 0.2, 0, Math.PI * 2);
      ctx.fill();
      ctx.beginPath();
      ctx.moveTo(0.02, -0.34);
      ctx.lineTo(-0.04, 0.2);
      ctx.moveTo(0, -0.22);
      ctx.lineTo(-0.38, 0.0);
      ctx.moveTo(0.02, -0.2);
      ctx.lineTo(0.4, 0.12);
      ctx.moveTo(-0.04, 0.2);
      ctx.lineTo(-0.34, 0.78);
      ctx.moveTo(-0.04, 0.2);
      ctx.lineTo(0.3, 0.74);
      ctx.stroke();
      break;
    }
    default: {
      ctx.beginPath();
      ctx.arc(0, 0, 0.42, 0, Math.PI * 2);
      ctx.fill();
    }
  }
  ctx.restore();
}

function drawMarker(ctx: Ctx2D, v: View, pal: MapPalette, spec: MapSpec, pos: { x: number; y: number }, heading: number, p: number): void {
  const r = Math.max(10, v.ref * 0.027);
  ctx.save();
  ctx.translate(pos.x, pos.y);
  // Pulse (deterministic, from the progress of the clip).
  const pulse = (Math.sin(p * Math.PI * 14) + 1) / 2;
  ctx.fillStyle = pal.route;
  ctx.globalAlpha = 0.18 + 0.1 * pulse;
  ctx.beginPath();
  ctx.arc(0, 0, r * (1.5 + 0.35 * pulse), 0, Math.PI * 2);
  ctx.fill();
  ctx.globalAlpha = 1;
  ctx.shadowColor = 'rgba(0,0,0,0.35)';
  ctx.shadowBlur = r * 0.55;
  ctx.shadowOffsetY = r * 0.18;
  ctx.fillStyle = pal.badge;
  ctx.beginPath();
  ctx.arc(0, 0, r, 0, Math.PI * 2);
  ctx.fill();
  ctx.shadowColor = 'rgba(0,0,0,0)';
  ctx.shadowBlur = 0;
  ctx.shadowOffsetY = 0;
  ctx.lineWidth = Math.max(2, r * 0.12);
  ctx.strokeStyle = pal.route;
  ctx.stroke();
  const flies = spec.transport === 'plane' || spec.transport === 'car' || spec.transport === 'train' || spec.transport === 'boat';
  drawIcon(ctx, spec.transport, r * (spec.transport === 'walk' ? 0.62 : 0.6), flies ? heading : 0, pal.badgeIcon, pal.badge);
  ctx.restore();
}

function drawStops(ctx: Ctx2D, spec: MapSpec, v: View, pal: MapPalette, arrival: number[], p: number, taken: Occupied[]): void {
  const { ref, w, h } = v;
  const dot = Math.max(5, ref * 0.0125);
  const fontPx = Math.max(11, ref * 0.032);
  const placed: Occupied[] = [...taken];
  spec.stops.forEach((stop, i) => {
    const at = worldToScreen(v.cam, w, h, project(stop.lat, stop.lon));
    const reached = clamp01((p - (arrival[i] as number)) / 0.04);
    // The dot is always there (the stop is part of the plan); it fills in when reached.
    ctx.beginPath();
    ctx.arc(at.x, at.y, dot * 1.25, 0, Math.PI * 2);
    ctx.fillStyle = pal.stopRing;
    ctx.fill();
    ctx.beginPath();
    ctx.arc(at.x, at.y, dot * (0.55 + 0.45 * reached), 0, Math.PI * 2);
    ctx.fillStyle = reached > 0.02 ? pal.stop : pal.routeFuture;
    ctx.fill();
    if (reached <= 0.02 || stop.showLabel === false || !stop.label) {
      return;
    }
    // The label pops in next to the dot, on the side that is free.
    setLabelFont(ctx, pal, fontPx, 700);
    const tw = ctx.measureText(stop.label).width;
    const padX = fontPx * 0.62;
    const bw = tw + padX * 2;
    const bh = fontPx * 1.75;
    const gap = dot * 2.1;
    const slots = [
      { x: at.x + gap * 0.4, y: at.y - gap - bh },
      { x: at.x + gap * 0.4, y: at.y + gap },
      { x: at.x - gap * 0.4 - bw, y: at.y - gap - bh },
      { x: at.x - gap * 0.4 - bw, y: at.y + gap },
    ];
    let chosen = slots[0] as { x: number; y: number };
    for (const s of slots) {
      const box = { x: s.x, y: s.y, w: bw, h: bh };
      if (!overlaps(box, placed) && s.x > w * 0.02 && s.x + bw < w * 0.98 && s.y > h * 0.02 && s.y + bh < h * 0.98) {
        chosen = s;
        break;
      }
    }
    placed.push({ x: chosen.x, y: chosen.y, w: bw, h: bh });
    const k = smooth(reached);
    ctx.save();
    ctx.globalAlpha = k;
    const cx = chosen.x + bw / 2;
    const cy = chosen.y + bh / 2;
    ctx.translate(cx, cy + (1 - k) * bh * 0.35);
    ctx.scale(0.88 + 0.12 * k, 0.88 + 0.12 * k);
    ctx.translate(-cx, -cy);
    ctx.shadowColor = 'rgba(0,0,0,0.25)';
    ctx.shadowBlur = fontPx * 0.5;
    ctx.shadowOffsetY = fontPx * 0.15;
    roundRectPath(ctx, chosen.x, chosen.y, bw, bh, bh / 2);
    ctx.fillStyle = pal.pillFill;
    ctx.fill();
    ctx.shadowColor = 'rgba(0,0,0,0)';
    ctx.shadowBlur = 0;
    ctx.shadowOffsetY = 0;
    ctx.strokeStyle = pal.pillBorder;
    ctx.lineWidth = Math.max(1, fontPx * 0.06);
    ctx.stroke();
    ctx.fillStyle = pal.pillText;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillText(stop.label, cx, cy + fontPx * 0.04);
    ctx.restore();
  });
}

export interface MapDrawOptions {
  /** Online tiles drawn over the offline base (only with the project's opt-in). */
  tiles?: TileSet | null;
  /** Tiny credit line at the bottom (Natural Earth, GeoNames or the online provider). */
  attribution?: string;
}

/** Credit line for the data of a map. */
export function mapAttribution(spec: MapSpec, tiles?: TileSet | null): string {
  return spec.online && tiles ? '© OpenStreetMap contributors' : 'Natural Earth · GeoNames (CC BY 4.0)';
}

function drawTiles(ctx: Ctx2D, v: View, set: TileSet): void {
  const n = 2 ** set.z;
  for (const t of set.tiles) {
    const x0 = ((t.x / n) - v.cam.cx) * v.cam.scale + v.w / 2;
    const y0 = ((t.y / n) - v.cam.cy) * v.cam.scale + v.h / 2;
    const size = (v.cam.scale / n) + 0.6;
    ctx.drawImage(t.image, x0, y0, size, size);
  }
}

/**
 * One frame of the map at progress `p` (0..1 of the clip). `ctx` is a canvas of `w` x `h` pixels; everything is overwritten.
 * Same input, same pixels.
 */
export function drawMapFrame(ctx: Ctx2D, w: number, h: number, spec: MapSpec, p: number, geo: GeoData, options: MapDrawOptions = {}): void {
  const pal = PALETTES[spec.style] ?? PALETTES.classic;
  const ref = Math.min(h, w * 0.75);
  const stops = spec.stops;
  const legs = buildLegs(stops, spec.transport);
  const timeline = buildTimeline(legs);
  const portrait = h > w;
  const hasTitle = !!spec.title?.trim();
  const cam = cameraAt(spec, legs, timeline, p, { width: w, height: h, padding: portrait ? 0.16 : 0.18, top: hasTitle ? 0.1 : 0 });
  const half = { x: w / 2 / cam.scale, y: h / 2 / cam.scale };
  const margin = 0.08;
  const view: View = {
    cam,
    w,
    h,
    x0: cam.cx - half.x * (1 + margin),
    x1: cam.cx + half.x * (1 + margin),
    y0: cam.cy - half.y * (1 + margin),
    y1: cam.cy + half.y * (1 + margin),
    lonSpan: (w / cam.scale) * 360,
    ref,
  };

  ctx.save();
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  drawBase(ctx, geo, view, pal);
  if (options.tiles) {
    drawTiles(ctx, view, options.tiles);
  }
  const taken: Occupied[] = [];
  // Reserve the route and the stops so the context labels stay out of the way.
  for (const s of stops) {
    const at = worldToScreen(cam, w, h, project(s.lat, s.lon));
    taken.push({ x: at.x - ref * 0.1, y: at.y - ref * 0.07, w: ref * 0.2, h: ref * 0.14 });
  }
  if (!options.tiles) {
    drawContextLabels(ctx, geo, view, pal, taken);
  }

  const marker = markerAt(legs, timeline, stops, p);
  drawRoute(ctx, legs, view, pal, marker.leg, marker.t, p);
  drawStops(ctx, spec, view, pal, timeline.arrival, p, []);
  if (stops.length > 0) {
    const pos = worldToScreen(cam, w, h, marker.pos);
    drawMarker(ctx, view, pal, spec, pos, marker.heading, p);
  }

  // Vignette and, in the vintage style, a double frame.
  const vignette = ctx.createRadialGradient(w / 2, h / 2, Math.min(w, h) * 0.3, w / 2, h / 2, Math.max(w, h) * 0.78);
  const strength = spec.style === 'dark' ? 0.5 : spec.style === 'vintage' ? 0.34 : 0.1;
  const tint = spec.style === 'dark' ? '0,0,0' : spec.style === 'vintage' ? '70,45,15' : '20,40,60';
  // Eased ramp: a linear one shows its start as a ring on flat areas.
  for (let i = 0; i <= 8; i++) {
    const k = i / 8;
    vignette.addColorStop(k, `rgba(${tint},${(strength * k * k * (3 - 2 * k)).toFixed(4)})`);
  }
  ctx.fillStyle = vignette;
  ctx.fillRect(0, 0, w, h);
  if (pal.frame) {
    ctx.strokeStyle = 'rgba(77,55,32,0.65)';
    ctx.lineWidth = Math.max(1.5, ref * 0.003);
    const m = ref * 0.024;
    ctx.strokeRect(m, m, w - 2 * m, h - 2 * m);
    ctx.lineWidth = Math.max(1, ref * 0.0016);
    ctx.strokeRect(m * 1.5, m * 1.5, w - 3 * m, h - 3 * m);
  }

  if (hasTitle) {
    drawTitle(ctx, spec.title as string, w, h, ref, pal, clamp01(p / 0.08) * clamp01((1 - p) / 0.06 + 0.2));
  }
  const credit = options.attribution ?? mapAttribution(spec, options.tiles);
  ctx.font = `500 ${Math.max(8, ref * 0.0155)}px "Plus Jakarta Sans", ${FALLBACK}`;
  ctx.textAlign = 'right';
  ctx.textBaseline = 'alphabetic';
  ctx.fillStyle = spec.style === 'dark' ? 'rgba(220,228,240,0.45)' : 'rgba(40,50,60,0.5)';
  ctx.fillText(credit, w - ref * 0.045, h - ref * (pal.frame ? 0.05 : 0.025));
  ctx.restore();
}

function drawTitle(ctx: Ctx2D, title: string, w: number, h: number, ref: number, pal: MapPalette, alpha: number): void {
  const size = Math.max(14, ref * 0.062);
  ctx.save();
  ctx.globalAlpha = alpha;
  ctx.font = `${pal.frame ? 'italic ' : ''}${pal.frame ? 600 : 700} ${size}px "${pal.fontTitle}", ${FALLBACK}`;
  ctx.textAlign = 'left';
  ctx.textBaseline = 'alphabetic';
  const x = w * 0.075;
  const y = h * 0.1 + size * 0.4;
  ctx.fillStyle = pal.title;
  ctx.shadowColor = pal.labelHalo;
  ctx.shadowBlur = size * 0.5;
  ctx.fillText(title, x, y);
  ctx.shadowBlur = 0;
  ctx.fillStyle = pal.route;
  ctx.fillRect(x, y + size * 0.28, ref * 0.07, Math.max(3, ref * 0.006));
  ctx.restore();
}
