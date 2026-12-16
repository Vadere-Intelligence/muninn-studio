import { expect, test } from '@playwright/test';
import { statSync } from 'node:fs';
import path from 'node:path';
import { journey, newestFile } from '../lib/app';
import { run } from '../lib/media-tools';

/** Discs: Blu-ray Full HD with the menu step and the burn dialog (always a dry run), UHD, DVD and AVCHD; every ISO is inspected with libbluray / isoinfo. */
const j = journey({ name: '08-discs' }, (m) => m.openBaseProject().then(() => undefined));

const isoDir = (m: ReturnType<typeof j.m>): string => path.join(m.dir, 'discs');

/** Export › «En la tele» › the disc. */
async function openDiscTab(m: ReturnType<typeof j.m>, name: RegExp): Promise<void> {
  await m.openExport('En la tele', name.test('Blu-ray') ? 'En un Blu-ray' : 'En un DVD');
  await m.page.waitForTimeout(1200);
}

async function makeDisc(m: ReturnType<typeof j.m>, prefix: string, viaMenu: boolean): Promise<string> {
  await m.saveTo(isoDir(m), { prefix: `${prefix}-` });
  if (viaMenu) {
    await m.page.getByRole('button', { name: /Siguiente: el menú/ }).click();
    await m.page.getByRole('application').waitFor({ timeout: 90000 });
    await m.page.waitForTimeout(1200);
    // Outside the first step the steps are shown.
    await expect(m.page.getByRole('list', { name: 'Pasos para hacer el disco' }).locator('[aria-current="step"]')).toHaveText(/Menú/);
  }
  await m.page.getByRole('button', { name: 'Crear el disco' }).click();
  // A failed build shows its message at once: do not sit out the whole timeout waiting for the heading that will never come.
  // Nothing is burned yet: the screen says it is ready to burn, never «Tu disco está listo».
  const ready = m.page.getByRole('heading', { name: 'Todo preparado para grabar' });
  const failed = m.page.getByText(/No se ha podido crear el disco/);
  await expect(ready.or(failed).first()).toBeVisible({ timeout: 1800000 });
  expect(await failed.count(), `the disc reported a failure: ${(await failed.allTextContents()).join(' ')}`).toBe(0);
  await expect(ready).toBeVisible();
  await expect(m.page.getByRole('list', { name: 'Pasos para hacer el disco' }).locator('[aria-current="step"]')).toHaveText(/Grabar/);
  await expect(m.page.getByRole('button', { name: 'Grabar', exact: true })).toBeVisible();
  return newestFile(isoDir(m), `${prefix}-`, '.iso');
}

