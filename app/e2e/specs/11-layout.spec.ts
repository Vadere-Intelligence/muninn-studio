import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';
import type { Muninn } from '../lib/app';

/** Window sizes (1280x720, 1920x1080) and both themes: every main view fits the window, nothing scrolls sideways, the key buttons stay on screen. */
const j = journey({ name: '11-layout' }, (m) => m.openBaseProject().then(() => undefined));

async function assertFits(m: Muninn, label: string): Promise<void> {
  const [w, h] = m.curSize.split('x').map(Number);
  const overflow = await m.page.evaluate(() => ({ sw: document.documentElement.scrollWidth, cw: document.documentElement.clientWidth, bw: document.body.scrollWidth }));
  expect(overflow.sw, `${label}: no horizontal page scroll`).toBeLessThanOrEqual(overflow.cw + 1);
  expect(overflow.bw, `${label}: body no wider than the window`).toBeLessThanOrEqual(w + 1);
  const ex = m.page.getByRole('button', { name: 'Exportar' });
  if ((await ex.count()) > 0) {
    const b = (await ex.first().boundingBox())!;
    expect(b.x + b.width, `${label}: Exportar inside the window`).toBeLessThanOrEqual(w + 1);
    expect(b.y + b.height).toBeLessThanOrEqual(h + 1);
  }
}

const views: { name: string; open: (m: Muninn) => Promise<void>; close: (m: Muninn) => Promise<void> }[] = [
  { name: 'editor', open: async () => undefined, close: async () => undefined },
  {
    name: 'scene-inspector',
    open: async (m) => {
      await m.tiles().nth(2).click();
      await m.page.waitForTimeout(900);
    },
    close: async (m) => m.closeDialogs(),
  },
  {
    name: 'settings',
    open: async (m) => {
      await m.page.getByRole('button', { name: 'Ajustes' }).click();
      await m.page.waitForTimeout(600);
    },
    close: async (m) => m.closeDialogs(),
  },
  {
    name: 'sound',
    open: async (m) => {
      await m.page.getByRole('button', { name: 'Sonido', exact: true }).click();
      await m.page.waitForTimeout(600);
    },
    close: async (m) => {
      await m.page.getByRole('button', { name: 'Cerrar el panel de sonido' }).click();
    },
  },
  {
    name: 'export-dialog',
    open: async (m) => {
      await m.page.getByRole('button', { name: 'Exportar' }).click();
      await m.page.waitForTimeout(700);
    },
    close: async (m) => m.closeDialogs(),
  },
  {
    name: 'transition-picker',
    open: async (m) => {
      await m.chips().nth(2).click();
      await m.page.waitForTimeout(2000);
    },
    close: async (m) => m.closeDialogs(),
  },
];

for (const view of views) {
  test(`${view.name} fits at every size and theme ${view.name === 'editor' ? '@smoke' : ''}`, async ({}, info) => {
    const m = j.m();
    await m.closeDialogs();
    await view.open(m);
    for (const theme of ['dark', 'light'] as const) {
      for (const [w, h] of [[1280, 720], [1920, 1080]]) {
        await m.size(w, h);
        await m.theme(theme);
        await m.page.waitForTimeout(300);
        await m.shot(`${view.name}-${theme}-${w}x${h}`, info);
        await assertFits(m, `${view.name} ${theme} ${w}x${h}`);
      }
    }
    await m.theme('dark');
    await m.size(1280, 720);
    await view.close(m);
  });
}

// Last on purpose: it leaves the editor for the start screen.
test('start screen with recent projects keeps «Elige un estilo» at every size and theme', async ({}, info) => {
  const m = j.m();
  await m.closeDialogs();
  await m.page.getByRole('button', { name: 'Volver al inicio' }).click();
  await expect(m.page.getByRole('heading', { name: /Tus fotos, hechas película/ })).toBeVisible({ timeout: 30000 });
  for (const theme of ['dark', 'light'] as const) {
    for (const [w, h] of [[1280, 720], [1920, 1080]]) {
      await m.size(w, h);
      await m.theme(theme);
      await m.page.waitForTimeout(400);
      const title = m.page.getByRole('heading', { name: 'Elige un estilo' });
      await expect(title, `${theme} ${w}x${h}: the style title is there`).toBeVisible();
      const box = (await title.boundingBox())!;
      expect(box.y, `${theme} ${w}x${h}: the style title is inside the window`).toBeGreaterThanOrEqual(0);
      expect(box.y + box.height).toBeLessThanOrEqual(h);
      const create = (await m.page.getByRole('button', { name: /Crear película/ }).boundingBox())!;
      expect(create.y + create.height, `${theme} ${w}x${h}: Crear película inside the window`).toBeLessThanOrEqual(h + 1);
      // the last film is on the screen at every size, with «Abrir»
      const last = m.page.getByTestId('continue-card');
      await expect(last, `${theme} ${w}x${h}: the last film is there`).toBeVisible();
      await expect(last.getByRole('button', { name: 'Abrir', exact: true })).toBeVisible();
      await m.shot(`start-recents-${theme}-${w}x${h}`, info);
      await assertFits(m, `start ${theme} ${w}x${h}`);
    }
  }
  await m.theme('dark');
  await m.size(1280, 720);
  // the other films are behind «Ver todas» (with one film, its card forgets it directly)
  const all = m.page.getByTestId('continue-card').getByRole('button', { name: 'Ver todas' });
  if ((await all.count()) > 0) {
    await all.click();
  }
  await expect(m.page.getByRole('button', { name: /Quitar .* de recientes/ }).first()).toBeAttached();
  await m.shot('start-recents-popover', info);
  await m.page.keyboard.press('Escape');
});
