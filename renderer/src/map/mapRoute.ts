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
  /** Straight distance in km (for the pace), or the length of the real track when the leg follows one. */
  km: number;
  /** What travels on this leg. */
  vehicle: MapTransport;
  /** The real track between the two stops (world units), when there is one: the leg follows it instead of the curve. */
  path?: World[];
  /** Cumulative length of `path` over its total, 0..1, one entry per point. */
  along?: number[];
}

/** How much a route bends, by vehicle: planes fly an arc, cars and trains follow a mild curve. */
const BEND: Record<string, number> = {
  car: 0.07, plane: 0.22, walk: 0.08, train: 0.04, boat: 0.1, dot: 0.06, van: 0.07, motorbike: 0.07, motorhome: 0.07, bike: 0.08, bus: 0.06,
  helicopter: 0.16, classic: 0.07, suv: 0.08, cruise: 0.1,
};

/** Vehicles that do not follow a road: they fly or sail straight between the stops even when there is a track. */
const OFF_TRACK = new Set(['plane', 'helicopter']);

/** A track point is only a stop's neighbour when it passes this close (km). */
const SNAP_KM = 25;

export interface RouteOptions {
  /** Vehicle of each leg; a missing or empty entry uses the film's. */
  vehicles?: (string | null)[] | null;
  /** Real track as `[lat, lon]`. */
  track?: [number, number][] | null;
}

/** Vehicle of leg `i`. */
export function legVehicle(transport: MapTransport, vehicles: (string | null)[] | null | undefined, i: number): MapTransport {
  const own = vehicles?.[i];
  return (own ? own : transport) as MapTransport;
}

/** The part of the track between two stops, as world points that start and end exactly on the stops. Null when the track does not go there. */
function trackBetween(track: [number, number][], from: number, a: MapStop, b: MapStop): { path: World[]; end: number } | null {
  const nearest = (stop: MapStop, start: number): { i: number; km: number } => {
    let best = -1;
    let km = Infinity;
    for (let i = start; i < track.length; i++) {
      const pt = track[i] as [number, number];
      const d = distanceKm(stop.lat, stop.lon, pt[0], pt[1]);
      if (d < km) {
        km = d;
        best = i;
      }
    }
    return { i: best, km };
  };
  const ia = nearest(a, from);
  if (ia.i < 0 || ia.km > SNAP_KM) {
    return null;
  }
  const ib = nearest(b, ia.i);
  if (ib.i < 0 || ib.km > SNAP_KM || ib.i - ia.i < 2) {
    return null;
  }
  const path: World[] = [project(a.lat, a.lon)];
  for (let i = ia.i + 1; i < ib.i; i++) {
    const pt = track[i] as [number, number];
    path.push(project(pt[0], pt[1]));
  }
  path.push(project(b.lat, b.lon));
  return { path, end: ib.i };
}

function alongOf(path: World[]): { along: number[]; km: number } {
  const lens: number[] = [0];
  let total = 0;
  let km = 0;
  for (let i = 1; i < path.length; i++) {
    const a = path[i - 1] as World;
    const b = path[i] as World;
    total += Math.hypot(b.x - a.x, b.y - a.y);
    lens.push(total);
    const pa = unproject(a.x, a.y);
    const pb = unproject(b.x, b.y);
    km += distanceKm(pa.lat, pa.lon, pb.lat, pb.lon);
  }
  return { along: lens.map((l) => (total > 0 ? l / total : 0)), km };
}

