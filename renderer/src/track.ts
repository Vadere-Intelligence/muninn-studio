// Tracked items: a text or an overlay that follows an object of a video scene. The server bakes the keyframes into `path` (one point per frame of the
// item, in frame fractions, smoothing and offset already applied); the renderer only reads it, so the preview and the export agree.

export interface TrackPoint {
  /** Seconds after the item appears. */
  t: number;
  x: number;
  y: number;
}

export interface TrackKeyframe {
  /** Source seconds after `sourceIn`. */
  t: number;
  x: number;
  y: number;
  manual?: boolean;
}

/** Mirror of `TrackSpec` in Muninn.Core (src/Muninn.Core/Model/Tracking.cs). */
export interface TrackSpec {
  clipId: string;
  sourceIn: number;
  keyframes: TrackKeyframe[];
  boxW: number;
  boxH: number;
  smoothing: number;
  offsetX: number;
  offsetY: number;
  lostAt?: number | null;
}

/** Where the path is `t` seconds after the item appears (linear between points, held at both ends). Null without a path. */
export function pathAt(path: readonly TrackPoint[] | null | undefined, t: number): { x: number; y: number } | null {
  if (!path || path.length === 0) {
    return null;
  }
  const first = path[0] as TrackPoint;
  const last = path[path.length - 1] as TrackPoint;
  if (t <= first.t) {
    return { x: first.x, y: first.y };
  }
  if (t >= last.t) {
    return { x: last.x, y: last.y };
  }
  let lo = 0;
  let hi = path.length - 1;
  while (hi - lo > 1) {
    const mid = (lo + hi) >> 1;
    if ((path[mid] as TrackPoint).t <= t) {
      lo = mid;
    } else {
      hi = mid;
    }
  }
  const a = path[lo] as TrackPoint;
  const b = path[hi] as TrackPoint;
  const k = b.t - a.t <= 1e-9 ? 0 : (t - a.t) / (b.t - a.t);
  return { x: a.x + (b.x - a.x) * k, y: a.y + (b.y - a.y) * k };
}

/** The item with its centre where the tracked object is `t` seconds after it appears; the item itself when it follows nothing. */
export function withTrackedPosition<T extends { x: number; y: number; path?: readonly TrackPoint[] | null }>(item: T, t: number): T {
  const p = pathAt(item.path, t);
  return p ? { ...item, x: p.x, y: p.y } : item;
}
