// Edits of a map scene: its places, what travels between them and how it looks.
import type { MapSpec, MapStop } from 'muninn-renderer';
import { mapClip } from './edit';
import type { Project } from './types';

/** A map the user changes is theirs: Muninn stops refreshing it with the film's places. */
export function changeMap(project: Project, clipId: string, next: Partial<MapSpec>): Project {
  return mapClip(project, clipId, (c) => (c.map ? { ...c, map: { ...c.map, ...next, auto: false } } : c));
}

/** The vehicle of each leg (null: that of the whole trip) of a map with `count` places; null when no leg has its own. */
function legVehicles(spec: MapSpec, count: number): (string | null)[] {
  return Array.from({ length: Math.max(0, count - 1) }, (_, i) => spec.vehicles?.[i] ?? null);
}

const orNull = (list: (string | null)[]): (string | null)[] | null => (list.some((v) => v) ? list : null);

export function withStops(spec: MapSpec, stops: MapStop[]): Partial<MapSpec> {
  return { stops: stops.map((s, i) => ({ ...s, id: `s${i + 1}` })), vehicles: orNull(legVehicles(spec, stops.length)) };
}

export function withLeg(spec: MapSpec, leg: number, vehicle: string | null): Partial<MapSpec> {
  const list = legVehicles(spec, spec.stops.length);
  list[leg] = vehicle;
  return { vehicles: orNull(list) };
}

/** The places of the film that are not on the map yet. */
export function addableStops(spec: MapSpec, places: MapStop[]): MapStop[] {
  return places.filter((p) => !spec.stops.some((s) => Math.abs(s.lat - p.lat) < 0.2 && Math.abs(s.lon - p.lon) < 0.2));
}
