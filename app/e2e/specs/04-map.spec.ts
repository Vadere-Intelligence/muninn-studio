import { expect, test } from '@playwright/test';
import path from 'node:path';
import { journey } from '../lib/app';
import { frameAt, frameDiff } from '../lib/media-tools';

/** Travel map on a trip with GPS: the offer, the map scene, styles, vehicle, stops; the export proves the route is drawn. */
const j = journey({ name: '04-map' }, async (m) => {
  await m.createProject(m.media.trip, [m.media.songs[0]]);
});

/** The towns of the trip that the photos of the film were taken in, in order: which photos are in it is Muninn's choice. See app/scripts/make-trip-media.sh. */
const TOWNS: [string, number[]][] = [['Gijón', [0, 1, 2]], ['Oviedo', [3, 4]], ['León', [5, 6]], ['Madrid', [7, 8, 9]], ['Valencia', [10, 11]], ['Barcelona', [12, 13, 14, 15]]];
const townsOf = (m: ReturnType<typeof j.m>): string[] => {
  const photos = new Set(m.visualTrack().flatMap((c: any) => [c.source, c.pair?.source]).map((f) => Number(/trip_(\d+)\.jpg$/.exec(String(f ?? ''))?.[1] ?? -1)));
  return TOWNS.filter(([, taken]) => taken.some((i) => photos.has(i))).map(([town]) => town);
};

const mapClip = async (m: ReturnType<typeof j.m>) => {
  const plan = await m.plan();
  const c = plan.clips.find((x) => x.kind === 'map');
  expect(c, 'the map scene is in the render plan').toBeTruthy();
  return { plan, clip: c! };
};

test.describe('travel map', () => {
  // where the scenes were taken comes from the analysis of the photos: without its models there is no trip to draw
  test.beforeEach(async () => {
    test.skip(!(await j.m().hasPhotoModels()), 'the photo models are not installed here: the scenes have no place');
  });

  test('the app offers a map for a trip with GPS @smoke', async ({}, info) => {
    const m = j.m();
    // Under the preview for 25 s, then only behind the header's «Sugerencias»: after the slow set-up of this journey it may be there already.
    await expect(m.page.getByText(/mapa del viaje/).or(m.page.getByRole('button', { name: /^Sugerencias/ })).first()).toBeVisible({ timeout: 60000 });
    await m.shot('map-offer', info);
  });

  test('add the map: it becomes a scene @smoke', async ({}, info) => {
    const m = j.m();
    // The offer stays 25 s in the row under the preview and then lives only in the header's «Sugerencias»: after the slow analysis of this run it may be there already.
    const offer = m.page.getByRole('button', { name: 'Añadir el mapa' });
    if (!(await offer.isVisible())) {
      await m.page.getByRole('button', { name: /^Sugerencias/ }).click();
    }

    await offer.click();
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
      await page.getByRole('radio', { name: label, exact: true }).click();
      await m.settle();
      await page.waitForTimeout(600);
      await m.shot(`map-style-${label}`, info);
    }
    const spec = m.visualTrack().find((c: any) => c.kind === 'map').map;
    expect(spec.stops.map((s: any) => s.label)).toEqual(townsOf(m));
    expect(spec.stops.length, 'a trip, not a place').toBeGreaterThanOrEqual(4);
    expect(spec.style).toBe('classic');
  });

  const spec = (m: ReturnType<typeof j.m>): any => m.visualTrack().find((c: any) => c.kind === 'map')?.map;

  test('map editor: a vehicle for each leg, from the whole picker', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.getByRole('button', { name: /^Vehículo del tramo 1/ }).click();
    const group = page.getByRole('radiogroup', { name: 'Vehículo' }).last();
    const radios = group.getByRole('radio');
    const labels = (await radios.evaluateAll((els) => els.map((e) => e.getAttribute('aria-label') ?? ''))).filter(Boolean);
    expect(labels.length, `vehicles in the picker: ${labels.join(', ')}`).toBeGreaterThanOrEqual(6);
    await m.shot('map-vehicle-picker', info);
    for (const [i, label] of labels.entries()) {
      if (i > 0) {
        await page.getByRole('button', { name: /^Vehículo del tramo 1/ }).click();
      }
      await page.getByRole('radiogroup', { name: 'Vehículo' }).last().getByRole('radio', { name: label, exact: true }).click();
      await m.settle();
      await expect.poll(() => spec(m).vehicles?.[0], { message: `vehicle ${label}`, timeout: 15000 }).toBeTruthy();
    }
    info.annotations.push({ type: 'vehicles', description: labels.join(', ') });
    // leg 2 goes back to "as the rest"
    await page.getByRole('button', { name: /^Vehículo del tramo 2/ }).click();
    await page.getByRole('radiogroup', { name: 'Vehículo' }).last().getByRole('radio', { name: 'Avión', exact: true }).click();
    await m.settle();
    await expect.poll(() => spec(m).vehicles?.[1]).toBe('plane');
    await m.shot('map-vehicles-legs', info);
  });

  test('map editor: vehicle colour', async ({}, info) => {
    const m = j.m();
    const group = m.page.getByRole('radiogroup', { name: 'Color del vehículo' });
    test.skip((await group.count()) === 0, 'no vehicle colour picker');
    const before = JSON.stringify(spec(m).color ?? null);
    await group.getByRole('radio').nth(1).click();
    await m.settle();
    await expect.poll(() => JSON.stringify(spec(m).color ?? null)).not.toEqual(before);
    await m.shot('map-vehicle-colour', info);
  });

  test('GPX track: the map follows the real route @smoke', async ({}, info) => {
    const m = j.m();
    const load = m.page.getByRole('button', { name: /Cargar un recorrido/ });
    await expect(load).toBeVisible();
    await m.setDialogs({ gpx: m.media.gpx });
    await load.click();
    await expect(m.page.getByText(/Recorrido cargado: /).first()).toBeVisible({ timeout: 30000 });
    await m.settle();
    expect(JSON.stringify(m.project().films[0].map ?? {})).toMatch(/track/);
    await m.shot('map-gpx', info);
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
