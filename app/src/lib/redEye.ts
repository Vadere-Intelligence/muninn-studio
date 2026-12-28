// The marks of «Ojos rojos»: pure functions, for the editor and for the agent.
import type { RedEyeSpot } from 'muninn-renderer';

export interface EyeCandidate {
  x: number;
  y: number;
  r: number;
  red: boolean;
}

export const DEFAULT_SPOT_RADIUS = 0.012;
export const MAX_SPOTS = 16;

/** The mark a click at (x, y) makes: it snaps to a detected eye when one is close, otherwise it is free with `radius`. */
export function markAt(x: number, y: number, aspect: number, radius: number, eyes: EyeCandidate[]): RedEyeSpot {
  let best: EyeCandidate | null = null;
  let bestDistance = Infinity;
  for (const e of eyes) {
    const d = Math.hypot((e.x - x) * aspect, e.y - y);
    if (d < bestDistance) {
      best = e;
      bestDistance = d;
    }
  }
  if (best && bestDistance <= Math.max(best.r * 2.5, 0.02)) {
    return { x: best.x, y: best.y, r: best.r };
  }
  return { x, y, r: radius };
}

/** Index of the mark under a click, or -1. */
export function markIndexAt(spots: RedEyeSpot[], x: number, y: number, aspect: number): number {
  return spots.findIndex((s) => Math.hypot((s.x - x) * aspect, s.y - y) <= Math.max(s.r, 0.008));
}
