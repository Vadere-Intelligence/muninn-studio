import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';

/**
 * «Empezar desde cero» (point 1 of the 1.0.1 feedback): a film made by hand. The start screen keeps «Crear película» as it was and adds the new button; the
 * editor opens with an empty film and says how to fill it; «Exportar» with nothing in it says so; a folder goes in from the empty state.
 */
const j = journey({ name: '44-from-scratch' });

test.describe('start from scratch', () => {
  test('an empty film opens the editor with instructions and nothing to export', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.passCheck();
    // the automatic way is still there, untouched
    await expect(page.getByRole('button', { name: /Crear película/ })).toBeDisabled();
    await page.getByTestId('start-blank').click();
    await m.waitEditor();
    const empty = page.getByTestId('editor-empty');
    await expect(empty).toBeVisible();
    await expect(empty.getByText('Tu película está vacía')).toBeVisible();
    await m.shot('empty-film', info);

    await page.keyboard.press('Control+E');
    await expect(page.getByText('Todavía no hay nada que exportar')).toBeVisible({ timeout: 5000 });
  });

  test('a folder goes in from the empty state, and the film can be exported', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.setDialogs({ folder: m.media.short });
    await page.getByTestId('editor-empty-folder').click();
    await expect(page.getByTestId('editor-empty')).toHaveCount(0, { timeout: 120000 });
    await m.settle();
    await m.shot('folder-added', info);

    await page.keyboard.press('Control+E');
    await expect(page.getByText('Todavía no hay nada que exportar')).toHaveCount(0);
    await m.closeDialogs();
  });
});
