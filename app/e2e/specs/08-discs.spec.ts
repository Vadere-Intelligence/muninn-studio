import { expect, test } from '@playwright/test';
import { statSync } from 'node:fs';
import path from 'node:path';
import { journey, newestFile } from '../lib/app';
import { run } from '../lib/media-tools';

/** Discs: Blu-ray Full HD with the menu step and the burn dialog (always a dry run), UHD, DVD and AVCHD; every ISO is inspected with libbluray / isoinfo. */
const j = journey({ name: '08-discs' }, (m) => m.openBaseProject().then(() => undefined));

const isoDir = (m: ReturnType<typeof j.m>): string => path.join(m.dir, 'discs');

async function openDiscTab(m: ReturnType<typeof j.m>, name: RegExp): Promise<void> {
  await m.page.getByRole('button', { name: 'Exportar' }).click();
  await m.page.waitForTimeout(600);
  await m.page.getByRole('radiogroup', { name: 'Formato' }).getByRole('radio', { name }).click();
  await m.page.waitForTimeout(1200);
}

async function makeDisc(m: ReturnType<typeof j.m>, prefix: string, viaMenu: boolean): Promise<string> {
  await m.saveTo(isoDir(m), { prefix: `${prefix}-` });
  if (viaMenu) {
    await m.page.getByRole('button', { name: /Siguiente: el menú/ }).click();
    await m.page.getByRole('application').waitFor({ timeout: 90000 });
    await m.page.waitForTimeout(1200);
    // Outside the first step the format tabs are gone and the steps are shown.
    await expect(m.page.getByRole('radiogroup', { name: 'Formato' })).toHaveCount(0);
    await expect(m.page.getByRole('list', { name: 'Pasos para hacer el disco' }).locator('[aria-current="step"]')).toHaveText(/Menú/);
  }
  await m.page.getByRole('button', { name: 'Crear el disco' }).click();
  // A failed build shows its message at once: do not sit out the whole timeout waiting for the heading that will never come.
  const ready = m.page.getByRole('heading', { name: 'Tu disco está listo' });
  const failed = m.page.getByText(/No ha podido crearse/);
  await expect(ready.or(failed).first()).toBeVisible({ timeout: 1800000 });
  expect(await failed.count(), `the disc reported a failure: ${(await failed.allTextContents()).join(' ')}`).toBe(0);
  await expect(ready).toBeVisible();
  await expect(m.page.getByRole('list', { name: 'Pasos para hacer el disco' }).locator('[aria-current="step"]')).toHaveText(/Crear/);
  await expect(m.page.getByRole('button', { name: 'Grabar en disco' })).toBeVisible();
  return newestFile(isoDir(m), `${prefix}-`, '.iso');
}

