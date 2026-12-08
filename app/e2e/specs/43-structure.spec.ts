import { expect, test } from '@playwright/test';
import { copyFileSync, mkdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';

/**
 * «Seguir la estructura de la canción»: the fold of the film settings. Switching it on stores `followSongStructure` in the film, switching it off clears it;
 * the fold is photographed open in dark and light. With E2E_REVIEW_DIR the screenshots are copied there.
 */
const j = journey({ name: '43-structure' }, async (m) => {
  await m.openBaseProject();
});

function keep(file: string, name: string): void {
  const dir = process.env.E2E_REVIEW_DIR;
  if (dir) {
    mkdirSync(dir, { recursive: true });
    copyFileSync(file, path.join(dir, name));
  }
}

test.describe('song structure setting', () => {
  test('the switch is in the film settings, on and off, dark and light', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.getByRole('button', { name: 'Ajustes' }).click();
    await m.settingsFold('Estructura de la canción');
    const toggle = page.getByTestId('structure-switch');
    await expect(toggle).toBeVisible();
    await expect(toggle).not.toBeChecked();
    for (const theme of ['dark', 'light'] as const) {
      await m.theme(theme);
      await toggle.scrollIntoViewIfNeeded();
      keep(await m.shot(`structure-off-${theme}`, info), `structure-off-${theme}.png`);
    }

    await toggle.click();
    await expect(page.getByText('Los cortes siguen ahora la estructura de la canción.')).toBeVisible({ timeout: 120000 });
    await expect(toggle).toBeChecked();
    for (const theme of ['dark', 'light'] as const) {
      await m.theme(theme);
      await toggle.scrollIntoViewIfNeeded();
      keep(await m.shot(`structure-on-${theme}`, info), `structure-on-${theme}.png`);
    }

    await m.settle();
    const saved = JSON.parse(readFileSync(path.join(m.projectsDir, 'journey.muninn.json'), 'utf8'));
    expect(saved.films[0].followSongStructure).toBe(true);

    await toggle.click();
    await expect(page.getByText('Los cortes vuelven a seguir solo el compás.')).toBeVisible({ timeout: 120000 });
    await m.settle();
    const off = JSON.parse(readFileSync(path.join(m.projectsDir, 'journey.muninn.json'), 'utf8'));
    expect(off.films[0].followSongStructure ?? false).toBe(false);
  });
});