export function buildLegs(stops: MapStop[], transport: MapTransport, route: RouteOptions = {}): Leg[] {
  const legs: Leg[] = [];
  let cursor = 0;
  for (let i = 0; i + 1 < stops.length; i++) {
    const a = stops[i] as MapStop;
    const b = stops[i + 1] as MapStop;
    const vehicle = legVehicle(transport, route.vehicles, i);
    const from = project(a.lat, a.lon);
    const to = project(b.lat, b.lon);
    const followed = route.track && route.track.length > 2 && !OFF_TRACK.has(vehicle) ? trackBetween(route.track, cursor, a, b) : null;
    if (followed) {
      cursor = followed.end;
      const { along, km } = alongOf(followed.path);
      legs.push({ from, to, control: { x: (from.x + to.x) / 2, y: (from.y + to.y) / 2 }, km, vehicle, path: followed.path, along });
      continue;
    }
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
    const bend = (BEND[vehicle] ?? 0.07) * len;
    legs.push({
      from,
      to,
      control: { x: (from.x + to.x) / 2 + (px / norm) * bend, y: (from.y + to.y) / 2 + (py / norm) * bend },
      km: distanceKm(a.lat, a.lon, b.lat, b.lon),
      vehicle,
    });
  }
  return legs;
}

/** Where a track leg is at fraction `t` of its length: segment index and the position inside it. */
function onPath(leg: Leg, t: number): { i: number; k: number } {
  const along = leg.along as number[];
  const path = leg.path as World[];
  const at = Math.min(1, Math.max(0, t));
  let lo = 0;
  let hi = path.length - 1;
  while (hi - lo > 1) {
    const mid = (lo + hi) >> 1;
    if ((along[mid] as number) <= at) {
      lo = mid;
    } else {
      hi = mid;
    }
  }
  const span = (along[hi] as number) - (along[lo] as number);
  return { i: lo, k: span > 1e-12 ? (at - (along[lo] as number)) / span : 0 };
}

export function pointOnLeg(leg: Leg, t: number): World {
  if (leg.path && leg.along) {
    const { i, k } = onPath(leg, t);
    const a = leg.path[i] as World;
    const b = leg.path[Math.min(leg.path.length - 1, i + 1)] as World;
    return { x: a.x + (b.x - a.x) * k, y: a.y + (b.y - a.y) * k };
  }
  const u = 1 - t;
  return { x: u * u * leg.from.x + 2 * u * t * leg.control.x + t * t * leg.to.x, y: u * u * leg.from.y + 2 * u * t * leg.control.y + t * t * leg.to.y };
}

/** Direction of travel at `t` on a leg (radians, screen space: x right, y down). */
export function headingOnLeg(leg: Leg, t: number): number {
  if (leg.path && leg.along) {
    // A track zigzags a little: the heading is taken over a short stretch so the vehicle does not shake.
    const a = pointOnLeg(leg, Math.max(0, t - 0.03));
    const b = pointOnLeg(leg, Math.min(1, t + 0.03));
    return Math.atan2(b.y - a.y, b.x - a.x);
  }
  const u = 1 - t;
  const dx = 2 * u * (leg.control.x - leg.from.x) + 2 * t * (leg.to.x - leg.control.x);
  const dy = 2 * u * (leg.control.y - leg.from.y) + 2 * t * (leg.to.y - leg.control.y);
  return Math.atan2(dy, dx);
}

/** Points of a leg from its start to fraction `upTo`, for drawing. A curve is sampled; a track keeps its own vertices (thinned when there are many). */
export function legSamples(leg: Leg, upTo: number, steps = 40): World[] {
  if (leg.path && leg.along) {
    const out: World[] = [leg.path[0] as World];
    const stride = Math.max(1, Math.floor(leg.path.length / 300));
    const end = onPath(leg, upTo);
    for (let i = 1; i <= end.i; i += stride) {
      out.push(leg.path[i] as World);
    }
    out.push(pointOnLeg(leg, upTo));
    return out;
  }
  const out: World[] = [];
  const n = Math.max(2, Math.ceil(steps * Math.max(0.05, upTo)));
  for (let i = 0; i <= n; i++) {
    out.push(pointOnLeg(leg, (i / n) * upTo));
  }
  return out;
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
  const current = boxOf([...worlds.slice(0, leg + 2), ...(legs[leg]?.path ?? [])]);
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
