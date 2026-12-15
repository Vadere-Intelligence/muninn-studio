import { useEffect, useRef, useState } from 'react';
import type { PhotoPatch } from '@/player/PictureTiles';
import type { RpcMethod } from '@shared/api';
import type { SpotOp } from 'muninn-renderer';
import { rpc } from './rpc';

/**
 * The places that a result changed in the photo, at the photo's own size (`erase.preview` and `retouch.preview` with `full`). The reduced result shows
 * first; these come behind it and only once `wanted` (the person zoomed in), as they take seconds on a very big photo. Null until they are here. `key`
 * names the request: the answers of a dialog are kept, so going back to a step shows it sharp at once.
 */
export function useFullPatches(method: RpcMethod, params: object, key: string | null, wanted: boolean): { patches: readonly PhotoPatch[] | null; waiting: boolean } {
  const known = useRef(new Map<string, readonly PhotoPatch[]>());
  const [, arrived] = useState(0);
  const [failed, setFailed] = useState<string | null>(null);
  const latest = useRef(params);
  latest.current = params;
  const have = key !== null ? known.current.get(key) : undefined;
  const ask = key !== null && wanted && !have && failed !== key;
  useEffect(() => {
    if (!ask || key === null) {
      return;
    }
    let alive = true;
    const call = rpc<{ patches?: PhotoPatch[] }>(method, { ...latest.current, full: true });
    call.promise.then(
      (r) => {
        if (r.patches) {
          known.current.set(key, r.patches);
        }
        if (alive) {
          arrived((n) => n + 1);
          if (!r.patches) {
            setFailed(key);
          }
        }
      },
      // the reduced result stays on screen
      () => alive && setFailed(key),
    );
    return () => {
      alive = false;
      call.cancel();
    };
  }, [ask, key, method]);
  return { patches: have ?? null, waiting: ask };
}

/** The rectangle of the photo that a stroke may have changed (0..1), with room for its soft edge. */
export function spotBox(spot: Pick<SpotOp, 'points' | 'radius'>, aspect: number): { x: number; y: number; w: number; h: number } {
  // the radius is a share of the long side
  const rx = spot.radius * 1.6 * (aspect >= 1 ? 1 : 1 / aspect);
  const ry = spot.radius * 1.6 * (aspect >= 1 ? aspect : 1);
  const clamp = (v: number): number => Math.min(1, Math.max(0, v));
  const x0 = clamp(Math.min(...spot.points.map((p) => p.x)) - rx);
  const y0 = clamp(Math.min(...spot.points.map((p) => p.y)) - ry);
  return { x: x0, y: y0, w: clamp(Math.max(...spot.points.map((p) => p.x)) + rx) - x0, h: clamp(Math.max(...spot.points.map((p) => p.y)) + ry) - y0 };
}

/**
 * What to put over the photo while the full result of `now` is being made: the full result before it and, where a stroke came or went since, the reduced
 * result. So a new stroke shows at once and the rest of the photo does not turn soft.
 */
export function meanwhile(before: { patches: readonly PhotoPatch[]; spots: readonly SpotOp[] }, now: readonly SpotOp[], after: string, aspect: number): PhotoPatch[] {
  const same = (a: readonly SpotOp[], s: SpotOp): boolean => a.some((x) => x === s || x.id === s.id);
  const changed = [...now.filter((s) => !same(before.spots, s)), ...before.spots.filter((s) => !same(now, s))];
  return [...before.patches, ...changed.map((s) => spotBox(s, aspect)).map((box) => ({ path: after, region: box, source: box }))];
}
