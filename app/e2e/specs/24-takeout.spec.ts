import { expect, test } from '@playwright/test';
import { spawnSync } from 'node:child_process';
import { copyFileSync, mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { journey, type Muninn } from '../lib/app';

/**
 * Google Takeout: photos whose EXIF the download stripped, with the date and the place in JSON sidecars next to them (every naming quirk: the
 * old and the new name, a cut name, the «(1)» duplicate counter, an edited «-editado» copy sharing the JSON of its original). The library says
 * what it recovered, and the film follows the dates of the sidecars, not the order of the names or the time of the files.
 */
const folderName = (m: Muninn): string => path.join(m.dir, 'takeout', 'Google Fotos', 'Viaje');

const BASE = 1_500_000_000; // 2017-07-14 UTC
const day = (n: number): number => BASE + n * 86400;
const sidecar = (taken: number, lat = 0, lon = 0, extra = ''): string =>
  JSON.stringify({ title: 'x', photoTakenTime: { timestamp: String(taken), formatted: 'x' }, geoData: { latitude: lat, longitude: lon, altitude: 0 }, ...(extra ? JSON.parse(extra) : {}) });

/** Photos in the alphabetical order of their names; the dates of the sidecars are in another order on purpose. */
const photos: { name: string; trip: string; json?: string; body?: string; place?: boolean; taken?: number }[] = [
  { name: 'IMG_0001.jpg', trip: 'trip_00.jpg', json: 'IMG_0001.jpg.supplemental-metadata.json', taken: day(4), body: sidecar(day(4), 43.5453, -5.6619, '{"favorited":true,"description":"Gijón"}'), place: true },
  { name: 'IMG_0002.jpg', trip: 'trip_03.jpg', json: 'IMG_0002.jpg.json', taken: day(1), body: sidecar(day(1), 40.4168, -3.7038), place: true },
  { name: 'IMG_0003.jpg', trip: 'trip_06.jpg', json: 'IMG_0003.jpg.supplemental-me.json', taken: day(5), body: sidecar(day(5)) },
  { name: 'IMG_0004(1).jpg', trip: 'trip_09.jpg', json: 'IMG_0004.jpg.supplemental-metadata(1).json', taken: day(2), body: sidecar(day(2), 39.4699, -0.3763), place: true },
  { name: 'IMG_0005-editado.jpg', trip: 'trip_12.jpg', json: 'IMG_0005.jpg.supplemental-metadata.json', taken: day(3), body: sidecar(day(3)) },
  // no sidecar: the time of the file (now) puts it last
  { name: 'IMG_0006.jpg', trip: 'trip_15.jpg' },
];

const j = journey({ name: '24-takeout' }, async (m) => {
  const dir = folderName(m);
  mkdirSync(dir, { recursive: true });
  for (const p of photos) {
    // a copy without EXIF, like the file Takeout hands out
    const target = path.join(dir, p.name);
    const r = spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', path.join(m.media.trip, p.trip), '-map_metadata', '-1', '-frames:v', '1', target], { encoding: 'utf8' });
    if (r.status !== 0) {
      copyFileSync(path.join(m.media.trip, p.trip), target);
    }
    if (p.json && p.body) {
      writeFileSync(path.join(dir, p.json), p.body);
    }
  }
  writeFileSync(path.join(dir, 'metadatos.json'), JSON.stringify({ title: 'Viaje', access: 'protected' }));
});

let nextId = 970000;
const call = <T>(m: Muninn, method: string, params: unknown): Promise<T> => {
  const id = nextId++;
  return m.page.evaluate(([me, p, i]) => (window as any).muninn.call(me, p, i), [method, params, id] as [string, unknown, number]);
};

test.describe('google takeout', () => {
  test('the library recovers dates and places from the sidecars @smoke', async ({}, info) => {
    const m = j.m();
    await m.passCheck();
    await m.setDialogs({ folder: path.join(m.dir, 'takeout') });
    await m.page.getByRole('button', { name: /Biblioteca/ }).click();
    await m.page.getByRole('button', { name: /Añadir una carpeta/ }).first().click();
    await expect(m.page.getByTestId('library-count')).toContainText('6 resultados', { timeout: 60000 });
    await expect(m.page.getByRole('status').filter({ hasText: /Mirando|Leyendo|Aprendiendo|Agrupando/ })).toHaveCount(0, { timeout: 240000 });
    await expect(m.page.getByTestId('takeout-summary')).toContainText('Datos de Google Fotos: 5 fechas recuperadas y 3 lugares recuperados', { timeout: 30000 });
    await m.shot('takeout-library', info);

    const query = await call<{ items: { id: number; path: string; takenAt: number; rating: number }[] }>(m, 'library.query', { filter: { sort: 'date-asc' } });
    // oldest first: the sidecar dates, then the photo without a sidecar (file time)
    expect(query.items.map((i) => path.basename(i.path))).toEqual(['IMG_0002.jpg', 'IMG_0004(1).jpg', 'IMG_0005-editado.jpg', 'IMG_0001.jpg', 'IMG_0003.jpg', 'IMG_0006.jpg']);
    const first = await call<{ item: { lat: number | null; lon: number | null; takenSource: string } }>(m, 'library.item', { id: query.items[0]!.id });
    expect(first.item.takenSource).toBe('takeout');
    expect(first.item.lat).toBeCloseTo(40.4168, 3);
    expect(first.item.lon).toBeCloseTo(-3.7038, 3);
    // 0,0 is «no place», and the favourite of Google Photos is a five-star photo
    const unknown = query.items.find((i) => i.path.endsWith('IMG_0003.jpg'))!;
    const none = await call<{ item: { lat: number | null } }>(m, 'library.item', { id: unknown.id });
    expect(none.item.lat ?? null).toBeNull();
    expect(query.items.find((i) => i.path.endsWith('IMG_0001.jpg'))!.rating).toBe(5);
  });

  test('the film follows the dates of the sidecars and knows the places @smoke', async ({}, info) => {
    const m = j.m();
    await m.page.getByRole('button', { name: /Inicio|Volver/ }).first().click();
    await m.createProject(path.join(m.dir, 'takeout'), [m.media.songs[0]]);
    const sources = m.visualTrack().filter((c: any) => c.kind === 'photo').map((c: any) => path.basename(String(c.source ?? c.path)));
    const expected = ['IMG_0002.jpg', 'IMG_0004(1).jpg', 'IMG_0005-editado.jpg', 'IMG_0001.jpg', 'IMG_0003.jpg', 'IMG_0006.jpg'];
    expect(sources.length).toBeGreaterThanOrEqual(3);
    // the photos the film kept keep the chronological order of the sidecars
    expect(sources).toEqual(expected.filter((n) => sources.includes(n)));
    await m.shot('takeout-film', info);
  });
});
