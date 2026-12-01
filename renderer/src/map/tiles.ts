// Optional detailed map from online tiles. Only used when the project opted in (the plan says `online`): the area of the map (never the photos or
// their coordinates beyond the tile numbers of the route's bounding box) is requested from the tile service. Everything else stays offline.
import type { MapSpec } from '../plan.js';
import { buildLegs, buildTimeline, cameraAt } from './mapRoute.js';

/** Where tile images come from. The export page and the desktop app each provide one (with the disk cache, user agent and rate limit of the service). */
export interface TileProvider {
  get(z: number, x: number, y: number): Promise<ImageBitmap | null>;
}

let provider: TileProvider | null = null;

export function setTileProvider(p: TileProvider | null): void {
  provider = p;
}

export interface TilePlan {
  z: number;
  x0: number;
  y0: number;
  x1: number;
  y1: number;
}

/** Most tiles one map may ask for: a map is a few dozen tiles, never a bulk download. */
export const MAX_TILES = 36;

/**
 * The zoom level and tile range that cover everything the camera will show (its widest view, at the end of the route, in a frame of the given size)
 * with some room around it, using at most `MAX_TILES` tiles.
 */
export function planTiles(spec: MapSpec, width = 1920, height = 1080): TilePlan | null {
  if (spec.stops.length === 0) {
    return null;
  }
  const legs = buildLegs(spec.stops, spec.transport);
  const timeline = buildTimeline(legs);
  const portrait = height > width;
  const cam = cameraAt(spec, legs, timeline, 1, { width, height, padding: portrait ? 0.16 : 0.18, top: spec.title?.trim() ? 0.1 : 0 });
  // The first frames are 5 % closer, so the widest view is the last; add a margin for the labels at the edge.
  const halfW = (width / 2 / cam.scale) * 1.18;
  const halfH = (height / 2 / cam.scale) * 1.18;
  const minX = cam.cx - halfW;
  const maxX = cam.cx + halfW;
  const minY = cam.cy - halfH;
  const maxY = cam.cy + halfH;
  for (let z = 12; z >= 2; z--) {
    const n = 2 ** z;
    const x0 = Math.floor(Math.max(0, minX) * n);
    const x1 = Math.floor(Math.min(0.999999, maxX) * n);
    const y0 = Math.floor(Math.max(0, minY) * n);
    const y1 = Math.floor(Math.min(0.999999, maxY) * n);
    if ((x1 - x0 + 1) * (y1 - y0 + 1) <= MAX_TILES) {
      return { z, x0, y0, x1, y1 };
    }
  }
  return null;
}

export interface TileSet {
  z: number;
  tiles: { x: number; y: number; image: ImageBitmap }[];
}

const loaded = new Map<string, Promise<TileSet | null>>();

/** Loads the tiles of a map once (the same map in the preview and the export asks the provider, which caches on disk). Null when there is no provider or nothing came. */
export function loadTiles(spec: MapSpec, width = 1920, height = 1080): Promise<TileSet | null> {
  const plan = planTiles(spec, width, height);
  if (!plan || !provider) {
    return Promise.resolve(null);
  }
  const key = `${plan.z}/${plan.x0}-${plan.x1}/${plan.y0}-${plan.y1}`;
  let p = loaded.get(key);
  if (!p) {
    const source = provider;
    p = (async () => {
      const wanted: { x: number; y: number }[] = [];
      for (let y = plan.y0; y <= plan.y1; y++) {
        for (let x = plan.x0; x <= plan.x1; x++) {
          wanted.push({ x, y });
        }
      }
      const tiles: TileSet['tiles'] = [];
      for (const t of wanted) {
        try {
          const image = await source.get(plan.z, t.x, t.y);
          if (image) {
            tiles.push({ x: t.x, y: t.y, image });
          }
        } catch {
          // a missing tile leaves the offline map showing through
        }
      }
      return tiles.length > 0 ? { z: plan.z, tiles } : null;
    })();
    loaded.set(key, p);
  }
  return p;
}
