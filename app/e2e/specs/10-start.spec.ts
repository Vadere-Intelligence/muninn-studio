import { expect, test } from '@playwright/test';
import path from 'node:path';
import { journey, Muninn } from '../lib/app';

/** Start screen specifics: dropping a folder and songs, the check screen with missing parts, recent projects, theme switch. */
const j = journey({ name: '10-start' });

/** Drops real files on a point of the window through the DevTools protocol (the page sees native File objects, so webUtils.getPathForFile works). */
async function dropFiles(m: Muninn, files: string[], at: { x: number; y: number }): Promise<void> {
  const cdp = await m.app.context().newCDPSession(m.page);
  const data = { items: [], files, dragOperationsMask: 1 };
  await cdp.send('Input.dispatchDragEvent', { type: 'dragEnter', x: at.x, y: at.y, data });
  await cdp.send('Input.dispatchDragEvent', { type: 'dragOver', x: at.x, y: at.y, data });
  await cdp.send('Input.dispatchDragEvent', { type: 'drop', x: at.x, y: at.y, data });
  await cdp.detach();
}

test.describe('start screen', () => {
  test('drop a folder and two songs on the window @smoke', async ({}, info) => {
    const m = j.m();
    await m.passCheck();
    await expect(m.page.getByRole('button', { name: /Crear película/ })).toBeDisabled();
    await dropFiles(m, [m.media.short], { x: 300, y: 300 });
    await m.page.waitForTimeout(1500);
    await m.shot('dropped-folder', info);
    await dropFiles(m, m.media.songs, { x: 900, y: 400 });
    await expect(m.page.getByRole('button', { name: /Crear película/ })).toBeEnabled({ timeout: 20000 });
    await m.shot('dropped-songs', info);
    await expect(m.page.getByText(/Carefree|Gymnop/).first(), 'the dropped songs are listed by title').toBeVisible();
  });

  test('theme switch changes the whole window and is remembered', async ({}, info) => {
    const m = j.m();
    const html = m.page.locator('html');
    const toggle = m.page.getByRole('button', { name: /tema|claro|oscuro/i }).first();
    const before = await html.getAttribute('data-theme');
    await toggle.click();
    await m.page.waitForTimeout(400);
    const after = await html.getAttribute('data-theme');
    expect(after, 'the toggle flips the theme').not.toBe(before);
    await m.shot(`theme-${after}`, info);
    await toggle.click();
    await m.page.waitForTimeout(300);
    expect(await html.getAttribute('data-theme')).toBe(before);
  });

  test('a themes picker with more than light and dark appears when the build has it', async ({}, info) => {
    const m = j.m();
    const picker = m.page.getByRole('button', { name: /Temas?$|Elegir tema|Paleta/i }).or(m.page.getByRole('menu', { name: /tema/i }));
    test.skip((await picker.count()) === 0, 'no themes picker in this build yet');
    await picker.first().click();
    await m.shot('themes-picker', info);
    await m.page.keyboard.press('Escape');
  });
});

test.describe('check screen with missing parts', () => {
  test('missing models: the screen explains the fix and blocks Empezar', async ({}, info) => {
    const m = await Muninn.launch({ name: '10-start-missing', firstRun: true, env: { MUNINN_MODELS: path.join(j.m().dir, 'no-models'), MUNINN_NO_BURN_TOOLS: '1' } });
    try {
      await expect(m.page.getByRole('heading', { name: /Esto es lo que Muninn necesita/ })).toBeVisible();
      await m.page.waitForTimeout(800);
      await m.shot('check-missing', info);
      await expect(m.page.getByRole('button', { name: 'Empezar' })).toBeDisabled();
    } finally {
      await m.close();
    }
  });
});
