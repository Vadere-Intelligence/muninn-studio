// Geometry and timing of the animated travel map: projection, route curves, when the marker reaches each stop and where the camera looks.
// Pure functions (no canvas): the drawing code and the tests share them.
import type { MapSpec, MapStop, MapTransport } from '../plan.js';

export interface World {
  x: number;
  y: number;
}

/** Web Mercator in world units: x and y in 0..1 over the whole world, y growing southwards (screen order). */
export function project(lat: number, lon: number): World {
  const clamped = Math.max(-85.05112878, Math.min(85.05112878, lat));
  const sin = Math.sin((clamped * Math.PI) / 180);
  return { x: (lon + 180) / 360, y: 0.5 - Math.log((1 + sin) / (1 - sin)) / (4 * Math.PI) };
}

export function unproject(x: number, y: number): { lat: number; lon: number } {
  const lon = x * 360 - 180;
  const n = Math.PI - 2 * Math.PI * y;
  return { lat: (180 / Math.PI) * Math.atan(0.5 * (Math.exp(n) - Math.exp(-n))), lon };
}

/** Kilometres between two points. */
export function distanceKm(lat1: number, lon1: number, lat2: number, lon2: number): number {
  const R = 6371.0088;
  const p1 = (lat1 * Math.PI) / 180;
  const p2 = (lat2 * Math.PI) / 180;
  const dp = p2 - p1;
  const dl = ((lon2 - lon1) * Math.PI) / 180;
  const a = Math.sin(dp / 2) ** 2 + Math.cos(p1) * Math.cos(p2) * Math.sin(dl / 2) ** 2;
  return 2 * R * Math.asin(Math.min(1, Math.sqrt(a)));
}

export interface Leg {
  from: World;
  to: World;
  control: World;
  /** Straight distance in km (for the pace). */
  km: number;
}

/** How much a route bends, by vehicle: planes fly an arc, cars and trains follow a mild curve. */
const BEND: Record<MapTransport, number> = { car: 0.07, plane: 0.22, walk: 0.08, train: 0.04, boat: 0.1, dot: 0.06 };

export function buildLegs(stops: MapStop[], transport: MapTransport): Leg[] {
  const legs: Leg[] = [];
  for (let i = 0; i + 1 < stops.length; i++) {
    const a = stops[i] as MapStop;
    const b = stops[i + 1] as MapStop;
    const from = project(a.lat, a.lon);
    const to = project(b.lat, b.lon);
    const dx = to.x - from.x;
    const dy = to.y - from.y;
    const len = Math.hypot(dx, dy);
    let px = -dy;
    let py = dx;
    if (py > 0) {
      px = -px;
      py = -py;
    }
    const norm = Math.hypot(px, py) || 1;
    const bend = (BEND[transport] ?? 0.07) * len;
    legs.push({
      from,
      to,
      control: { x: (from.x + to.x) / 2 + (px / norm) * bend, y: (from.y + to.y) / 2 + (py / norm) * bend },
      km: distanceKm(a.lat, a.lon, b.lat, b.lon),
    });
  }
  return legs;
}

export function pointOnLeg(leg: Leg, t: number): World {
  const u = 1 - t;
  return { x: u * u * leg.from.x + 2 * u * t * leg.control.x + t * t * leg.to.x, y: u * u * leg.from.y + 2 * u * t * leg.control.y + t * t * leg.to.y };
}

/** Direction of travel at `t` on a leg (radians, screen space: x right, y down). */
export function headingOnLeg(leg: Leg, t: number): number {
  const u = 1 - t;
  const dx = 2 * u * (leg.control.x - leg.from.x) + 2 * t * (leg.to.x - leg.control.x);
  const dy = 2 * u * (leg.control.y - leg.from.y) + 2 * t * (leg.to.y - leg.control.y);
  return Math.atan2(dy, dx);
}

const smooth = (t: number): number => t * t * (3 - 2 * t);
const clamp01 = (v: number): number => Math.min(1, Math.max(0, v));

export interface Timeline {
  /** Progress (0..1 of the clip) at which the marker leaves stop i and arrives at stop i+1. */
  legStart: number[];
  legEnd: number[];
  /** Progress at which each stop is reached (stop 0 at the start of the travel). */
  arrival: number[];
  /** Start and end of the travel in clip progress. */
  travelStart: number;
  travelEnd: number;
}

/**
 * When the marker moves. A short hold at the start, the legs one after another (longer legs take longer, but not proportionally) with a
 * short pause at each stop, and a hold at the end.
 */
export function buildTimeline(legs: Leg[]): Timeline {
  const travelStart = 0.1;
  const travelEnd = 0.86;
  const n = legs.length;
  if (n === 0) {
    return { legStart: [], legEnd: [], arrival: [0], travelStart, travelEnd };
  }
  const dwell = n > 1 ? Math.min(0.045, 0.2 / (n - 1)) : 0;
  const room = travelEnd - travelStart - dwell * (n - 1);
  const longest = Math.max(1, ...legs.map((l) => l.km));
  const weights = legs.map((l) => 0.4 + Math.sqrt(l.km / longest));
  const total = weights.reduce((a, b) => a + b, 0);
  const legStart: number[] = [];
  const legEnd: number[] = [];
  const arrival: number[] = [travelStart];
  let cursor = travelStart;
  for (let i = 0; i < n; i++) {
    legStart.push(cursor);
    cursor += ((weights[i] as number) / total) * room;
    legEnd.push(cursor);
    arrival.push(cursor);
    cursor += dwell;
  }
  return { legStart, legEnd, arrival, travelStart, travelEnd };
}

