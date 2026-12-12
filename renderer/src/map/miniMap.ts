// The corner inset of a photo or video that shows where on the GPX track it was taken, in the style of the film's map.
import type { PlanMiniMap } from '../plan.js';
import type { GeoData } from './geoData.js';
import { drawBaseMap, PALETTES, roundRectPath, type MapView } from './mapDraw.js';
import { project, worldToScreen, type Camera, type World } from './mapRoute.js';
import { isHexColor } from './vehicles.js';

type Ctx2D = OffscreenCanvasRenderingContext2D | CanvasRenderingContext2D;

/** Share of the frame width a corner inset takes. */
export const MINI_MAP_WIDTH = 0.22;
/** Inset shape: width over height. */
export const MINI_MAP_ASPECT = 1.35;

/** Nearest vertex of a track to a position, as an index (how much of the track is behind the marker). */
export function nearestTrackIndex(track: [number, number][], at: [number, number]): number {
  let best = 0;
  let bestD = Infinity;
  const k = Math.cos((at[0] * Math.PI) / 180);
  for (let i = 0; i < track.length; i++) {
    const t = track[i] as [number, number];
    const d = (t[0] - at[0]) ** 2 + ((t[1] - at[1]) * k) ** 2;
    if (d < bestD) {
      bestD = d;
      best = i;
    }
  }
  return best;
}

/** Rectangle of the inset in a frame of `w` x `h`. */
export function miniMapRect(w: number, h: number, corner: PlanMiniMap['corner']): { x: number; y: number; w: number; h: number } {
  const bw = Math.round(w * MINI_MAP_WIDTH);
  const bh = Math.round(bw / MINI_MAP_ASPECT);
  const margin = Math.round(Math.min(w, h * 1.4) * 0.035);
  const x = corner === 'tl' || corner === 'bl' ? margin : w - margin - bw;
  const y = corner === 'tl' || corner === 'tr' ? margin : h - margin - bh;
  return { x, y, w: bw, h: bh };
}

/** Where the marker is at progress `p` of the clip. */
export function miniMapPosition(mini: PlanMiniMap, p: number): [number, number] {
  return [mini.from[0] + (mini.to[0] - mini.from[0]) * p, mini.from[1] + (mini.to[1] - mini.from[1]) * p];
}

/** Camera that frames the whole track inside the inset. */
export function miniMapCamera(track: [number, number][], rw: number, rh: number): Camera {
  const worlds = track.map((t) => project(t[0], t[1]));
  const x0 = Math.min(...worlds.map((q) => q.x));
  const x1 = Math.max(...worlds.map((q) => q.x));
  const y0 = Math.min(...worlds.map((q) => q.y));
  const y1 = Math.max(...worlds.map((q) => q.y));
  const lat = ((track[0] as [number, number])[0] + (track[track.length - 1] as [number, number])[0]) / 2;
  const minSpan = 12 / (40075 * Math.max(0.05, Math.cos((lat * Math.PI) / 180)));
  const pad = 0.16;
  const scale = Math.min((rw * (1 - 2 * pad)) / Math.max(x1 - x0, minSpan), (rh * (1 - 2 * pad)) / Math.max(y1 - y0, minSpan));
  return { cx: (x0 + x1) / 2, cy: (y0 + y1) / 2, scale };
}

/** Part of the frame the inset can paint (its card and the soft shadow under it), in frame pixels from the top left. */
export function miniMapPaintRect(w: number, h: number, corner: PlanMiniMap['corner']): { x: number; y: number; w: number; h: number } {
  const r = miniMapRect(w, h, corner);
  const m = Math.ceil(r.h * 0.25);
  return { x: r.x - m, y: r.y - m, w: r.w + 2 * m, h: r.h + 2 * m };
}

/**
 * What of the inset changes with the progress `p`: where the marker is (to a quarter of a pixel) and how much of the track is behind it. Two progresses with the same
 * string draw the same inset.
 */
export function miniMapState(mini: PlanMiniMap, w: number, h: number, p: number): string {
  if (mini.track.length < 2) {
    return '';
  }
  const r = miniMapRect(w, h, mini.corner);
  const cam = miniMapCamera(mini.track, r.w, r.h);
  const at = miniMapPosition(mini, p);
  const s = worldToScreen(cam, r.w, r.h, project(at[0], at[1]));
  return `${Math.round(s.x * 4)},${Math.round(s.y * 4)},${nearestTrackIndex(mini.track, at)}`;
}

/** Draws the inset straight onto the frame canvas (`w` x `h`); `p` is the progress of the clip, 0..1. */
export function drawMapInset(ctx: Ctx2D, w: number, h: number, mini: PlanMiniMap, geo: GeoData, p: number): void {
  drawMapInsetBase(ctx, w, h, mini, geo);
  drawMapInsetTrack(ctx, w, h, mini, p);
}

