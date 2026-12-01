import { describe, expect, it } from 'vitest';
import { createHash } from 'node:crypto';
import { describeFrame, ease, type PlanClip, type RenderPlan, type TextItem } from '../src/plan.js';
import { textState } from '../src/text.js';
import { buildLegs, buildTimeline, cameraAt, distanceKm, markerAt, project, unproject } from '../src/map/mapRoute.js';
import templates from '../src/text-templates.json';
import type { MapSpec } from '../src/plan.js';

const baseItem = (over: Partial<TextItem> = {}): TextItem => ({
  id: 't', text: 'Hola', anchor: 'time', clipId: null, start: 0, duration: 4, font: 'Plus Jakarta Sans', weight: 700, italic: false, size: 0.07,
  color: '#fff', opacity: 1, uppercase: false, tracking: 0, lineHeight: 1.15, align: 'center', outline: 0, outlineColor: '#000', shadow: 0.5,
  boxColor: null, boxOpacity: 0.5, boxPadding: 0.5, boxRadius: 0.2, barColor: null, scrim: 0, secondary: null, x: 0.5, y: 0.5, maxWidth: 0.9,
  animation: { in: 'fade', inSeconds: 1, out: 'fade', outSeconds: 1, emphasis: 'none', easing: 'ease-out' }, ...over,
});

const hash = (v: unknown): string => createHash('sha256').update(JSON.stringify(v)).digest('hex');

