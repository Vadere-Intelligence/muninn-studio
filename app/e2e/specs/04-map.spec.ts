import { expect, test } from '@playwright/test';
import path from 'node:path';
import { journey } from '../lib/app';
import { frameAt, frameDiff } from '../lib/media-tools';

/** Travel map on a trip with GPS: the offer, the map scene, styles, vehicle, stops; the export proves the route is drawn. */
const j = journey({ name: '04-map' }, async (m) => {
  await m.createProject(m.media.trip, [m.media.songs[0]]);
});

const mapClip = async (m: ReturnType<typeof j.m>) => {
  const plan = await m.plan();
  const c = plan.clips.find((x) => x.kind === 'map');
  expect(c, 'the map scene is in the render plan').toBeTruthy();
  return { plan, clip: c! };
};

test.describe('travel map', () => {
  test('the app offers a map for a trip with GPS @smoke', async ({}, info) => {
    const m = j.m();
    await expect(m.page.getByText(/Un mapa del viaje/)).toBeVisible({ timeout: 60000 });
    await m.shot('map-offer', info);
  });

  test('add the map: it becomes a scene @smoke', async ({}, info) => {
    const m = j.m();
    await m.page.getByRole('button', { name: 'Añadir el mapa' }).click();
    await m.settle();
    await m.page.waitForTimeout(1500);
    await expect(m.page.locator('[aria-label*="mapa del viaje"]').first()).toBeVisible();
    await m.shot('map-added', info);
    expect(m.visualTrack().some((c: any) => c.kind === 'map')).toBe(true);
  });

  test('map editor: styles and stops', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.locator('[aria-label*="mapa del viaje"]').first().click();
    await page.waitForTimeout(1500);
    await m.shot('map-editor', info);
    for (const label of ['Oscuro', 'Papel antiguo', 'Clásico']) {
      await page.getByRole('radio', { name: label }).click();
      await m.settle();
      await page.waitForTimeout(600);
      await m.shot(`map-style-${label}`, info);
    }
    const spec = m.visualTrack().find((c: any) => c.kind === 'map').map;
    expect(spec.stops.map((s: any) => s.label)).toEqual(['Gijón', 'Oviedo', 'León', 'Madrid', 'Valencia', 'Barcelona']);
    expect(spec.style).toBe('classic');
  });

  const transport = (m: ReturnType<typeof j.m>): string => m.visualTrack().find((c: any) => c.kind === 'map')?.map?.transport;

  test('map editor: every vehicle in the picker', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    for (const [label, value] of [['Avión', 'plane'], ['Tren', 'train'], ['Barco', 'boat'], ['A pie', 'walk'], ['Punto', 'dot'], ['Coche', 'car']]) {
      await page.getByRole('button', { name: label, exact: true }).click();
      await m.settle();
      await expect.poll(() => transport(m), { message: `vehicle ${label}`, timeout: 15000 }).toBe(value);
      await m.shot(`map-vehicle-${value}`, info);
    }
  });

  test('newer vehicles and GPX import appear when the build has them', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const extra = ['Moto', 'Bici', 'Autobús', 'Furgoneta', 'Camión'];
    const found: string[] = [];
    for (const name of extra) {
      if ((await page.getByRole('button', { name, exact: true }).count()) > 0) {
        found.push(name);
      }
    }
    const gpx = page.getByRole('button', { name: /GPX/i });
    test.skip(found.length === 0 && (await gpx.count()) === 0, 'no new vehicles and no GPX import in this build yet');
    info.annotations.push({ type: 'vehicles', description: found.join(', ') });
    for (const name of found) {
      await page.getByRole('button', { name, exact: true }).click();
      await m.settle();
      await m.shot(`map-vehicle-${name}`, info);
    }
    expect(m.page.getByRole('button', { name: 'Coche', exact: true })).toBeVisible();
  });

  test('the export draws a map whose route grows @smoke', async ({}, info) => {
    const m = j.m();
    const file = await m.exportMp4(/Alta calidad/, 'map');
    const { clip } = await mapClip(m);
    const f = (k: number, n: string) => frameAt(file, clip.at + clip.len * k, { png: path.join(m.dir, 'frames', `map-${n}.png`) });
    const early = f(0.25, '25');
    const late = f(0.9, '90');
    expect(early.meanLuma, 'the map is not black').toBeGreaterThan(15);
    expect(late.meanLuma).toBeGreaterThan(15);
    expect(frameDiff(early, late), 'the route and the vehicle move between the start and the end').toBeGreaterThan(1.5);
  });
});
