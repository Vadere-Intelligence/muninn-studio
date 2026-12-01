import { describe, expect, it } from 'vitest';
import { buildLegs, buildTimeline, headingOnLeg, legSamples, legVehicle, markerAt, pointOnLeg, project } from '../src/map/mapRoute.js';
import { miniMapCamera, miniMapPosition, miniMapRect, nearestTrackIndex } from '../src/map/miniMap.js';
import { VEHICLES, VEHICLE_COLORS, isHexColor, mixHex, shade, vehicleColors, vehicleFor, vehicleOrientation, vehicleSvg } from '../src/map/vehicles.js';
import type { MapStop } from '../src/plan.js';

const stop = (id: string, lat: number, lon: number): MapStop => ({ id, label: id, lat, lon });

describe('vehicle orientation', () => {
  it('top views rotate with the heading and never flip', () => {
    for (const h of [0, 1, Math.PI / 2, Math.PI, -2.5]) {
      expect(vehicleOrientation('top', h)).toEqual({ rotate: h, flip: false });
    }
  });

  it('side views never rotate and face left when the route goes left', () => {
    expect(vehicleOrientation('side', 0)).toEqual({ rotate: 0, flip: false });
    expect(vehicleOrientation('side', 0.4)).toEqual({ rotate: 0, flip: false });
    expect(vehicleOrientation('side', Math.PI)).toEqual({ rotate: 0, flip: true });
    expect(vehicleOrientation('side', -3)).toEqual({ rotate: 0, flip: true });
    // Straight down or up keeps the last facing (no flicker at the pole of the turn).
    expect(vehicleOrientation('side', Math.PI / 2).flip).toBe(false);
    expect(vehicleOrientation('side', -Math.PI / 2).flip).toBe(false);
  });

  it('planes and helicopters are seen from above, the rest from the side', () => {
    expect(vehicleFor('plane').view).toBe('top');
    expect(vehicleFor('helicopter').view).toBe('top');
    for (const id of ['car', 'classic', 'suv', 'van', 'motorhome', 'bus', 'motorbike', 'bike', 'train', 'walk', 'boat', 'cruise']) {
      expect(vehicleFor(id).view).toBe('side');
    }
  });
});

describe('vehicle catalogue', () => {
  it('has the fifteen vehicles of the project model, each with parts and a Spanish name', () => {
    const ids = VEHICLES.map((v) => v.id).sort();
    expect(ids).toEqual(['bike', 'boat', 'bus', 'car', 'classic', 'cruise', 'dot', 'helicopter', 'motorbike', 'motorhome', 'plane', 'suv', 'train', 'van', 'walk'].sort());
    for (const v of VEHICLES) {
      expect(v.label.length).toBeGreaterThan(2);
      expect(v.parts.length).toBeGreaterThan(0);
      expect(v.parts.some((p) => p.role === 'body')).toBe(true);
      for (const p of v.parts) {
        expect(p.d).toMatch(/^M/);
        expect(p.d).not.toMatch(/NaN|undefined/);
      }
    }
  });

  it('an unknown vehicle id is a car', () => {
    expect(vehicleFor('hoverboard').id).toBe('car');
    expect(vehicleFor(null).id).toBe('car');
  });

  it('draws well-formed SVG in the colour asked for', () => {
    const colors = vehicleColors('#2b6fd6', '#111111', '#ffffff');
    for (const v of VEHICLES) {
      const svg = vehicleSvg(v.id, colors);
      expect(svg.startsWith('<svg')).toBe(true);
      expect(svg.endsWith('</svg>')).toBe(true);
      expect(svg).toContain('#2b6fd6');
      expect(svg.match(/<path/g)?.length).toBe(v.parts.length);
    }
  });

  it('colours: a custom colour wins, a bad one falls back, details are derived from it', () => {
    expect(vehicleColors('#e2452d', '#000000', '#ffffff').body).toBe('#e2452d');
    expect(vehicleColors('red', '#000000', '#ffffff').body).toBe('#000000');
    expect(vehicleColors(null, '#123456', '#ffffff').body).toBe('#123456');
    const c = vehicleColors('#e2452d', '#000000', '#ffffff');
    expect(c.dark).not.toBe(c.body);
    expect(isHexColor('#12abEF')).toBe(true);
    expect(isHexColor('#12abE')).toBe(false);
    expect(shade('#808080', -1)).toBe('#000000');
    expect(shade('#808080', 1)).toBe('#ffffff');
    expect(mixHex('#ffffff', '#000000', 0.5)).toBe('#808080');
    expect(VEHICLE_COLORS.length).toBeGreaterThanOrEqual(8);
    expect(VEHICLE_COLORS.every((c2) => isHexColor(c2.hex))).toBe(true);
  });
});

