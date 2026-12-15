import { expect, test } from '@playwright/test';
import { existsSync } from 'node:fs';
import path from 'node:path';
import { journey, type Muninn } from '../lib/app';
import { readProjectFile, zipEntry } from '../lib/projectFile';

/**
 * The `.muninn` project file (point 10 of the 1.1 usability round): the film is one zip with the project and its undo history, so closing and
 * opening it again keeps the steps to undo; «Guardar una copia…» with «Incluir las fotos y vídeos» puts them inside.
 */
const j = journey({ name: '46-project-file' }, async (m) => {
  await m.openBaseProject();
});

const titleButton = (m: Muninn) => m.page.getByRole('button', { name: /Nombre de la película/ });

test.describe('the .muninn project file', () => {
  test('the undo history survives closing and opening the film', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const file = m.projectFile();
    expect(file.endsWith('.muninn')).toBe(true);
    await page.keyboard.press('Escape');
    await titleButton(m).click();
    await page.keyboard.press('Control+a');
    await page.keyboard.type('Antes de cerrar');
    await page.keyboard.press('Enter');
    await m.settle();

    // back to the start screen: the editor saves the history with the project
    await page.getByRole('button', { name: 'Volver al inicio' }).click();
    await expect(page.getByRole('button', { name: /Crear película/ })).toBeVisible({ timeout: 30000 });
    expect(readProjectFile(file).name).toBe('Antes de cerrar');
    const history = JSON.parse(zipEntry(file, 'history.json')!.toString('utf8'));
    expect(history.version).toBe(1);
    expect(history.past.length).toBeGreaterThan(0);

    await m.openProject(file);
    const undo = page.getByRole('button', { name: 'Deshacer' }).first();
    await expect(undo).toBeEnabled({ timeout: 20000 });
    await undo.click();
    await m.settle();
    await expect.poll(() => readProjectFile(file).name, { timeout: 20000 }).not.toBe('Antes de cerrar');
    await m.shot('undo-after-reopen', info);
  });

  test('«Guardar una copia…» with the photos and videos inside', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const out = path.join(m.dir, 'copies');
    await m.saveTo(out, { as: 'viaje-completo.muninn' });
    await page.getByRole('button', { name: 'Fichero del proyecto' }).click();
    await expect(page.getByText(m.projectFile())).toBeVisible();
    await page.getByRole('switch', { name: /Incluir las fotos y vídeos/ }).click();
    await m.shot('project-file-popover', info);
    await page.getByRole('button', { name: 'Guardar una copia…' }).click();
    await expect(page.getByText('Copia guardada con las fotos y vídeos')).toBeVisible({ timeout: 120000 });
    const copy = path.join(out, 'viaje-completo.muninn');
    expect(existsSync(copy)).toBe(true);
    const manifest = JSON.parse(zipEntry(copy, 'manifest.json')!.toString('utf8'));
    expect(manifest.includesMedia).toBe(true);
    expect(manifest.files.some((f: { entry?: string }) => f.entry?.startsWith('media/'))).toBe(true);
    // the editor goes on with its own file
    expect(m.projectFile()).not.toBe(copy);
  });

  test('opening that copy says what happens with the photos inside, in a dialog that waits for «Entendido» (R3-5, R4-3)', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const copy = path.join(m.dir, 'copies', 'viaje-completo.muninn');
    // Ctrl+O does nothing over a dialog, and the popover of «Fichero del proyecto» is one
    await m.closeDialogs();
    await expect(page.getByRole('button', { name: 'Guardar una copia…' })).toBeHidden();
    // not `openProject`: it looks for buttons and «Guardado» behind the dialog, which hides them from assistive technology (and so from `getByRole`)
    await m.setDialogs({ project: copy });
    const notice = page.getByTestId('package-notice');
    await expect(async () => {
      await page.keyboard.press('Control+o');
      await expect(notice).toBeVisible({ timeout: 25000 });
    }).toPass({ timeout: 120000 });
    await expect(notice).toHaveAttribute('role', 'alertdialog');
    await m.shot('package-notice', info);
    // it does not go away by itself
    await page.waitForTimeout(13000);
    await expect(notice).toBeVisible();
    await notice.getByRole('button', { name: 'Entendido' }).click();
    await expect(notice).toBeHidden();
    await m.waitEditor();

    // and «Fichero del proyecto» keeps a line of it
    await page.getByRole('button', { name: 'Fichero del proyecto' }).click();
    await expect(page.getByText(copy)).toBeVisible();
    await expect(page.getByTestId('project-file-status').first()).toBeVisible();
    await m.shot('project-file-status', info);
  });
});
