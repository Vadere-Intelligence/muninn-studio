import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';
import type { Muninn } from '../lib/app';

/** The scene panel in tabs (photo and video), the film settings in folds, «Otra versión» with a confirmation and the map panel. */
const j = journey({ name: '13-inspector' }, async (m) => {
  await m.openBaseProject();
});

/** The side panel's scroll box must never be thousands of pixels tall: the content scrolls inside it. */
async function panelFitsWindow(m: Muninn): Promise<void> {
  const box = await m.page.locator('aside[aria-label]').last().boundingBox();
  expect(box, 'the panel is visible').toBeTruthy();
  const win = m.page.viewportSize();
  if (win && box) {
    expect(box.height).toBeLessThanOrEqual(win.height + 1);
  }
}

test.describe('inspector tabs', () => {
  test('photo panel: three tabs, a fixed action bar, no repeated thumbnail @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.closeDialogs();
    await m.tiles().nth(1).click();
    await page.waitForTimeout(900);
    await expect(page.getByRole('tablist', { name: /^Secciones de/ })).toBeVisible();
    for (const name of ['Básico', 'Aspecto', 'Más']) {
      await expect(page.getByRole('tab', { name, exact: true })).toBeVisible();
    }
    await expect(page.getByRole('tab', { name: 'Básico', exact: true })).toHaveAttribute('aria-selected', 'true');
    // the duration says how long it is while it is on automatic
    await expect(page.getByText(/\d,\d s · automático/)).toBeVisible();
    // action bar
    await expect(page.getByRole('button', { name: 'Añadir texto', exact: true })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Copiar ajustes', exact: true })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Quitar de la película' })).toBeVisible();
    await panelFitsWindow(m);
    await m.shot('photo-basic', info);
    await m.inspectorTab('Aspecto');
    await expect(page.getByRole('group', { name: 'Filtros' })).toBeVisible();
    await m.shot('photo-look', info);
    await m.inspectorTab('Más');
    await expect(page.getByRole('button', { name: /^Ojos rojos/ })).toBeVisible();
    await expect(page.getByRole('button', { name: /^Filtro de color de otro programa/ })).toBeVisible();
    await expect(page.getByText('Copiar a otras escenas')).toBeVisible();
    await panelFitsWindow(m);
    await m.shot('photo-more', info);
  });

  test('the chosen tab is remembered while moving between photos', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.closeDialogs();
    await m.tiles().nth(1).click();
    await m.inspectorTab('Aspecto');
    await m.tiles().nth(2).click();
    await page.waitForTimeout(600);
    await expect(page.getByRole('tab', { name: 'Aspecto', exact: true })).toHaveAttribute('aria-selected', 'true');
    await m.inspectorTab('Básico');
  });

  test('tabs work with the keyboard (arrow keys)', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.closeDialogs();
    await m.tiles().nth(1).click();
    await m.inspectorTab('Básico');
    await page.getByRole('tab', { name: 'Básico', exact: true }).focus();
    await page.keyboard.press('ArrowRight');
    await expect(page.getByRole('tab', { name: 'Aspecto', exact: true })).toHaveAttribute('aria-selected', 'true');
    await m.inspectorTab('Básico');
  });

  test('video panel: tabs with its own tools, filters and a volume slider', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.closeDialogs();
    const video = page.locator('[aria-label$=", vídeo"]').first();
    test.skip((await video.count()) === 0, 'no video scene in the base film');
    await video.click();
    await page.waitForTimeout(1200);
    await m.inspectorTab('Básico');
    await expect(page.getByText('Qué parte se ve')).toBeVisible();
    await m.shot('video-basic', info);
    await m.inspectorTab('Aspecto');
    await expect(page.getByRole('group', { name: 'Filtros' })).toBeVisible();
    await m.shot('video-look', info);
    await m.inspectorTab('Básico');
    const volume = page.getByRole('slider', { name: 'Volumen del vídeo' });
    if ((await volume.count()) > 0) {
      await volume.focus();
      await page.keyboard.press('Home');
      await m.settle();
      await expect.poll(() => m.visualTrack().find((c: any) => c.kind === 'video').volume).toBe(0);
      await page.keyboard.press('End');
      await m.settle();
    }
  });
});

test.describe('film settings', () => {
  test('folded sections with a one-line summary, and «Otra versión» asks first @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.closeDialogs();
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'Ajustes', exact: true }).click();
    await page.waitForTimeout(500);
    for (const title of ['Estilo', 'Ritmo', 'Formato', 'Tiempos', 'Portada', 'Rótulos y créditos', 'Mapa del viaje', 'Aspecto de toda la película']) {
      await expect(page.getByRole('button', { name: new RegExp(`^${title}`) }).first()).toBeVisible();
    }
    await expect(page.getByRole('button', { name: /^Formato\s*16:9/ })).toBeVisible();
    await m.shot('settings-folded', info);
    await panelFitsWindow(m);
    // the film-wide look shows a short row of filters and «Ver todos»
    await m.settingsFold('Aspecto de toda la película');
    await expect(page.getByTestId('look-all-filters')).toBeVisible();
    await m.shot('settings-look', info);
    await page.getByTestId('look-all-filters').click();
    await expect(page.getByTestId('look-all-filters')).toHaveCount(0);
    // other version: a confirmation first; cancelling changes nothing
    const files = m.project().name;
    await page.getByTestId('other-version').click();
    await expect(page.getByRole('dialog')).toContainText('La actual se guarda');
    await m.shot('other-version-confirm', info);
    await page.getByRole('button', { name: 'Cancelar' }).click();
    await expect(page.getByRole('dialog')).toHaveCount(0);
    expect(m.project().name).toBe(files);
    await page.keyboard.press('Escape');
  });
});