describe('legs with their own vehicle', () => {
  const stops = [stop('a', 43.53, -5.66), stop('b', 41.39, 2.17), stop('c', 41.5, 2.3)];

  it('each leg takes its own vehicle and falls back to the film vehicle', () => {
    const legs = buildLegs(stops, 'car', { vehicles: ['plane', null] });
    expect(legs.map((l) => l.vehicle)).toEqual(['plane', 'car']);
    expect(legVehicle('car', ['bike'], 0)).toBe('bike');
    expect(legVehicle('car', ['bike'], 1)).toBe('car');
    expect(legVehicle('car', ['', null], 0)).toBe('car');
  });

  it('a plane bends the route more than a train, and a leg keeps its own bend', () => {
    const plane = buildLegs(stops.slice(0, 2), 'plane')[0]!;
    const train = buildLegs(stops.slice(0, 2), 'train')[0]!;
    const mid = { x: (plane.from.x + plane.to.x) / 2, y: (plane.from.y + plane.to.y) / 2 };
    const away = (l: typeof plane): number => Math.hypot(l.control.x - mid.x, l.control.y - mid.y);
    expect(away(plane)).toBeGreaterThan(away(train) * 3);
    const mixed = buildLegs(stops, 'train', { vehicles: ['plane'] });
    expect(away(mixed[0]!)).toBeCloseTo(away(plane), 9);
  });

  it('the marker reports the leg it is on, so the vehicle changes at the stop', () => {
    const legs = buildLegs(stops, 'car', { vehicles: ['plane', 'bike'] });
    const tl = buildTimeline(legs);
    const early = markerAt(legs, tl, stops, tl.legStart[0]! + 0.05);
    const late = markerAt(legs, tl, stops, tl.legStart[1]! + 0.05);
    expect(legs[early.leg]!.vehicle).toBe('plane');
    expect(legs[late.leg]!.vehicle).toBe('bike');
  });
});

describe('GPX track legs', () => {
  // A winding track from Gijón towards Oviedo with a bump north.
  const track: [number, number][] = [
    [43.5322, -5.6611],
    [43.5, -5.7],
    [43.52, -5.76],
    [43.45, -5.8],
    [43.4, -5.82],
    [43.3603, -5.8448],
  ];
  const stops = [stop('a', 43.5322, -5.6611), stop('b', 43.3603, -5.8448)];

  it('follows the track between two stops, starting and ending exactly on them', () => {
    const [leg] = buildLegs(stops, 'car', { track });
    expect(leg!.path).toBeDefined();
    expect(leg!.path!.length).toBe(track.length);
    expect(leg!.path![0]).toEqual(project(43.5322, -5.6611));
    expect(leg!.path![leg!.path!.length - 1]).toEqual(project(43.3603, -5.8448));
    const straight = buildLegs(stops, 'car')[0]!;
    expect(leg!.km).toBeGreaterThan(straight.km);
  });

  it('planes and helicopters leave the track, other vehicles keep it', () => {
    expect(buildLegs(stops, 'plane', { track })[0]!.path).toBeUndefined();
    expect(buildLegs(stops, 'helicopter', { track })[0]!.path).toBeUndefined();
    expect(buildLegs(stops, 'bike', { track })[0]!.path).toBeDefined();
    expect(buildLegs(stops, 'car', { track, vehicles: ['plane'] })[0]!.path).toBeUndefined();
  });

  it('ignores a track that does not pass near the stops', () => {
    const far: [number, number][] = [[10, 10], [10.1, 10.1], [10.2, 10.2], [10.3, 10.3]];
    expect(buildLegs(stops, 'car', { track: far })[0]!.path).toBeUndefined();
  });

  it('walks the path by length: the start, the end and a point in between', () => {
    const leg = buildLegs(stops, 'car', { track })[0]!;
    expect(pointOnLeg(leg, 0)).toEqual(leg.path![0]);
    const end = pointOnLeg(leg, 1);
    expect(end.x).toBeCloseTo(leg.path![leg.path!.length - 1]!.x, 9);
    expect(end.y).toBeCloseTo(leg.path![leg.path!.length - 1]!.y, 9);
    // Along-length is monotonic and ends at 1.
    expect(leg.along![0]).toBe(0);
    expect(leg.along![leg.along!.length - 1]).toBeCloseTo(1, 9);
    for (let i = 1; i < leg.along!.length; i++) {
      expect(leg.along![i]).toBeGreaterThanOrEqual(leg.along![i - 1]!);
    }
    const half = pointOnLeg(leg, 0.5);
    expect(Number.isFinite(half.x) && Number.isFinite(half.y)).toBe(true);
  });

  it('heading follows the track and stays finite', () => {
    const leg = buildLegs(stops, 'car', { track })[0]!;
    for (const t of [0, 0.2, 0.5, 0.8, 1]) {
      expect(Number.isFinite(headingOnLeg(leg, t))).toBe(true);
    }
    // The track heads south (screen y grows southwards): the heading points down the screen.
    expect(Math.sin(headingOnLeg(leg, 0.5))).toBeGreaterThan(0);
  });

  it('legSamples draws up to the marker only', () => {
    const leg = buildLegs(stops, 'car', { track })[0]!;
    const whole = legSamples(leg, 1);
    const part = legSamples(leg, 0.3);
    expect(whole.length).toBeGreaterThan(part.length - 1);
    expect(part[part.length - 1]).toEqual(pointOnLeg(leg, 0.3));
    expect(legSamples(buildLegs(stops, 'plane')[0]!, 1).length).toBeGreaterThanOrEqual(40);
  });

  it('a long track is thinned to a few hundred points when drawn', () => {
    const many: [number, number][] = Array.from({ length: 3000 }, (_, i) => [43.5 - i * 0.00004, -5.66 - i * 0.00007]);
    const leg = buildLegs([stop('a', many[0]![0], many[0]![1]), stop('b', many[2999]![0], many[2999]![1])], 'car', { track: many })[0]!;
    expect(legSamples(leg, 1).length).toBeLessThan(420);
  });
});

