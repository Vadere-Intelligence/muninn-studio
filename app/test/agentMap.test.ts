import type { MapSpec, MapStop } from 'muninn-renderer';
import { describe, expect, it } from 'vitest';
import { holdLength, mapClip } from '../src/lib/edit';
import { changeMap, withLeg, withStops } from '../src/lib/mapEdit';
import { setMapSettings } from '../src/lib/text';
import { READS } from '../src/agent/rules';
import type { Project } from '../src/lib/types';
import { clip, clipOf, project, refusal, run } from './agentFilm';

const at = (label: string, lat: number, lon: number, id = ''): MapStop => ({ id, label, lat, lon });
const spec: MapSpec = { stops: [at('Luarca', 43.54, -6.53, 's1'), at('Oviedo', 43.36, -5.84, 's2'), at('Gijón', 43.53, -5.66, 's3')], style: 'classic', transport: 'car', auto: true, vehicles: ['train', null] };
const places = [at('Luarca', 43.54, -6.53), at('Llanes', 43.42, -4.75), at('Ribadeo', 43.53, -7.04)];
const base = (): Project => project([clip('m', { kind: 'map', map: spec, duration: 6 }), clip('a', { place: { name: 'Luarca', lat: 43.55, lon: -6.5 } }), clip('b')], { map: { mode: 'auto', style: 'classic', transport: 'car', onlineTiles: false } });

describe('map.set', () => {
  it('is what the panel does, one control after another', () => {
    const p = base();
    const made = run('map.set', p, { stops: [{ stop: 3 }, { place: 2, label: 'La costa' }, { stop: 1 }], legs: [{ leg: 2, vehicle: 'boat' }], vehicle: 'van', color: '#112233', title: ' Norte ', style: 'vintage', seconds: 9, places });
    let app = changeMap(p, 'm', withStops(spec, [spec.stops[2]!, { ...places[1]!, label: 'La costa' }, spec.stops[0]!]));
    app = changeMap(app, 'm', { transport: 'van' });
    app = changeMap(app, 'm', withLeg(clipOf(app, 'm').map!, 1, 'boat'));
    app = changeMap(changeMap(changeMap(app, 'm', { color: '#112233' }), 'm', { title: 'Norte' }), 'm', { style: 'vintage' });
    expect(made.project).toEqual(holdLength(app, 'm', 9));
    expect(made.step).toEqual({ kind: 'update', options: { durations: { m: 9 } } });
    expect(clipOf(made.project, 'm').map!.auto).toBe(false);
  });

  it('changes nothing when it is so already, and gives the length back', () => {
    const p = base();
    expect(run('map.set', p, { scene: 'm', vehicle: 'car', style: 'classic', color: 'none', title: '', stops: [{ stop: 1 }, { stop: 2 }, { stop: 3 }], legs: [{ leg: 1, vehicle: 'train' }, { leg: 2, vehicle: 'as-the-map' }] }).project).toBe(p);
    expect(run('map.set', p, { automaticSeconds: true }).step).toEqual({ kind: 'update', options: { durations: { m: null } } });
  });

  it('says what is wrong', () => {
    const p = base();
    const code = (args: Record<string, unknown>, film = p): string => refusal(() => run('map.set', film, { places, ...args }));
    expect(code({ stops: [{ stop: 1 }, { stop: 4 }] })).toBe('no-item');
    expect(code({ stops: [{ stop: 1 }, { place: 9 }] })).toBe('no-item');
    expect(code({ stops: [{ stop: 1 }, { stop: 1 }] })).toBe('repeated-place');
    // the first place of the film is that of the first stop
    expect(code({ stops: [{ stop: 1 }, { place: 1 }] })).toBe('repeated-place');
    expect(code({ stops: [{ stop: 1 }, {}] })).toBe('one-of');
    expect(code({ stops: [{ stop: 1 }, { stop: 2 }], legs: [{ leg: 2, vehicle: 'car' }] })).toBe('no-item');
    expect(code({ vehicle: 'rocket' })).toBe('unknown-choice');
    expect(code({ seconds: 5, automaticSeconds: true })).toBe('one-of');
    expect(code({ scene: 'a', vehicle: 'car' })).toBe('map-only');
    expect(code({ vehicle: 'car' }, project([clip('a')]))).toBe('no-map');
    expect(code({ vehicle: 'car' }, project([...p.films[0]!.tracks.visual, clip('n', { kind: 'map', map: spec })]))).toBe('which-map');
  });
});

it('the settings of the map are those of the film', () => {
  const p = base();
  expect(run('map.auto', p, { on: true }).project).toBe(p);
  expect(run('map.auto', p, { on: false }).project).toEqual(setMapSettings(p, { mode: 'off' }));
  expect(run('map.online', p, {}).project).toEqual(setMapSettings(p, { onlineTiles: true }));
  expect(run('map.offline', p, {}).project).toBe(p);
  // a film that never had them
  const bare = project([clip('a')]);
  expect(run('map.auto', bare, { on: false }).project).toBe(bare);
});

it('the small map goes on photos and videos of a film with a route', () => {
  const p = base();
  expect(refusal(() => run('map.corner', p, { corner: 'top-left' }))).toBe('no-route');
  expect(run('map.corner', p, { corner: 'none' }).project).toBe(p);
  const routed = setMapSettings(p, { track: [[43, -6], [43.1, -6.1]] });
  expect(run('map.corner', routed, { scenes: ['a'], corner: 'top-left' }).project).toEqual(mapClip(routed, 'a', (c) => ({ ...c, miniMap: { corner: 'tl' } })));
  const all = run('map.corner', routed, { corner: 'bottom-right' }).project;
  expect(all.films[0]!.tracks.visual.map((c) => c.miniMap?.corner)).toEqual([undefined, 'br', 'br']);
  expect(refusal(() => run('map.corner', routed, { scenes: ['m'], corner: 'top-left' }))).toBe('photo-or-video-only');
});

it('the small map of a diptych is that of its scene', () => {
  const routed = setMapSettings(project([clip('a', { pair: { source: '/p/r.jpg', sourceWidth: 2000, sourceHeight: 3000, fit: 'contain' } } as never)]), { track: [[43, -6], [43.1, -6.1]] });
  const made = run('map.corner', routed, { scenes: ['a#pair', 'a'], corner: 'top-left' }).project;
  expect(clipOf(made, 'a').miniMap).toEqual({ corner: 'tl' });
  expect(run('map.corner', made, { scenes: ['a#pair'], corner: 'top-left' }).project).toBe(made);
});

it('the view numbers the places and never says where they are', () => {
  const view = READS['map.view']!(base(), { places });
  expect(view).toMatchObject({
    automatic: true,
    maps: [{ scene: 'm', refreshedByItself: true, stops: [{ stop: 1, label: 'Luarca', scenes: ['a'], vehicleFromHere: 'train' }, { stop: 2, scenes: [] }, { stop: 3 }], canAdd: [2, 3] }],
    places: [{ place: 1, scenes: ['a'] }, { place: 2 }, { place: 3 }],
  });
  expect(JSON.stringify(view)).not.toMatch(/43\.|"lat"|"lon"/);
  const o = READS['map.options']!(null, {}) as { vehicles: { id: string }[]; colors: { id: string }[] };
  for (const v of o.vehicles) {
    expect(refusal(() => run('map.set', base(), { vehicle: v.id }))).toBe('accepted');
  }
  expect(o.colors.every((c) => /^#[0-9a-f]{6}$/i.test(c.id))).toBe(true);
});