describe('text animation', () => {
  const kinds = ['none', 'fade', 'slide-up', 'slide-down', 'slide-left', 'slide-right', 'typewriter', 'pop', 'blur-in', 'letters', 'words', 'zoom'];

  it('is a pure function of the item and the time: the same frame always gives the same state', () => {
    for (const k of kinds) {
      const item = baseItem({ animation: { in: k, inSeconds: 1.2, out: 'fade', outSeconds: 0.8, emphasis: 'slow-zoom', easing: 'ease-out-cubic' } });
      const frames = Array.from({ length: 100 }, (_, f) => textState(item, f / 25, 4));
      const again = Array.from({ length: 100 }, (_, f) => textState(item, f / 25, 4));
      expect(hash(frames)).toBe(hash(again));
    }
  });

  it('starts hidden or small and ends fully shown for every entrance', () => {
    for (const k of kinds.filter((x) => x !== 'none')) {
      const item = baseItem({ animation: { in: k, inSeconds: 1, out: 'none', outSeconds: 0.5, emphasis: 'none', easing: 'ease-out' } });
      const first = textState(item, 0, 4);
      const settled = textState(item, 2, 4);
      expect(settled.alpha).toBeCloseTo(1, 5);
      expect(settled.scale).toBeCloseTo(1, 5);
      expect(settled.dx).toBeCloseTo(0, 5);
      expect(settled.dy).toBeCloseTo(0, 5);
      expect(settled.still).toBe(true);
      const hidden = first.alpha < 0.05 || first.scale < 0.9 || first.chars === 0 || first.unit !== null || first.blur > 0;
      expect(hidden).toBe(true);
    }
  });

  it('fades out at the end', () => {
    const item = baseItem();
    expect(textState(item, 3.99, 4).alpha).toBeLessThan(0.05);
    expect(textState(item, 2, 4).alpha).toBe(1);
  });

  it('types the text over the entrance and then shows it all', () => {
    const item = baseItem({ animation: { in: 'typewriter', inSeconds: 2, out: 'none', outSeconds: 0.5, emphasis: 'none', easing: 'linear' } });
    expect(textState(item, 1, 4).chars).toBeCloseTo(0.5, 5);
    expect(textState(item, 2.5, 4).chars).toBe(-1);
  });

  it('rolls credits from the bottom to the top over their duration', () => {
    const item = baseItem({ animation: { in: 'roll', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none', easing: 'linear' } });
    expect(textState(item, 0, 10).roll).toBe(0);
    expect(textState(item, 5, 10).roll).toBe(0.5);
    expect(textState(item, 10, 10).roll).toBe(1);
  });

  it('the scrim follows the envelope of the text', () => {
    const item = baseItem({ scrim: 0.6 });
    expect(textState(item, 0, 6).scrim).toBe(0);
    expect(textState(item, 3, 6).scrim).toBeCloseTo(0.6, 5);
  });
});

describe('easing', () => {
  it('has the new curves with their end points', () => {
    for (const e of ['ease-out-cubic', 'ease-out-back'] as const) {
      expect(ease(e, 0)).toBeCloseTo(0, 6);
      expect(ease(e, 1)).toBeCloseTo(1, 6);
    }
    expect(ease('ease-out-back', 0.7)).toBeGreaterThan(1);
  });
});

describe('text in the frame state', () => {
  const clip: PlanClip = { id: 'a', kind: 'photo', asset: '/a.png', assetWidth: 10, assetHeight: 10, startFrame: 0, frames: 100, fit: 'cover' };
  const plan: RenderPlan = {
    version: 1, filmId: 'f', width: 1920, height: 1080, fps: { num: 25, den: 1 }, totalFrames: 100, duration: 4, fadeInFrames: 0, fadeOutFrames: 0,
    clips: [clip], transitions: [], titles: [],
    texts: [{ id: 'one', startFrame: 10, frames: 20, item: baseItem() }, { id: 'two', startFrame: 20, frames: 50, item: baseItem({ id: 'two' }) }],
  };
  it('lists the texts visible at a frame with their time inside the item', () => {
    expect(describeFrame(plan, 5).texts).toHaveLength(0);
    const at25 = describeFrame(plan, 25).texts;
    expect(at25.map((t) => t.text.id)).toEqual(['one', 'two']);
    expect(at25[0]?.t).toBeCloseTo(0.6, 6);
    expect(at25[0]?.duration).toBeCloseTo(0.8, 6);
    expect(describeFrame(plan, 60).texts.map((t) => t.text.id)).toEqual(['two']);
  });
  it('still works for plans without texts', () => {
    const old = { ...plan, texts: undefined };
    expect(describeFrame(old, 25).texts).toEqual([]);
  });
});

describe('text templates', () => {
  const list = (templates as unknown as { templates: { id: string; name: string; group: string; item: Record<string, unknown> }[] }).templates;
  it('are about twenty, grouped in Spanish, with unique ids', () => {
    expect(list.length).toBeGreaterThanOrEqual(20);
    expect(new Set(list.map((t) => t.id)).size).toBe(list.length);
    for (const g of ['Viaje', 'Familia', 'Celebración', 'Minimal', 'Cine']) {
      expect(list.some((t) => t.group === g)).toBe(true);
    }
  });
});

describe('map projection and route', () => {
  const spec = (stops: [string, number, number][]): MapSpec => ({
    stops: stops.map(([label, lat, lon], i) => ({ id: `s${i + 1}`, label, lat, lon })), style: 'classic', transport: 'car',
  });
  const trip = spec([['Gijón', 43.5322, -5.6611], ['León', 42.5987, -5.5671], ['Madrid', 40.4168, -3.7038], ['Barcelona', 41.3874, 2.1686]]);

  it('projects with Web Mercator and back', () => {
    expect(project(0, 0)).toEqual({ x: 0.5, y: 0.5 });
    expect(project(0, -180).x).toBe(0);
    const p = project(43.5322, -5.6611);
    const q = unproject(p.x, p.y);
    expect(q.lat).toBeCloseTo(43.5322, 6);
    expect(q.lon).toBeCloseTo(-5.6611, 6);
    expect(project(60, 0).y).toBeLessThan(project(30, 0).y);
  });

  it('measures distances', () => {
    expect(distanceKm(43.5322, -5.6611, 40.4168, -3.7038)).toBeGreaterThan(370);
    expect(distanceKm(43.5322, -5.6611, 40.4168, -3.7038)).toBeLessThan(395);
  });

  it('visits the stops in the given order: the marker is at each stop when it arrives', () => {
    const legs = buildLegs(trip.stops, 'car');
    const tl = buildTimeline(legs);
    expect(legs).toHaveLength(3);
    for (let i = 0; i < legs.length; i++) {
      expect(tl.legStart[i] as number).toBeLessThan(tl.legEnd[i] as number);
      if (i > 0) {
        expect(tl.legStart[i] as number).toBeGreaterThanOrEqual(tl.legEnd[i - 1] as number);
      }
      const arrive = markerAt(legs, tl, trip.stops, (tl.legEnd[i] as number) + 1e-9).pos;
      const stop = project(trip.stops[i + 1]!.lat, trip.stops[i + 1]!.lon);
      expect(arrive.x).toBeCloseTo(stop.x, 4);
      expect(arrive.y).toBeCloseTo(stop.y, 4);
    }
    const start = markerAt(legs, tl, trip.stops, 0).pos;
    expect(start.x).toBeCloseTo(project(43.5322, -5.6611).x, 6);
    expect(tl.arrival).toHaveLength(4);
  });

  it('longer legs take longer, but not in proportion', () => {
    const legs = buildLegs(trip.stops, 'car');
    const tl = buildTimeline(legs);
    const lengths = legs.map((_, i) => (tl.legEnd[i] as number) - (tl.legStart[i] as number));
    const longest = legs.indexOf(legs.reduce((a, b) => (b.km > a.km ? b : a)));
    const shortest = legs.indexOf(legs.reduce((a, b) => (b.km < a.km ? b : a)));
    expect(lengths[longest]).toBeGreaterThan(lengths[shortest] as number);
    expect((lengths[longest] as number) / (lengths[shortest] as number)).toBeLessThan((legs[longest]?.km as number) / (legs[shortest]?.km as number));
  });

  it('the camera is deterministic and ends showing the whole route', () => {
    const legs = buildLegs(trip.stops, 'car');
    const tl = buildTimeline(legs);
    const opts = { width: 1920, height: 1080 };
    expect(hash(cameraAt(trip, legs, tl, 0.4, opts))).toBe(hash(cameraAt(trip, legs, tl, 0.4, opts)));
    const end = cameraAt(trip, legs, tl, 1, opts);
    for (const s of trip.stops) {
      const w = project(s.lat, s.lon);
      const x = (w.x - end.cx) * end.scale + 960;
      const y = (w.y - end.cy) * end.scale + 540;
      expect(x).toBeGreaterThan(0);
      expect(x).toBeLessThan(1920);
      expect(y).toBeGreaterThan(0);
      expect(y).toBeLessThan(1080);
    }
    const start = cameraAt(trip, legs, tl, 0, opts);
    expect(start.scale).toBeGreaterThan(end.scale);
  });

  it('a single stop stays put and never zooms to street level', () => {
    const one = spec([['Gijón', 43.5322, -5.6611]]);
    const legs = buildLegs(one.stops, 'car');
    const tl = buildTimeline(legs);
    const cam = cameraAt(one, legs, tl, 0.5, { width: 1920, height: 1080 });
    expect(Number.isFinite(cam.scale)).toBe(true);
    const km = 1920 / cam.scale * 40075 * Math.cos((43.5 * Math.PI) / 180);
    expect(km).toBeGreaterThan(60);
  });

  it('works in a vertical frame', () => {
    const legs = buildLegs(trip.stops, 'plane');
    const tl = buildTimeline(legs);
    const cam = cameraAt(trip, legs, tl, 1, { width: 1080, height: 1920 });
    const a = project(43.5322, -5.6611);
    expect(((a.y - cam.cy) * cam.scale) + 960).toBeGreaterThan(0);
  });
});

describe('online map tiles (opt-in)', async () => {
  const { planTiles, MAX_TILES } = await import('../src/map/tiles.js');
  const { fetchTileBytes, validTile, TILE_USER_AGENT } = await import('../src/map/tileFetch.js');
  const { mkdtempSync, mkdirSync, writeFileSync } = await import('node:fs');
  const { tmpdir } = await import('node:os');
  const path = await import('node:path');
  const spec = (stops: [number, number][]): MapSpec => ({ stops: stops.map(([lat, lon], i) => ({ id: `s${i}`, label: 'x', lat, lon })), style: 'classic', transport: 'car' });

  it('asks for a few dozen tiles at most, whatever the size of the route', () => {
    for (const s of [spec([[43.5, -5.6], [43.4, -5.8]]), spec([[43.5, -5.6], [41.4, 2.2]]), spec([[43.5, -5.6], [-33.9, 151.2]])]) {
      const plan = planTiles(s);
      expect(plan).not.toBeNull();
      const count = ((plan?.x1 ?? 0) - (plan?.x0 ?? 0) + 1) * ((plan?.y1 ?? 0) - (plan?.y0 ?? 0) + 1);
      expect(count).toBeLessThanOrEqual(MAX_TILES);
    }
    expect(planTiles(spec([]))).toBeNull();
  });

  it('covers every stop of the route', () => {
    const s = spec([[43.5322, -5.6611], [40.4168, -3.7038]]);
    const plan = planTiles(s);
    for (const [width, height] of [[1920, 1080], [1080, 1920]] as const) {
      const p2 = planTiles(s, width, height);
      expect(p2).not.toBeNull();
      expect(((p2?.x1 ?? 0) - (p2?.x0 ?? 0) + 1) * ((p2?.y1 ?? 0) - (p2?.y0 ?? 0) + 1)).toBeLessThanOrEqual(MAX_TILES);
    }
    for (const st of s.stops) {
      const w = project(st.lat, st.lon);
      const n = 2 ** (plan?.z ?? 0);
      expect(Math.floor(w.x * n)).toBeGreaterThanOrEqual(plan?.x0 ?? 0);
      expect(Math.floor(w.x * n)).toBeLessThanOrEqual(plan?.x1 ?? 0);
      expect(Math.floor(w.y * n)).toBeGreaterThanOrEqual(plan?.y0 ?? 0);
      expect(Math.floor(w.y * n)).toBeLessThanOrEqual(plan?.y1 ?? 0);
    }
  });

  it('never requests an out-of-range tile and identifies itself generically', async () => {
    expect(validTile(5, 3, 3)).toBe(true);
    expect(validTile(5, 32, 0)).toBe(false);
    expect(validTile(20, 0, 0)).toBe(false);
    expect(await fetchTileBytes(5, 99, 0)).toBeNull();
    expect(TILE_USER_AGENT).toBe('Muninn');
  });

  it('serves a recent tile from the disk cache without touching the network', async () => {
    const dir = mkdtempSync(path.join(tmpdir(), 'muninn-tiles-'));
    mkdirSync(path.join(dir, '5', '3'), { recursive: true });
    writeFileSync(path.join(dir, '5', '3', '4.png'), Buffer.from([1, 2, 3]));
    const bytes = await fetchTileBytes(5, 3, 4, dir);
    expect(bytes ? [...bytes] : null).toEqual([1, 2, 3]);
  });
});