describe('mini-map', () => {
  it('sits inside the frame in every corner and never covers more than a quarter of the width', () => {
    for (const [w, h] of [[1920, 1080], [1280, 720], [1080, 1920]] as const) {
      for (const corner of ['tl', 'tr', 'bl', 'br'] as const) {
        const r = miniMapRect(w, h, corner);
        expect(r.x).toBeGreaterThan(0);
        expect(r.y).toBeGreaterThan(0);
        expect(r.x + r.w).toBeLessThan(w);
        expect(r.y + r.h).toBeLessThan(h);
        expect(r.w).toBeLessThanOrEqual(w * 0.25);
      }
    }
    const tl = miniMapRect(1920, 1080, 'tl');
    const br = miniMapRect(1920, 1080, 'br');
    expect(tl.x).toBeLessThan(br.x);
    expect(tl.y).toBeLessThan(br.y);
  });

  it('the marker moves from the start to the end position over the clip', () => {
    const mini = { corner: 'br', style: 'classic', transport: 'car', track: [], from: [43, -5], to: [44, -4] } as const;
    expect(miniMapPosition(mini as never, 0)).toEqual([43, -5]);
    expect(miniMapPosition(mini as never, 1)).toEqual([44, -4]);
    expect(miniMapPosition(mini as never, 0.5)).toEqual([43.5, -4.5]);
  });

  it('finds the track vertex nearest to a position', () => {
    const track: [number, number][] = [[43, -5], [43.1, -5.1], [43.2, -5.2], [43.3, -5.3]];
    expect(nearestTrackIndex(track, [43.19, -5.19])).toBe(2);
    expect(nearestTrackIndex(track, [10, 10])).toBe(0);
  });

  it('the camera frames the whole track inside the inset', () => {
    const track: [number, number][] = [[43.0, -5.0], [43.2, -5.4], [43.4, -5.1]];
    const r = miniMapRect(1920, 1080, 'br');
    const cam = miniMapCamera(track, r.w, r.h);
    for (const [lat, lon] of track) {
      const p = project(lat, lon);
      const x = (p.x - cam.cx) * cam.scale + r.w / 2;
      const y = (p.y - cam.cy) * cam.scale + r.h / 2;
      expect(x).toBeGreaterThan(0);
      expect(x).toBeLessThan(r.w);
      expect(y).toBeGreaterThan(0);
      expect(y).toBeLessThan(r.h);
    }
  });
});