test.describe('discs', () => {
  test('Blu-ray tab: formats, title, estimate, existing-ISO shortcut @smoke', async ({}, info) => {
    const m = j.m();
    await openDiscTab(m, /Blu-ray/);
    await m.shot('bluray-config', info);
    await expect(m.page.getByRole('radiogroup', { name: 'Calidad del disco' }).getByRole('radio', { name: 'Blu-ray Full HD' })).toBeVisible();
    await expect(m.page.getByRole('radiogroup', { name: 'Calidad del disco' }).getByRole('radio', { name: '4K Ultra HD' })).toBeVisible();
    // The size and the disc it fits on stay in the footer, never below the fold.
    await expect(m.page.getByTestId('disc-footer-size')).toHaveText(/Ocupará unos/, { timeout: 60000 });
    await expect(m.page.getByTestId('disc-footer-size')).toBeInViewport();
    await expect(m.page.getByText(/Primero se prepara una copia del disco/)).toBeVisible();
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
    await page.getByLabel('Subtítulo').fill('Verano de 2026');
    await page.waitForTimeout(1800);
    await m.shot('menu-customised', info);
    // While the form is filled in, the preview and its keys stay in view.
    await expect(sim).toBeInViewport({ ratio: 0.95 });
    await page.getByRole('button', { name: 'Atrás' }).click();
    await m.closeDialogs();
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
    info.annotations.push({ type: 'titles', description: titles.stdout });
    // the menus are titles too, in an order that changes from one computer to another: the film is the one without buttons (IG:0)
    const films = [...titles.stdout.matchAll(/index:\s+\d+ duration: (\d+):(\d+):(\d+) .*\bIG:0\b/g)];
    expect(films, `one title is the film; the disc lists:\n${titles.stdout}`).toHaveLength(1);
    const secs = Number(films[0]![1]) * 3600 + Number(films[0]![2]) * 60 + Number(films[0]![3]);
    const film = await m.duration();
    expect(Math.abs(secs - film), `the title is as long as the film (${film} s); the disc lists:\n${titles.stdout}`).toBeLessThan(2);
    // The covers open on top and the ready screen is still there afterwards.
    await m.page.getByRole('button', { name: 'Hacer la carátula y la etiqueta del disco' }).click();
    await expect(m.page.getByTestId('covers-dialog')).toBeVisible();
    await m.page.getByTestId('covers-dialog').getByRole('button', { name: /Cerrar/ }).first().click();
    await expect(m.page.getByRole('heading', { name: 'Todo preparado para grabar' })).toBeVisible();
    // the burn dialog, from the ready screen: always a dry run
    await m.page.getByRole('button', { name: 'Grabar', exact: true }).click();
    await m.page.getByText('Grabar en disco').first().waitFor();
    await expect(m.page.getByText('Pon un Blu-ray virgen (BD-R) o regrabable (BD-RE) en la grabadora.')).toBeVisible();
    await expect(m.page.getByText(/Ocupa [\d,]+ MB y cabe en el disco/)).toBeVisible({ timeout: 20000 });
    await m.page.waitForTimeout(1200);
    await m.shot('burn-dialog', info);
    await m.page.getByRole('button', { name: 'Grabar el disco' }).click();
    await expect(m.page.getByText(/Grabación de prueba terminada/).first()).toBeVisible({ timeout: 90000 });
    // The end is not a dead end: another copy, and the cover.
    await expect(m.page.getByRole('button', { name: 'Grabar otra copia' })).toBeVisible();
    await expect(m.page.getByRole('button', { name: 'Hacer la carátula' })).toBeVisible();
    await m.shot('burn-dryrun-done', info);
    await m.page.getByRole('button', { name: 'Grabar otra copia' }).click();
    await expect(m.page.getByRole('button', { name: 'Grabar el disco' })).toBeVisible();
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
    await expect(m.page.getByText(/Grabación de prueba terminada/).first()).toBeVisible({ timeout: 90000 });
    await m.page.keyboard.press('Escape');
  });

  test('4K Ultra HD ISO', async ({}, info) => {
    const m = j.m();
    await openDiscTab(m, /Blu-ray/);
    await m.page.getByRole('radiogroup', { name: 'Calidad del disco' }).getByRole('radio', { name: '4K Ultra HD' }).click();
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
    // A DVD asks for a blank DVD: the pretend drive holds a BD-R, so the burn is refused with the reason (it used to ask for a Blu-ray).
    await m.page.getByRole('button', { name: 'Grabar', exact: true }).click();
    await expect(m.page.getByText('Pon un DVD virgen (DVD-R o DVD+R) en la grabadora.')).toBeVisible();
    await expect(m.page.getByText(/El disco que hay es un Blu-ray\. Para este disco hace falta un DVD virgen/)).toBeVisible({ timeout: 20000 });
    await expect(m.page.getByRole('button', { name: 'Grabar el disco' })).toBeDisabled();
    await m.shot('dvd-burn-needs-dvd', info);
    await m.page.keyboard.press('Escape');
  });

  test('the DVD tab also burns a disc made earlier', async () => {
    const m = j.m();
    await m.setDialogs({ iso: newestFile(isoDir(m), 'dvd-', '.iso') });
    await openDiscTab(m, /^DVD/);
    await m.page.getByRole('button', { name: 'Grabar un disco que ya creaste antes' }).click();
    await m.page.getByText('Grabar en disco').first().waitFor();
    await expect(m.page.getByText('Pon un DVD virgen (DVD-R o DVD+R) en la grabadora.')).toBeVisible();
    await m.page.keyboard.press('Escape');
  });

  test('AVCHD on a DVD', async ({}, info) => {
    const m = j.m();
    await openDiscTab(m, /^DVD/);
    await m.page.getByRole('radiogroup', { name: 'Tipo de disco' }).getByRole('radio', { name: /DVD en alta definición \(experimental\)/ }).click();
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
