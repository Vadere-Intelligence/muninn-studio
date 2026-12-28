// The rules of the maps for an agent: the one Muninn makes, its places, vehicles and look, the route of a GPS file and the small map in a corner. Each calls
// the functions of `MapPanel`, `GpxSection` and the settings of the film. An agent never gets a latitude: it names the places by their number.
import { VEHICLE_COLORS, VEHICLES, type MapSpec, type MapStop, type MapTransport } from 'muninn-renderer';
import { dataLabel } from '@/lib/dataLabels';
import { holdLength, mapClip, visibleSeconds } from '@/lib/edit';
import { addableStops, changeMap, withLeg, withStops } from '@/lib/mapEdit';
import { setMapSettings } from '@/lib/text';
import type { Clip, Film, Project } from '@/lib/types';
import { compact, filmOf, hostOf, itemAt, sceneOf, sceneOfKind, short } from './common';
import { RuleError, type Read, type Rule } from './rule';

const NONE = { kind: 'none' } as const;
const UPDATE = { kind: 'update' } as const;

/** The map scene the agent names; when the film has only one, that one. */
function mapScene(film: Film, id: unknown): Clip & { map: MapSpec } {
  const maps = film.tracks.visual.filter((c) => c.kind === 'map' && c.map);
  if (id === undefined && maps.length !== 1) {
    throw new RuleError(maps.length === 0 ? 'no-map' : 'which-map', { scenes: maps.map((c) => c.id).join(', ') });
  }
  const clip = id === undefined ? maps[0]! : sceneOf(film, id);
  if (clip.kind !== 'map' || !clip.map) {
    throw new RuleError('map-only', { scene: clip.id });
  }
  return clip as Clip & { map: MapSpec };
}

function vehicle(id: string): MapTransport {
  if (!VEHICLES.some((v) => v.id === id)) {
    throw new RuleError('unknown-choice', { value: id, what: 'vehicle' });
  }
  return id as MapTransport;
}

/** Whether the panel takes both for the same place. */
const isAt = (stop: MapStop, place: Pick<MapStop, 'lat' | 'lon'>): boolean => addableStops({ stops: [stop] } as MapSpec, [place as MapStop]).length === 0;

interface StopArg {
  stop?: number;
  place?: number;
  label?: string;
}

/** The places in the order the agent gives: those of the map by their number, and those of the film that are not on it yet. */
function chosenStops(spec: MapSpec, wanted: StopArg[], places: MapStop[]): MapStop[] {
  const chosen: MapStop[] = [];
  for (const w of wanted) {
    if ((w.stop === undefined) === (w.place === undefined)) {
      throw new RuleError('one-of', { fields: 'stop, place' });
    }
    const from = w.stop !== undefined ? itemAt(spec.stops, w.stop, 'stop') : itemAt(places, w.place, 'place');
    const repeated = w.stop !== undefined ? chosen.some((s) => s.id === from.id) : chosen.some((s) => isAt(s, from));
    if (repeated) {
      throw new RuleError('repeated-place', { place: w.stop ?? w.place! });
    }
    // a place that is not on the map yet has the number of another
    chosen.push({ ...from, id: w.stop !== undefined ? from.id : `new${chosen.length}`, label: w.label ?? from.label });
  }
  return chosen;
}

const setMap: Rule = (project, args) => {
  const a = args as { stops?: StopArg[]; legs?: { leg: number; vehicle: string }[]; vehicle?: string; color?: string; title?: string; style?: MapSpec['style']; seconds?: number; automaticSeconds?: boolean; places?: MapStop[] };
  const clip = mapScene(filmOf(project), args.scene);
  const spec = (p: Project): MapSpec => filmOf(p).tracks.visual.find((c) => c.id === clip.id)!.map!;
  let next = project;
  const change = (part: Partial<MapSpec>): void => {
    if (Object.entries(part).some(([k, v]) => JSON.stringify(spec(next)[k as keyof MapSpec] ?? null) !== JSON.stringify(v ?? null))) {
      next = changeMap(next, clip.id, part);
    }
  };
  if (a.stops) {
    change(withStops(clip.map, chosenStops(clip.map, a.stops, a.places ?? [])));
  }
  if (a.vehicle !== undefined) {
    change({ transport: vehicle(a.vehicle) });
  }
  for (const { leg, vehicle: id } of a.legs ?? []) {
    const count = spec(next).stops.length - 1;
    if (leg > count) {
      throw new RuleError('no-item', { what: 'leg', position: leg, count });
    }
    change(withLeg(spec(next), leg - 1, id === 'as-the-map' ? null : vehicle(id)));
  }
  if (a.color !== undefined) {
    change({ color: a.color === 'none' ? null : a.color });
  }
  if (a.title !== undefined) {
    change({ title: a.title.trim() || null });
  }
  if (a.style !== undefined) {
    change({ style: a.style });
  }
  if (a.seconds !== undefined && a.automaticSeconds) {
    throw new RuleError('one-of', { fields: 'seconds, automatic_seconds' });
  }
  if (a.seconds === undefined && !a.automaticSeconds) {
    return { project: next, step: UPDATE };
  }
  const seconds = a.seconds ?? null;
  return { project: holdLength(next, clip.id, seconds), step: { kind: 'update', options: { durations: { [clip.id]: seconds } } } };
};

