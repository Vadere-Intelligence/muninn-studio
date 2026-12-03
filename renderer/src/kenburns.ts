// Camera path through the points of a Ken Burns move that has `timing`. Same maths as
// src/Muninn.Core/Timeline/KenBurnsPath.cs: keep them identical (the parity test feeds both the same cases).
// The window moves on a monotone cubic through its centre and log(size): the zoom feels uniform, the speed never
// jumps, and it eases into and out of every pause and the ends.

import type { KenBurns, Rect } from './plan.js';

/** Seconds a stretch of unit visual distance takes at normal speed. */
export const SECONDS_PER_UNIT = 6;
/** Distance every stretch counts at least, so a tiny move still takes some time. */
export const MIN_DISTANCE = 0.15;
const MAX_HOLD_SHARE = 0.8;
const MIN_SIZE = 1e-4;

interface Path {
  channels: number[][]; // per point: cx, cy, ln w, ln h
  weights: number[]; // per stretch (index i = arriving at point i + 1)
  holds: number[]; // per point
}

function build(kb: KenBurns): Path {
  const rects: Rect[] = [kb.from, ...(kb.via ?? []), kb.to];
  const timing = kb.timing ?? null;
  const channels = rects.map((r) => [r.x + r.w / 2, r.y + r.h / 2, Math.log(Math.max(r.w, MIN_SIZE)), Math.log(Math.max(r.h, MIN_SIZE))]);
  const holds = rects.map((_, i) => (timing && i < timing.length ? Math.max(0, timing[i]?.hold ?? 0) : 0));
  const weights: number[] = [];
  for (let i = 1; i < rects.length; i++) {
    const s = timing && i < timing.length ? (timing[i]?.speed ?? 1) : 1;
    const speed = s > 0 ? Math.min(10, Math.max(0.1, s)) : 1;
    const a = channels[i - 1] as number[];
    const b = channels[i] as number[];
    const dist = Math.sqrt((b[0]! - a[0]!) * (b[0]! - a[0]!) + (b[1]! - a[1]!) * (b[1]! - a[1]!)) + 0.5 * Math.abs(b[2]! - a[2]!);
    weights.push((MIN_DISTANCE + dist) / speed);
  }
  return { channels, weights, holds };
}

/** Seconds the path takes when it is left to its own speeds: the pauses plus every stretch at its speed. */
export function naturalSeconds(kb: KenBurns): number {
  const path = build(kb);
  return path.holds.reduce((a, b) => a + b, 0) + path.weights.reduce((a, b) => a + SECONDS_PER_UNIT * b, 0);
}

/** Slope (per second) of a channel at every point: zero on pauses and eased ends, a harmonic mean of the neighbouring slopes elsewhere. */
function tangents(path: Path, channel: number, seg: number[], linearEnds: boolean): number[] {
  const n = seg.length;
  const slopes = seg.map((s, i) => ((path.channels[i + 1] as number[])[channel]! - (path.channels[i] as number[])[channel]!) / s);
  const m: number[] = [];
  for (let i = 0; i <= n; i++) {
    if ((path.holds[i] as number) > 0) {
      m.push(0);
    } else if (i === 0) {
      m.push(linearEnds ? (slopes[0] as number) : 0);
    } else if (i === n) {
      m.push(linearEnds ? (slopes[n - 1] as number) : 0);
    } else {
      const left = slopes[i - 1] as number;
      const right = slopes[i] as number;
      m.push(left * right <= 0 ? 0 : (2 * left * right) / (left + right));
    }
  }
  return m;
}

function hermite(p0: number, p1: number, m0: number, m1: number, s: number): number {
  const s2 = s * s;
  const s3 = s2 * s;
  return (2 * s3 - 3 * s2 + 1) * p0 + (s3 - 2 * s2 + s) * m0 + (-2 * s3 + 3 * s2) * p1 + (s3 - s2) * m1;
}

/** The window at a local frame of a clip of `frames` frames (only for moves with `timing`). */
export function cameraPathAt(kb: KenBurns, localFrame: number, frames: number, fps: number): Rect {
  const path = build(kb);
  const n = path.weights.length;
  const total = frames <= 1 ? 0 : (frames - 1) / fps;
  const u = frames <= 1 ? total : Math.min(total, Math.max(0, localFrame / fps));

  const holdSum = path.holds.reduce((a, b) => a + b, 0);
  const holdScale = holdSum > total * MAX_HOLD_SHARE && holdSum > 0 ? (total * MAX_HOLD_SHARE) / holdSum : 1;
  const moving = total - holdSum * holdScale;
  const weightSum = path.weights.reduce((a, b) => a + b, 0);

  const seg: number[] = [];
  const arrive: number[] = [0];
  const leave: number[] = [(path.holds[0] as number) * holdScale];
  for (let i = 1; i <= n; i++) {
    seg.push(Math.max(1e-9, (moving * (path.weights[i - 1] as number)) / weightSum));
    arrive.push((leave[i - 1] as number) + (seg[i - 1] as number));
    leave.push((arrive[i] as number) + (path.holds[i] as number) * holdScale);
  }

  const linearEnds = kb.easing === 'linear';
  const tans = [0, 1, 2, 3].map((c) => tangents(path, c, seg, linearEnds));
  const values = [0, 0, 0, 0];
  const at = (point: number): void => {
    for (let c = 0; c < 4; c++) {
      values[c] = (path.channels[point] as number[])[c] as number;
    }
  };
  if (u <= (leave[0] as number)) {
    at(0);
  } else {
    let found = false;
    for (let i = 1; i <= n && !found; i++) {
      if (u < (arrive[i] as number)) {
        const d = seg[i - 1] as number;
        const s = (u - (leave[i - 1] as number)) / d;
        for (let c = 0; c < 4; c++) {
          values[c] = hermite((path.channels[i - 1] as number[])[c]!, (path.channels[i] as number[])[c]!, (tans[c] as number[])[i - 1]! * d, (tans[c] as number[])[i]! * d, s);
        }
        found = true;
      } else if (u <= (leave[i] as number)) {
        at(i);
        found = true;
      }
    }
    if (!found) {
      at(n);
    }
  }

  const w = Math.min(1, Math.max(MIN_SIZE, Math.exp(values[2] as number)));
  const h = Math.min(1, Math.max(MIN_SIZE, Math.exp(values[3] as number)));
  return { x: Math.min(1 - w, Math.max(0, (values[0] as number) - w / 2)), y: Math.min(1 - h, Math.max(0, (values[1] as number) - h / 2)), w, h };
}