export interface MarkerState {
  /** Leg the marker is on (the last leg after the end). */
  leg: number;
  /** Position along the leg, 0..1 (eased). */
  t: number;
  pos: World;
  heading: number;
  /** Stops reached so far, fractional: 1.5 = stop 0 done, halfway to stop 2 is not counted: it is the count of arrived stops. */
  arrived: number;
}

/** Marker at clip progress `p`. With no legs (a single stop) it stays on the stop. */
export function markerAt(legs: Leg[], timeline: Timeline, stops: MapStop[], p: number): MarkerState {
  if (legs.length === 0) {
    const only = stops[0];
    return { leg: 0, t: 0, pos: only ? project(only.lat, only.lon) : { x: 0.5, y: 0.5 }, heading: 0, arrived: only ? 1 : 0 };
  }
  let leg = 0;
  for (let i = 0; i < legs.length; i++) {
    if (p >= (timeline.legStart[i] as number)) {
      leg = i;
    }
  }
  const start = timeline.legStart[leg] as number;
  const end = timeline.legEnd[leg] as number;
  const raw = clamp01((p - start) / Math.max(1e-6, end - start));
  // Mostly steady, easing in and out a little: it reads as a vehicle, not as an elevator.
  const t = 0.45 * raw + 0.55 * smooth(raw);
  const l = legs[leg] as Leg;
  let arrived = 1;
  for (let i = 0; i < legs.length; i++) {
    if (p >= (timeline.legEnd[i] as number)) {
      arrived = i + 2;
    }
  }
  return { leg, t, pos: pointOnLeg(l, t), heading: headingOnLeg(l, Math.max(0.001, Math.min(0.999, t))), arrived };
}

export interface Camera {
  cx: number;
  cy: number;
  /** Pixels per world unit. */
  scale: number;
}

interface Box {
  x0: number;
  y0: number;
  x1: number;
  y1: number;
}

function boxOf(points: World[]): Box {
  return {
    x0: Math.min(...points.map((p) => p.x)),
    y0: Math.min(...points.map((p) => p.y)),
    x1: Math.max(...points.map((p) => p.x)),
    y1: Math.max(...points.map((p) => p.y)),
  };
}

/** What the camera wants to see at progress `p`: the current leg together with every stop already visited, widening as the route grows. */
function wantedBox(legs: Leg[], timeline: Timeline, stops: MapStop[], p: number): Box {
  const worlds = stops.map((s) => project(s.lat, s.lon));
  if (legs.length === 0) {
    return boxOf(worlds.length > 0 ? worlds : [{ x: 0.5, y: 0.5 }]);
  }
  // Which leg is "current": the one being travelled, or the next one during a pause.
  let leg = 0;
  let blend = 0;
  for (let i = 0; i < legs.length; i++) {
    if (p >= (timeline.legStart[i] as number)) {
      leg = i;
    }
  }
  const end = timeline.legEnd[leg] as number;
  if (leg < legs.length - 1 && p > end) {
    const next = timeline.legStart[leg + 1] as number;
    blend = clamp01((p - end) / Math.max(1e-6, next - end));
  }
  const current = boxOf(worlds.slice(0, leg + 2));
  if (blend === 0 || leg + 3 > worlds.length) {
    return current;
  }
  const ahead = boxOf(worlds.slice(0, leg + 3));
  const k = smooth(blend);
  return { x0: current.x0 + (ahead.x0 - current.x0) * k, y0: current.y0 + (ahead.y0 - current.y0) * k, x1: current.x1 + (ahead.x1 - current.x1) * k, y1: current.y1 + (ahead.y1 - current.y1) * k };
}

export interface CameraOptions {
  width: number;
  height: number;
  /** Fraction of the frame kept free on each side (labels, title). */
  padding?: number;
  /** Extra room above (title) as a fraction of the height. */
  top?: number;
}

/** Smallest area the camera shows, in km: a single stop does not zoom to street level. */
const MIN_SPAN_KM = 60;

/** Camera at clip progress `p`: the wanted area averaged over a short window (so legs hand over smoothly), with a slow push-in over the clip. */
export function cameraAt(spec: MapSpec, legs: Leg[], timeline: Timeline, p: number, options: CameraOptions): Camera {
  const { width, height } = options;
  const pad = options.padding ?? 0.17;
  const top = options.top ?? 0;
  const offsets = [-0.03, -0.015, 0, 0.02, 0.045, 0.07, 0.095];
  let x0 = 0;
  let y0 = 0;
  let x1 = 0;
  let y1 = 0;
  for (const o of offsets) {
    const b = wantedBox(legs, timeline, spec.stops, clamp01(p + o));
    x0 += b.x0;
    y0 += b.y0;
    x1 += b.x1;
    y1 += b.y1;
  }
  const n = offsets.length;
  x0 /= n;
  y0 /= n;
  x1 /= n;
  y1 /= n;
  const mid = unproject((x0 + x1) / 2, (y0 + y1) / 2);
  const worldPerKm = 1 / (40075 * Math.max(0.05, Math.cos((mid.lat * Math.PI) / 180)));
  const minSpan = MIN_SPAN_KM * worldPerKm;
  const spanX = Math.max(x1 - x0, minSpan);
  const spanY = Math.max(y1 - y0, minSpan);
  const usableW = width * (1 - 2 * pad);
  const usableH = height * (1 - 2 * pad - top);
  let scale = Math.min(usableW / spanX, usableH / spanY);
  scale *= 1 + 0.05 * (1 - smooth(clamp01(p)));
  return { cx: (x0 + x1) / 2, cy: (y0 + y1) / 2 - (top * height) / 2 / scale, scale };
}

export function worldToScreen(cam: Camera, width: number, height: number, w: World): { x: number; y: number } {
  return { x: (w.x - cam.cx) * cam.scale + width / 2, y: (w.y - cam.cy) * cam.scale + height / 2 };
}