const same = (project: Project, change: Parameters<typeof setMapSettings>[1]): boolean => Object.entries(change).every(([k, v]) => ({ mode: 'off', onlineTiles: false, ...filmOf(project).map })[k] === v);

const settings = (project: Project, change: Parameters<typeof setMapSettings>[1]): ReturnType<Rule> => ({ project: same(project, change) ? project : setMapSettings(project, change), step: UPDATE });

const CORNERS = { 'top-left': 'tl', 'top-right': 'tr', 'bottom-left': 'bl', 'bottom-right': 'br', none: null } as const;

/** The small map that shows where on the route a scene was taken. */
const corner: Rule = (project, args) => {
  const film = filmOf(project);
  const wanted = CORNERS[args.corner as keyof typeof CORNERS];
  if (wanted !== null && (film.map?.track?.length ?? 0) < 2) {
    throw new RuleError('no-route');
  }
  const ids = args.scenes === undefined ? film.tracks.visual.filter((c) => c.kind !== 'map').map((c) => c.id) : [...new Set((args.scenes as string[]).map((id) => hostOf(film, sceneOfKind(film, id, 'photo', 'video').id)))];
  const changed = ids.filter((id) => (sceneOf(film, id).miniMap?.corner ?? null) !== wanted);
  return { project: changed.reduce((p, id) => mapClip(p, id, (c) => ({ ...c, miniMap: wanted ? { corner: wanted } : null })), project), step: NONE };
};

export const MAP_RULES: Readonly<Record<string, Rule>> = {
  'map.auto': (project, args) => settings(project, { mode: args.on ? 'auto' : 'off' }),
  'map.online': (project) => settings(project, { onlineTiles: true }),
  'map.offline': (project) => settings(project, { onlineTiles: false }),
  'map.set': setMap,
  'map.corner': corner,
};

// ---- reading ----

const options: Read = () => ({
  vehicles: VEHICLES.map((v) => ({ id: v.id, name: dataLabel('vehicle', v.id, v.label) })),
  colors: VEHICLE_COLORS.map((c) => ({ id: c.hex, name: dataLabel('vehicleColor', c.id, c.label) })),
});

/** The maps of the film with their places numbered, and the places of its photos (`places`, from the engine) that `map.set` can add. */
const view: Read = (project, args) => {
  const film = filmOf(project);
  const places = args.places as MapStop[];
  const scenesAt = (s: MapStop): string[] => film.tracks.visual.filter((c) => c.place?.lat != null && isAt(s, { lat: c.place.lat, lon: c.place.lon! })).map((c) => c.id);
  return {
    automatic: film.map?.mode === 'auto',
    online: film.map?.onlineTiles ?? false,
    routeLoaded: (film.map?.track?.length ?? 0) > 1,
    maps: film.tracks.visual.flatMap((c, index) =>
      c.map
        ? [
            compact({
              scene: c.id,
              refreshedByItself: c.map.auto ?? false,
              title: c.map.title,
              style: c.map.style,
              vehicle: c.map.transport,
              color: c.map.color,
              seconds: short(visibleSeconds(film, index), 2),
              lengthHeld: c.durationLocked ?? false,
              followsTheRoute: (c.map.track ?? film.map?.track ?? []).length > 1,
              stops: c.map.stops.map((s, i) => compact({ stop: i + 1, label: s.label, scenes: scenesAt(s), vehicleFromHere: c.map!.vehicles?.[i] })),
              canAdd: addableStops(c.map, places).map((p) => places.indexOf(p) + 1),
            }),
          ]
        : [],
    ),
    places: places.map((p, i) => ({ place: i + 1, label: p.label, photos: p.photos ?? 0, scenes: scenesAt(p) })),
    corners: film.tracks.visual.filter((c) => c.miniMap).map((c) => ({ scene: c.id, corner: Object.entries(CORNERS).find(([, v]) => v === c.miniMap!.corner)?.[0] ?? null })),
  };
};

export const MAP_READS: Readonly<Record<string, Read>> = {
  'map.options': options,
  'map.view': view,
};