/** The part of the inset that does not change over the clip: the card with its shadow and the map. */
export function drawMapInsetBase(ctx: Ctx2D, w: number, h: number, mini: PlanMiniMap, geo: GeoData): void {
  const pal = PALETTES[mini.style] ?? PALETTES.classic;
  const r = miniMapRect(w, h, mini.corner);
  const track = mini.track;
  if (track.length < 2) {
    return;
  }
  const cam = miniMapCamera(track, r.w, r.h);
  const half = { x: r.w / 2 / cam.scale, y: r.h / 2 / cam.scale };
  const view: MapView = {
    cam,
    w: r.w,
    h: r.h,
    x0: cam.cx - half.x * 1.08,
    x1: cam.cx + half.x * 1.08,
    y0: cam.cy - half.y * 1.08,
    y1: cam.cy + half.y * 1.08,
    lonSpan: (r.w / cam.scale) * 360,
    ref: Math.min(r.h, r.w * 0.75) * 2.6,
  };
  const radius = r.h * 0.12;

  ctx.save();
  ctx.translate(r.x, r.y);
  // Soft shadow under the card, then the card itself.
  ctx.shadowColor = 'rgba(0,0,0,0.38)';
  ctx.shadowBlur = r.h * 0.12;
  ctx.shadowOffsetY = r.h * 0.03;
  roundRectPath(ctx, 0, 0, r.w, r.h, radius);
  ctx.fillStyle = pal.sea;
  ctx.fill();
  ctx.shadowColor = 'rgba(0,0,0,0)';
  ctx.shadowBlur = 0;
  ctx.shadowOffsetY = 0;
  roundRectPath(ctx, 0, 0, r.w, r.h, radius);
  ctx.clip();
  drawBaseMap(ctx, geo, view, pal);
  ctx.restore();
}

/** The part of the inset that moves with the progress `p`: the track done so far, the marker and the border, over `drawMapInsetBase`. */
export function drawMapInsetTrack(ctx: Ctx2D, w: number, h: number, mini: PlanMiniMap, p: number): void {
  const pal = PALETTES[mini.style] ?? PALETTES.classic;
  const r = miniMapRect(w, h, mini.corner);
  const track = mini.track;
  if (track.length < 2) {
    return;
  }
  const worlds = track.map((t) => project(t[0], t[1]));
  const cam = miniMapCamera(track, r.w, r.h);
  const radius = r.h * 0.12;
  ctx.save();
  ctx.translate(r.x, r.y);
  roundRectPath(ctx, 0, 0, r.w, r.h, radius);
  ctx.clip();

  const screen = (q: World): { x: number; y: number } => worldToScreen(cam, r.w, r.h, q);
  const at = miniMapPosition(mini, p);
  const here = nearestTrackIndex(track, at);
  const width = Math.max(2, r.h * 0.034);
  ctx.lineCap = 'round';
  ctx.lineJoin = 'round';
  const stroke = (pts: World[], color: string, lw: number): void => {
    ctx.beginPath();
    pts.forEach((q, i) => {
      const s = screen(q);
      if (i === 0) {
        ctx.moveTo(s.x, s.y);
      } else {
        ctx.lineTo(s.x, s.y);
      }
    });
    ctx.strokeStyle = color;
    ctx.lineWidth = lw;
    ctx.stroke();
  };
  const here2 = project(at[0], at[1]);
  stroke(worlds, pal.routeFuture, width * 0.9);
  const done = [...worlds.slice(0, here + 1), here2];
  stroke(done, pal.routeCasing, width * 1.8);
  stroke(done, pal.route, width);
  // Start and end of the track as small dots, the marker on top.
  for (const q of [worlds[0] as World, worlds[worlds.length - 1] as World]) {
    const s = screen(q);
    ctx.beginPath();
    ctx.arc(s.x, s.y, width * 0.95, 0, Math.PI * 2);
    ctx.fillStyle = pal.stopRing;
    ctx.fill();
    ctx.beginPath();
    ctx.arc(s.x, s.y, width * 0.55, 0, Math.PI * 2);
    ctx.fillStyle = pal.stop;
    ctx.fill();
  }
  const m = screen(here2);
  const mr = Math.max(4, r.h * 0.075);
  ctx.beginPath();
  ctx.arc(m.x, m.y, mr * 1.9, 0, Math.PI * 2);
  ctx.fillStyle = pal.route;
  ctx.globalAlpha = 0.25;
  ctx.fill();
  ctx.globalAlpha = 1;
  ctx.beginPath();
  ctx.arc(m.x, m.y, mr, 0, Math.PI * 2);
  ctx.fillStyle = isHexColor(mini.color) ? (mini.color as string) : pal.badge;
  ctx.fill();
  ctx.lineWidth = Math.max(2, mr * 0.34);
  ctx.strokeStyle = pal.route;
  ctx.stroke();
  ctx.restore();

  // Border on top of the map.
  ctx.save();
  ctx.translate(r.x, r.y);
  roundRectPath(ctx, 0, 0, r.w, r.h, radius);
  ctx.lineWidth = Math.max(1.5, r.h * 0.016);
  ctx.strokeStyle = mini.style === 'dark' ? 'rgba(244,178,75,0.7)' : 'rgba(255,255,255,0.92)';
  ctx.stroke();
  ctx.restore();
}