test.describe('discs', () => {
  test('Blu-ray tab: formats, title, estimate, existing-ISO shortcut @smoke', async ({}, info) => {
    const m = j.m();
    await openDiscTab(m, /Blu-ray/);
    await m.shot('bluray-config', info);
    await expect(m.page.getByRole('radiogroup', { name: 'Tipo de disco' }).getByRole('radio', { name: 'Blu-ray Full HD' })).toBeVisible();
    await expect(m.page.getByRole('radiogroup', { name: 'Tipo de disco' }).getByRole('radio', { name: '4K Ultra HD' })).toBeVisible();
    await expect(m.page.getByText(/Ocupará unos/)).toBeVisible({ timeout: 60000 });
    await expect(m.page.getByRole('button', { name: /Siguiente: el menú/ })).toBeEnabled();
    await m.page.keyboard.press('Escape');
  });

  test('menu editor: templates, keyboard remote, customise @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await openDiscTab(m, /Blu-ray/);
    await page.getByRole('button', { name: /Siguiente: el menú/ }).click();
    await page.getByRole('application').waitFor({ timeout: 90000 });
    await page.waitForTimeout(1200);
    await m.shot('menu-cine', info);
    for (const name of ['Viaje', 'Familia', 'Minimal']) {
      const t = page.getByRole('radio', { name: new RegExp(`^${name}:`) });
      if ((await t.count()) > 0) {
        await t.click();
        await page.waitForTimeout(2500);
        await m.shot(`menu-${name}`, info);
      }
    }
    await page.getByRole('radio', { name: /^Cine:/ }).click();
    await page.waitForTimeout(1500);
    const sim = page.getByRole('application');
    await sim.focus();
    const focusLabel = () => page.locator('button[aria-current="true"]').first().getAttribute('aria-label');
    const f0 = await focusLabel();
    await page.keyboard.press('ArrowDown');
    const f1 = await focusLabel();
    expect(f1, 'ArrowDown moves the highlight').not.toBe(f0);
    await page.keyboard.press('ArrowUp');
    expect(await focusLabel()).toBe(f0);
    await page.getByRole('button', { name: /Personalizar/ }).click();
    await page.getByLabel('Título del menú').fill('Nuestro viaje');
    await page.getByLabel('Línea de debajo').fill('Verano de 2026');
    await page.waitForTimeout(1800);
    await m.shot('menu-customised', info);
    await page.getByRole('button', { name: 'Atrás' }).click();
    await page.getByRole('button', { name: 'Cancelar' }).click();
  });

  test('Blu-ray Full HD ISO: valid structure, a main title and the menu @smoke', async ({}, info) => {
    const m = j.m();
    await openDiscTab(m, /Blu-ray/);
    const t0 = Date.now();
    const iso = await makeDisc(m, 'bd', true);
    info.annotations.push({ type: 'seconds', description: String(Math.round((Date.now() - t0) / 1000)) });
    await m.shot('bluray-ready', info);
    expect(statSync(iso).size, 'a real ISO').toBeGreaterThan(5_000_000);
    const bi = run('bd_info', [iso]);
    expect(bi.stdout + bi.stderr).toMatch(/BluRay detected\s*:\s*yes/);
    expect(bi.stdout + bi.stderr).toMatch(/Top menu supported\s*:\s*yes/);
    const titles = run('bd_list_titles', [iso]);
    expect(titles.stdout, 'main title listed').toMatch(/Main title: \d+/);
    const mainDuration = /index:\s+1 duration: (\d+):(\d+):(\d+)/.exec(titles.stdout);
    expect(mainDuration, 'title 1 has a duration').toBeTruthy();
    const secs = Number(mainDuration![1]) * 3600 + Number(mainDuration![2]) * 60 + Number(mainDuration![3]);
    expect(Math.abs(secs - (await m.duration())), 'the title is as long as the film').toBeLessThan(4);
    // the burn dialog, from the "disc is ready" screen: always a dry run
    await m.page.getByRole('button', { name: 'Grabar en disco' }).click();
    await m.page.getByText('Grabar en disco').first().waitFor();
    await m.page.waitForTimeout(1200);
    await m.shot('burn-dialog', info);
    await m.page.getByRole('button', { name: 'Grabar el disco' }).click();
    await expect(m.page.getByText(/Grabación de prueba terminada/)).toBeVisible({ timeout: 90000 });
    await m.shot('burn-dryrun-done', info);
    await m.page.keyboard.press('Escape');
  });

  test('burn an existing ISO file (dry run)', async ({}, info) => {
    const m = j.m();
    const iso = newestFile(isoDir(m), 'bd-', '.iso');
    await m.setDialogs({ iso });
    await openDiscTab(m, /Blu-ray/);
    await m.page.getByRole('button', { name: 'Grabar un disco que ya creaste antes' }).click();
    await m.page.getByText('Grabar en disco').first().waitFor();
    await m.page.waitForTimeout(1200);
    await m.shot('burn-existing-iso', info);
    await m.page.getByRole('button', { name: 'Grabar el disco' }).click();
    await expect(m.page.getByText(/Grabación de prueba terminada/)).toBeVisible({ timeout: 90000 });
    await m.page.keyboard.press('Escape');
  });

  test('4K Ultra HD ISO', async ({}, info) => {
    const m = j.m();
    await openDiscTab(m, /Blu-ray/);
    await m.page.getByRole('radiogroup', { name: 'Tipo de disco' }).getByRole('radio', { name: '4K Ultra HD' }).click();
    await m.page.waitForTimeout(1500);
    await m.shot('uhd-config', info);
    const iso = await makeDisc(m, 'uhd', true);
    expect(statSync(iso).size).toBeGreaterThan(5_000_000);
    const bi = run('bd_info', [iso]);
    expect(bi.stdout + bi.stderr).toMatch(/BluRay detected\s*:\s*yes/);
    const titles = run('bd_list_titles', [iso]);
    expect(titles.stdout).toMatch(/Main title/);
    await m.shot('uhd-ready', info);
    await m.page.keyboard.press('Escape');
  });

  test('DVD with menu', async ({}, info) => {
    const m = j.m();
    await openDiscTab(m, /^DVD/);
    await m.page.getByRole('radiogroup', { name: 'Tipo de disco' }).getByRole('radio', { name: 'DVD con menú' }).click();
    await m.shot('dvd-config', info);
    const iso = await makeDisc(m, 'dvd', true);
    expect(statSync(iso).size).toBeGreaterThan(2_000_000);
    const ls = run('isoinfo', ['-l', '-i', iso]);
    expect(ls.stdout, 'DVD-Video structure').toMatch(/VIDEO_TS/i);
    expect(ls.stdout).toMatch(/VTS_01_1\.VOB|VIDEO_TS\.IFO/i);
    await m.shot('dvd-ready', info);
    await m.page.keyboard.press('Escape');
  });

  test('AVCHD on a DVD', async ({}, info) => {
    const m = j.m();
    await openDiscTab(m, /^DVD/);
    await m.page.getByRole('radiogroup', { name: 'Tipo de disco' }).getByRole('radio', { name: /DVD en alta definición/ }).click();
    await m.page.waitForTimeout(1200);
    await m.shot('avchd-config', info);
    const iso = await makeDisc(m, 'avchd', false);
    expect(statSync(iso).size).toBeGreaterThan(2_000_000);
    const ls = run('isoinfo', ['-l', '-i', iso]);
    expect(ls.stdout + run('isoinfo', ['-l', '-J', '-i', iso]).stdout, 'AVCHD structure').toMatch(/BDMV|AVCHD/i);
    await m.shot('avchd-ready', info);
    await m.page.keyboard.press('Escape');
  });
});
